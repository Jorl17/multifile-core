using System;
using System.IO;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Common.Multifile;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Multifile
{
    public enum LinkKind
    {
        /// <summary>The video itself is a link.</summary>
        File,

        /// <summary>The folder that we give the videos is a link.</summary>
        Folder,

        /// <summary>A folder that a person made below the folder of the owner is a link.</summary>
        Subfolder
    }

    public enum LinkedAction
    {
        Delete,
        Replace,
        Import,
        Rename
    }

    /// <summary>
    /// End the process after every change of an action on a video behind a link. The
    /// next scan must give every file its name back.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class LinkedFilesFixture : TestBase
    {
        private const int MaximumCalls = 200;

        private TestRelease _old;
        private TestRelease _new;
        private Owner _owner;

        [Test]
        public void should_not_lose_a_file_when_the_process_ends_behind_a_link([Values] LinkKind kind, [Values] LinkedAction action)
        {
            for (var call = 1; call < MaximumCalls; call++)
            {
                var folder = Path.Combine(TempFolder, call.ToString());
                var faults = ActWithCrash(folder, call, kind, action);

                CheckAfterScan(folder, action, $"after a crash at {faults.FailedCall}");

                if (!faults.HasFailed)
                {
                    TestContext.Out.WriteLine($"Ended the process at {call - 1} moments");

                    // We refuse to replace a video that is a link, before the first change.
                    if (kind != LinkKind.File || action != LinkedAction.Replace)
                    {
                        call.Should().BeGreaterThan(3);
                    }

                    ExceptionVerification.IgnoreErrors();
                    ExceptionVerification.IgnoreWarns();
                    return;
                }
            }

            Assert.Fail("The action never finished");
        }

        private FaultInjector ActWithCrash(string folder, int call, LinkKind kind, LinkedAction action)
        {
            _old = TestRelease.Create("1080p.WEB-DL");
            _new = TestRelease.Create(action == LinkedAction.Replace ? "1080p.BluRay" : "2160p.WEB-DL");

            Directory.CreateDirectory(folder);
            var faults = new FaultInjector(call, FaultMoment.AfterCall);

            using var app = new MultifileTestApp(folder, faults);
            _owner = app.AddOwner(app.Configure());
            app.SetNaming(MultifileTestApp.NamingFormats[1]);
            app.ImportDownload(_owner, _old, ReleaseSourceType.Rss);
            CreateLink(app, folder, kind);
            app.Scan(_owner);

            var version = app.GetVersions(_owner).Single();
            app.Editor.SetKeep(_owner.Id, version.RelativePath, false);

            faults.IsActive = true;

            try
            {
                Act(app, version, action);
            }
            catch (Exception) when (faults.HasFailed)
            {
            }

            return faults;
        }

        /// <summary>Put the video somewhere else, and a link in its place. The lower case name makes a rename change only the case.</summary>
        private void CreateLink(MultifileTestApp app, string folder, LinkKind kind)
        {
            var path = app.PathOf(_owner, app.GetVersions(_owner).Single().RelativePath);
            var videoFolder = Path.GetDirectoryName(path);
            var name = Path.GetFileName(path).ToLowerInvariant();
            var elsewhere = Path.Combine(folder, "elsewhere");

            if (kind == LinkKind.Folder)
            {
                File.Move(path, Path.Combine(videoFolder, name));
                Directory.Move(videoFolder, elsewhere);
                Directory.CreateSymbolicLink(videoFolder, elsewhere);
                return;
            }

            Directory.CreateDirectory(elsewhere);
            File.Move(path, Path.Combine(elsewhere, name));

            if (kind == LinkKind.File)
            {
                File.CreateSymbolicLink(Path.Combine(videoFolder, name), Path.Combine(elsewhere, name));
            }
            else
            {
                Directory.CreateSymbolicLink(Path.Combine(videoFolder, "Linked"), elsewhere);
            }
        }

        private void Act(MultifileTestApp app, OwnerVersion version, LinkedAction action)
        {
            switch (action)
            {
                case LinkedAction.Delete:
                    app.DeleteMainFile(_owner, version);
                    break;
                case LinkedAction.Rename:
                    app.Rename(_owner);
                    break;
                case LinkedAction.Replace:
                case LinkedAction.Import:
                    app.ImportDownload(_owner, _new, ReleaseSourceType.InteractiveSearch);
                    break;
                default:
                    throw new NotImplementedException($"Unknown action: {action}");
            }
        }

        private void CheckAfterScan(string folder, LinkedAction action, string because)
        {
            using var app = new MultifileTestApp(folder);
            app.Scan(_owner);

            var library = LibraryState.ReadVideos(_owner.Path);
            var recycled = LibraryState.ReadVideos(app.RecycleBin);
            var canBeRecycled = action is LinkedAction.Delete or LinkedAction.Replace;

            (canBeRecycled ? library.Concat(recycled) : library).Should().Contain(_old.Content, because);

            if (action is LinkedAction.Replace or LinkedAction.Import)
            {
                library.Concat(LibraryState.ReadVideos(app.DownloadFolder)).Should().Contain(_new.Content, because);
            }

            Directory.GetFiles(folder, "*" + BackupFiles.Suffix, SearchOption.AllDirectories).Should().BeEmpty("the scan gives each file its name back {0}", because);
            LibraryState.ReadVideos(app.PathOf(_owner, ReplacementRecordStore.FolderName)).Should().BeEmpty("no video stays in our folder {0}", because);
            app.GetVersions(_owner).Select(v => v.RelativePath).Should().BeEquivalentTo(app.GetVideosOnDisk(_owner), "every video has one entry {0}", because);

            // After a crash between two official steps of a delete, the housekeeping
            // corrects the link to the main file.
            if (action != LinkedAction.Delete)
            {
                LibraryState.ShouldBeConsistent(app, _owner, because);
            }
        }
    }
}
