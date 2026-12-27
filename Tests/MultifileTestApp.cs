using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Reflection;
using DryIoc;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using NzbDrone.Common.Composition.Extensions;
using NzbDrone.Common.Disk;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Common.Instrumentation.Extensions;
using NzbDrone.Common.Messaging;
using NzbDrone.Common.Multifile;
using NzbDrone.Common.Options;
using NzbDrone.Common.TPL;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Datastore.Extensions;
using NzbDrone.Core.Datastore.Migration.Framework;
using NzbDrone.Core.Download;
using NzbDrone.Core.Download.TrackedDownloads;
using NzbDrone.Core.HealthCheck;
using NzbDrone.Core.History;
using NzbDrone.Core.MediaFiles.MediaInfo;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Multifile.Copies;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Profiles;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.RootFolders;
using NzbDrone.Core.Test.Qualities;

namespace NzbDrone.Core.Test.Multifile
{
    /// <summary>
    /// The complete app on a SQLite database and files in one temporary folder, with
    /// the same service container as the server. Only the media info reader, the
    /// host and the browser connection are replaced. Dispose it and create a new one
    /// on the same folder to restart the app. The other part of this class contains
    /// what is different in each app.
    /// </summary>
    public sealed partial class MultifileTestApp : IDisposable
    {
        private readonly IContainer _container;
        private readonly BackgroundWork _backgroundWork = new BackgroundWork();

        public MultifileTestApp(string folder, FaultInjector faults = null, string recycleBin = null, Action<IContainer> replaceServices = null)
        {
            DataFolder = CreateFolder(folder, "config");
            LibraryFolder = CreateFolder(folder, "library");
            DownloadFolder = CreateFolder(folder, "downloads");
            RecycleBin = recycleBin ?? Path.Combine(folder, "bin");

            _container = new Container(rules => rules.WithNzbDroneRules())
                .AutoAddServices(new List<string> { typeof(IMainDatabase).Assembly.GetName().Name })
                .AddNzbDroneLogger()
                .AddDatabase()
                .AddLogDatabase()
                .AddStartupContext(new StartupContext("/data=" + DataFolder));

            _container.Register<IMigrationController, MigratedDatabases>(setup: Setup.Decorator);
            _container.RegisterInstance(Mock.Of<IHostLifetime>());
            _container.RegisterInstance<ILoggerProvider>(NullLoggerProvider.Instance);
            _container.RegisterInstance(Options.Create(new PostgresOptions()));
            _container.RegisterInstance(Options.Create(new AuthOptions()));
            _container.RegisterInstance(Options.Create(new AppOptions()));
            _container.RegisterInstance(Options.Create(new ServerOptions()));
            _container.RegisterInstance(Options.Create(new UpdateOptions()));
            _container.RegisterInstance(Options.Create(new LogOptions()));
            _container.RegisterInstance<IVideoFileInfoReader>(new TestVideoReader(), IfAlreadyRegistered.Replace);

            replaceServices?.Invoke(_container);

            if (faults != null)
            {
                Decorate<IDiskProvider>(faults);
                Decorate<IExclusiveRename>(faults);
                Decorate<IDiskFlush>(faults);
                Decorate<IVersionFiles>(faults);
                Decorate<IMultifileFileRepository>(faults);
                Decorate<IMultifileStateRepository>(faults);
                Decorate<ICopyRepository>(faults);
                Decorate<IMultifileProfileCopyRepository>(faults);
                Decorate<IHistoryRepository>(faults);
                DecorateOfficialRepositories(faults);
            }

            _backgroundWork.Attach(Get<IEventAggregator>());
            StopDelayedWork();
            _ = Get<IMainDatabase>();

            AddQualityDefinitions();
            Start();
        }

        public string DataFolder { get; }
        public string LibraryFolder { get; }
        public string DownloadFolder { get; }
        public string RecycleBin { get; }

        /// <summary>Call one of our own handlers of an event. The other handlers would start the complete server.</summary>
        public void Publish<THandler, TEvent>(TEvent message)
            where THandler : IHandle<TEvent>
            where TEvent : IEvent
        {
            _container.ResolveMany<IHandle<TEvent>>().OfType<THandler>().Single().Handle(message);
        }

        public T Get<T>()
        {
            return _container.Resolve<T>();
        }

        /// <summary>Wait for the event handlers that run in the background.</summary>
        public void WaitUntilIdle()
        {
            _backgroundWork.WaitUntilIdle();
        }

        public void Dispose()
        {
            WaitUntilIdle();
            _container.Dispose();
            SQLiteConnection.ClearAllPools();
        }

        /// <summary>Set the recycle bin, the root folder and the naming format, and add a quality profile with upgrades.</summary>
        public QualityProfile Configure(Quality cutoff = null)
        {
            Directory.CreateDirectory(RecycleBin);
            Get<IConfigService>().RecycleBin = RecycleBin;
            Get<IRecycleBinPaths>().Confirm(RecycleBin);
            Get<IConfigService>().ImportExtraFiles = true;
            Get<IConfigService>().ExtraFileExtensions = "srt,nfo";
            Get<IRootFolderRepository>().Insert(new RootFolder { Path = LibraryFolder });
            SetNaming(NamingFormats[0]);

            var profile = new QualityProfile
            {
                Name = "Any " + Guid.NewGuid(),
                Items = QualityFixture.GetDefaultQualities(),
                Cutoff = (cutoff ?? Quality.Bluray2160p).Id,
                UpgradeAllowed = true,
                FormatItems = new List<ProfileFormatItem>()
            };

            PrepareProfile(profile);

            return Get<IQualityProfileRepository>().Insert(profile);
        }

        /// <summary>Change the list of copies as a person does who confirms the preview. A new copy has the id 0.</summary>
        public CopyListChange SaveCopies(params (int Id, string Name, CopyStart Start)[] copies)
        {
            var list = copies.Select(c => new MultifileCopy { Id = c.Id, Name = c.Name, Start = c.Start }).ToList();
            var preview = Get<ICopyListService>().Preview(list);

            Get<ICopyListService>().Save(list, preview.Token);

            return preview;
        }

        public string PathOf(Owner owner, string relativePath)
        {
            return Path.Combine(owner.Path, relativePath);
        }

        /// <summary>
        /// Import a finished download, as the completed download handler does. The
        /// source decides whether it was picked by a person.
        /// </summary>
        public List<FileImportResult> ImportDownload(Owner owner, TestRelease release, ReleaseSourceType source, bool canMoveFiles = true)
        {
            var path = release.CreateIn(DownloadFolder);

            return ImportExistingDownload(owner, release, path, Grab(owner, release, source), canMoveFiles);
        }

        public List<FileImportResult> ImportExistingDownload(Owner owner, TestRelease release, string path, string downloadId, bool canMoveFiles = true)
        {
            var folder = Path.GetDirectoryName(path);

            return ProcessDownload(folder, owner, new DownloadClientItem
            {
                DownloadId = downloadId,
                Title = release.Title,
                OutputPath = new OsPath(folder),
                CanMoveFiles = canMoveFiles,
                Status = DownloadItemStatus.Completed,
                DownloadClientInfo = new DownloadClientItemClientInfo { Name = "Test", Type = "Test" }
            });
        }

        public List<string> GetVideosOnDisk(Owner owner)
        {
            return Directory.Exists(owner.Path)
                ? Directory.GetFiles(owner.Path, "*.mkv", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(owner.Path, f)).OrderBy(f => f, StringComparer.Ordinal).ToList()
                : new List<string>();
        }

        private static string CreateFolder(string parent, string name)
        {
            return Directory.CreateDirectory(Path.Combine(parent, name)).FullName;
        }

        /// <summary>
        /// Stop the actions that run some seconds after an event. They would write to
        /// the database after the test is finished.
        /// </summary>
        private void StopDelayedWork()
        {
            var services = new object[]
            {
                _container.ResolveMany<IExecute<RefreshMonitoredDownloadsCommand>>().OfType<DownloadMonitoringService>().Single(),
                Get<IHealthCheckService>()
            };

            foreach (var service in services)
            {
                var field = service.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic).Single(f => f.FieldType == typeof(Debouncer));

                ((Debouncer)field.GetValue(service)).Pause();
            }
        }

        /// <summary>
        /// The official startup code inserts the shared default objects, which works
        /// only once in a process. We insert copies.
        /// </summary>
        private void AddQualityDefinitions()
        {
            var repository = Get<IQualityDefinitionRepository>();

            if (repository.Count() > 0)
            {
                return;
            }

            repository.InsertMany(Quality.DefaultQualityDefinitions.Select(d => new QualityDefinition(d.Quality)
            {
                Title = d.Title,
                Weight = d.Weight,
                MinSize = d.MinSize,
                MaxSize = d.MaxSize,
                PreferredSize = d.PreferredSize
            }).ToList());
        }

        private void Decorate<T>(FaultInjector faults)
            where T : class
        {
            _container.RegisterDelegate<T, T>(faults.Wrap, Reuse.Singleton, Setup.Decorator);
        }
    }
}
