using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DryIoc;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Multifile;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Multifile
{
    [TestFixture]
    [NonParallelizable]
    public class FolderMoveFixture : TestBase
    {
        private const int OwnerId = 1;

        private static readonly string[] RelativePaths = { "First.mkv", "Second.mkv", Path.Combine("Season 1", "Third.mkv") };

        private SecondDisk _secondDisk;
        private string _sourceLibrary;
        private string _destinationLibrary;
        private string _source;
        private string _destination;
        private string _savedPath;

        public enum HiddenDisk
        {
            None,
            Source,
            Destination,
            Both
        }

        [SetUp]
        public void SetUp()
        {
            _secondDisk = new SecondDisk();
            _sourceLibrary = Path.Combine(TempFolder, "movies");
            UseDisk(false);
        }

        [TearDown]
        public void TearDown()
        {
            _secondDisk.Dispose();
        }

        [Test]
        public void should_find_every_file_after_the_process_ends_at_any_step([Values] bool isOtherDisk,
                                                                             [Values] bool isDestinationPresent,
                                                                             [Values] HiddenDisk hiddenDisk,
                                                                             [Values] bool isMountFolderLeft)
        {
            UseDisk(isOtherDisk);

            if (!isOtherDisk && hiddenDisk != HiddenDisk.None)
            {
                hiddenDisk = HiddenDisk.Both;
            }

            for (var call = 1; call < 100; call++)
            {
                Reset(isDestinationPresent);

                var faults = new FaultInjector(call, FaultMoment.AfterCall);

                using (var app = new MultifileTestApp(TempFolder, faults))
                {
                    MoveUntilCrash(app, faults);
                }

                Hide(hiddenDisk, isMountFolderLeft);

                using (var app = new MultifileTestApp(TempFolder))
                {
                    Recover(app);
                }

                Show(hiddenDisk);

                using (var app = new MultifileTestApp(TempFolder))
                {
                    Recover(app).Should().BeTrue("the disks are back after the end at call {0}", call);
                    app.Get<IFolderMoves>().GetOpenOwnerIds().Should().BeEmpty();
                }

                CheckFiles(_savedPath, $"after the end at {faults.FailedCall}");

                if (!faults.HasFailed)
                {
                    _savedPath.Should().Be(_destination);
                    Directory.Exists(_source).Should().BeFalse();
                    call.Should().BeGreaterThan(4);
                    return;
                }
            }

            Assert.Fail("The move never finished");
        }

        [Test]
        public void should_find_every_file_when_another_request_saved_the_destination_too_early([Values] bool isOtherDisk, [Values] bool isDestinationPresent)
        {
            UseDisk(isOtherDisk);

            for (var call = 1; call < 100; call++)
            {
                Reset(isDestinationPresent);

                var faults = new FaultInjector(call, FaultMoment.AfterCall);

                using (var app = new MultifileTestApp(TempFolder, faults))
                {
                    MoveUntilCrash(app, faults);
                }

                _savedPath = _destination;

                using (var app = new MultifileTestApp(TempFolder))
                {
                    Recover(app).Should().BeTrue();
                }

                CheckFiles(_savedPath, $"after the end at {faults.FailedCall}");

                if (!faults.HasFailed)
                {
                    _savedPath.Should().Be(_destination);
                    call.Should().BeGreaterThan(4);
                    return;
                }
            }

            Assert.Fail("The move never finished");
        }

        [Test]
        public void should_rename_a_folder_when_only_the_case_changes()
        {
            _destination = Path.Combine(_sourceLibrary, "FILM");

            for (var call = 1; call < 100; call++)
            {
                Reset(false);

                var faults = new FaultInjector(call, FaultMoment.AfterCall);

                using (var app = new MultifileTestApp(TempFolder, faults, replaceServices: IgnoreCaseOfDestination))
                {
                    MoveUntilCrash(app, faults);
                }

                using (var app = new MultifileTestApp(TempFolder))
                {
                    Recover(app).Should().BeTrue();
                }

                CheckFiles(_savedPath, $"after the end at {faults.FailedCall}");
                Directory.GetDirectories(_sourceLibrary).Should().Equal(_savedPath);

                if (!faults.HasFailed)
                {
                    _savedPath.Should().Be(_destination);
                    return;
                }
            }

            Assert.Fail("The move never finished");
        }

        [TestCase("Another name")]
        [TestCase("FILM")]
        public void should_keep_every_file_when_both_paths_lead_to_one_folder(string linkName)
        {
            Reset(false);
            _destination = Path.Combine(_sourceLibrary, linkName);
            Directory.CreateSymbolicLink(_destination, _source);

            using var app = new MultifileTestApp(TempFolder);
            var transfers = app.Get<IDiskTransferService>();

            Action moveWithoutOwner = () => transfers.TransferFolder(_source, _destination, TransferMode.Move);
            moveWithoutOwner.Should().Throw<IOException>();
            CheckFiles(_source, "after the refused move");

            using (Start(app))
            {
                transfers.TransferFolder(_source, _destination, TransferMode.Move);
            }

            _savedPath.Should().Be(_destination);
            CheckFiles(_source, "after the change of the path");
            CheckFiles(_destination, "after the change of the path");
            app.Get<IMultifileStateRepository>().GetWarnings().Should().BeEmpty();
        }

        [Test]
        public void should_refuse_a_destination_inside_the_source()
        {
            UseDisk(true);
            Reset(false);
            _destination = Path.Combine(_source, "Inside");

            using var app = new MultifileTestApp(TempFolder);

            Action move = () => app.Get<IFolderMover>().TryMove(_source, _destination);

            move.Should().Throw<IOException>();
            CheckFiles(_source, "after the refused move");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void should_keep_the_targets_of_links(bool isOtherDisk)
        {
            UseDisk(isOtherDisk);
            Reset(false);
            _destination = isOtherDisk ? _destination : Path.Combine(Directory.CreateDirectory(Path.Combine(_sourceLibrary, "More")).FullName, "Film");
            var other = TestRelease.Create("1080p.HDTV").WriteTo(Path.Combine(_sourceLibrary, "Other", "Other.mkv"));
            File.CreateSymbolicLink(Path.Combine(_source, "outside"), "../Other/Other.mkv");
            File.CreateSymbolicLink(Path.Combine(_source, "inside-relative"), "First.mkv");
            File.CreateSymbolicLink(Path.Combine(_source, "inside-absolute"), Path.Combine(_source, "First.mkv"));

            using (var app = new MultifileTestApp(TempFolder))
            {
                app.Get<IFolderMover>().TryMove(_source, _destination);
            }

            Directory.Exists(_source).Should().BeFalse();
            File.ReadAllText(Path.Combine(_destination, "outside")).Should().Be(File.ReadAllText(other));
            File.ReadAllText(Path.Combine(_destination, "inside-relative")).Should().Be("First.mkv");
            File.ReadAllText(Path.Combine(_destination, "inside-absolute")).Should().Be("First.mkv");
            new FileInfo(Path.Combine(_destination, "inside-relative")).LinkTarget.Should().Be("First.mkv");
        }

        [Test]
        public void should_keep_a_source_file_whose_copy_disappears()
        {
            UseDisk(true);
            Reset(false);
            var faults = new FaultInjector();
            using var app = new MultifileTestApp(TempFolder, faults);

            faults.RunBeforeCall(nameof(IVersionFiles.Delete), 1, () => RelativePaths.ToList().ForEach(p => File.Delete(Path.Combine(_destination, p))));
            faults.IsActive = true;
            app.Get<IFolderMover>().TryMove(_source, _destination);

            LibraryState.ReadVideos(_source).Should().HaveCountGreaterOrEqualTo(RelativePaths.Length - 1);
        }

        [Test]
        public void should_keep_a_file_that_replaces_a_source_file_just_before_its_delete([Values] bool isBeforeRename, [Values(1, 2, 3)] int file)
        {
            const string replacement = "from another program";

            UseDisk(true);
            Reset(false);
            var faults = new FaultInjector();
            using var app = new MultifileTestApp(TempFolder, faults);

            void ReplaceSourceFiles()
            {
                foreach (var path in RelativePaths.Select(p => Path.Combine(_source, p)))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.Delete(path);
                    File.WriteAllText(path, replacement);
                }
            }

            // The first rename gives the copy of the folder its name.
            faults.RunBeforeCall(isBeforeRename ? nameof(IVersionFiles.Rename) : nameof(IDiskProvider.DeleteFile), isBeforeRename ? file + 1 : file, ReplaceSourceFiles);
            faults.IsActive = true;
            app.Get<IFolderMover>().TryMove(_source, _destination);

            CheckFiles(_destination, "after the move");
            RelativePaths.Select(p => File.ReadAllText(Path.Combine(_source, p))).Should().OnlyContain(content => content == replacement);
        }

        [Test]
        public void should_find_the_files_after_a_rename_that_we_could_not_undo()
        {
            Reset(false);
            var faults = new FaultInjector();

            using (var app = new MultifileTestApp(TempFolder, faults))
            {
                var move = app.Get<IFolderMoves>().Start(OwnerId, _source, _destination, path =>
                {
                    if (path == _destination)
                    {
                        throw new IOException("The database is not available");
                    }
                });

                faults.FillDisk(nameof(IVersionFiles.Rename), 1);
                faults.IsActive = true;
                Assert.Throws<IOException>(() => app.Get<IFolderMover>().TryMove(_source, _destination));
                faults.IsActive = false;
                move.Dispose();

                Recover(app).Should().BeTrue();
            }

            CheckFiles(_savedPath, "after the recovery");
        }

        [Test]
        public void should_warn_about_files_at_the_old_path_after_a_restart()
        {
            UseDisk(true);
            Reset(false);
            var faults = new FaultInjector();
            faults.EndAtCall(nameof(IVersionFiles.Delete), 1);

            using (var app = new MultifileTestApp(TempFolder, faults))
            {
                MoveUntilCrash(app, faults);
            }

            using (var app = new MultifileTestApp(TempFolder))
            {
                Recover(app).Should().BeTrue();

                _savedPath.Should().Be(_destination);
                app.Get<IMultifileStateRepository>().GetWarnings().Should().ContainSingle(w => w.OwnerId == OwnerId);
            }
        }

        private void UseDisk(bool isOtherDisk)
        {
            _destinationLibrary = isOtherDisk ? Path.Combine(_secondDisk.Folder, "movies") : _sourceLibrary;
            _source = Path.Combine(_sourceLibrary, "Film");
            _destination = Path.Combine(_destinationLibrary, "Another film");
        }

        /// <summary>Make the source folder again, and remove everything that an earlier try left.</summary>
        private void Reset(bool isDestinationPresent)
        {
            foreach (var library in new[] { _sourceLibrary, _destinationLibrary }.Where(Directory.Exists))
            {
                Directory.Delete(library, true);
            }

            foreach (var relativePath in RelativePaths)
            {
                var path = Path.Combine(_source, relativePath);

                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, relativePath);
            }

            Directory.CreateDirectory(_destinationLibrary);
            _savedPath = _source;

            if (isDestinationPresent)
            {
                Directory.CreateDirectory(_destination);
            }
        }

        private IDisposable Start(MultifileTestApp app, FaultInjector faults = null)
        {
            return app.Get<IFolderMoves>().Start(OwnerId, _source, _destination, path =>
            {
                if (faults?.HasFailed == true)
                {
                    throw new ProcessEndedException();
                }

                _savedPath = path;
            });
        }

        private void MoveUntilCrash(MultifileTestApp app, FaultInjector faults)
        {
            faults.IsActive = true;

            try
            {
                // After the end of the process, nobody disposes the move.
                var move = Start(app, faults);

                app.Get<IDiskTransferService>().TransferFolder(_source, _destination, TransferMode.Move);
                move.Dispose();
            }
            catch (ProcessEndedException)
            {
            }

            faults.IsActive = false;
        }

        private bool Recover(MultifileTestApp app)
        {
            return app.Get<IFolderMoves>().Recover(OwnerId, _savedPath, path => _savedPath = path);
        }

        private void Hide(HiddenDisk disk, bool isMountFolderLeft)
        {
            foreach (var library in GetLibraries(disk))
            {
                Directory.Move(library, library + "-away");

                if (isMountFolderLeft)
                {
                    Directory.CreateDirectory(library);
                }
            }
        }

        private void Show(HiddenDisk disk)
        {
            foreach (var library in GetLibraries(disk))
            {
                if (Directory.Exists(library))
                {
                    Directory.Delete(library);
                }

                Directory.Move(library + "-away", library);
            }
        }

        private IEnumerable<string> GetLibraries(HiddenDisk disk)
        {
            return disk switch
            {
                HiddenDisk.Source => new[] { _sourceLibrary },
                HiddenDisk.Destination => new[] { _destinationLibrary },
                HiddenDisk.Both => new[] { _sourceLibrary, _destinationLibrary }.Distinct(),
                _ => Array.Empty<string>()
            };
        }

        private static void CheckFiles(string folder, string because)
        {
            LibraryState.ReadVideos(folder).Should().BeEquivalentTo(RelativePaths, because);
        }

        /// <summary>Simulate a disk that does not distinguish upper and lower case.</summary>
        private void IgnoreCaseOfDestination(IContainer container)
        {
            var reader = container.Resolve<IFileIdentityReader>();

            container.RegisterInstance<IFileIdentityReader>(new CaseInsensitiveReader(reader, _source, _destination), IfAlreadyRegistered.Replace);
        }

        private class CaseInsensitiveReader : IFileIdentityReader
        {
            private readonly IFileIdentityReader _reader;
            private readonly string _source;
            private readonly string _destination;

            public CaseInsensitiveReader(IFileIdentityReader reader, string source, string destination)
            {
                _reader = reader;
                _source = source;
                _destination = destination;
            }

            public FileIdentity Read(string path)
            {
                return _reader.Read(path) ?? (path == _destination ? _reader.Read(_source) : null);
            }
        }
    }
}
