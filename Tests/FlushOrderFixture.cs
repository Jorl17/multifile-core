using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Multifile;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Multifile
{
    /// <summary>
    /// After a power loss, only what was flushed is certainly on the disk. Before we
    /// delete a file, its other name or copy must be flushed: the content, the entry in
    /// its folder, and the entry of that folder in the parent folder.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class FlushOrderFixture : TestBase
    {
        public enum BinPlace
        {
            SameDisk,
            OtherDisk,

            /// <summary>On another disk, but the path does not show that.</summary>
            LinkToOtherDisk
        }

        private SecondDisk _otherDisk;

        [SetUp]
        public void SetUp()
        {
            _otherDisk = null;
        }

        [TearDown]
        public void TearDown()
        {
            _otherDisk?.Dispose();
        }

        [TestCase(BinPlace.SameDisk)]
        [TestCase(BinPlace.OtherDisk)]
        [TestCase(BinPlace.LinkToOtherDisk)]
        public void should_flush_the_target_before_a_source_is_deleted(BinPlace place)
        {
            var old = TestRelease.Create("1080p.WEB-DL");
            var better = TestRelease.Create("1080p.BluRay");
            var faults = new FaultInjector();

            using var app = new MultifileTestApp(TempFolder, faults, CreateBin(place));
            var owner = app.AddOwner(app.Configure());
            app.ImportDownload(owner, old, ReleaseSourceType.Rss);
            var download = better.CreateIn(app.DownloadFolder);
            var downloadId = app.Grab(owner, better, ReleaseSourceType.Rss);

            faults.IsActive = true;
            app.ImportExistingDownload(owner, better, download, downloadId);
            faults.IsActive = false;

            var newPath = app.PathOf(owner, app.GetVersions(owner).Single().RelativePath);
            var recycledPath = Directory.GetFiles(app.RecycleBin, "*.mkv", SearchOption.AllDirectories).Single();

            File.Exists(download).Should().BeFalse();
            ShouldBeFlushedBeforeDelete(faults.Calls, recycledPath);
            ShouldBeFlushedBeforeDelete(faults.Calls, newPath);

            var firstRemoval = faults.Calls.FindIndex(c => IsRemoval(c.Method) && c.Paths.FirstOrDefault() == download);
            var lastFlush = faults.Calls.FindIndex(c => c.Method == nameof(IDiskFlush.TryFlush) && c.Paths.FirstOrDefault() == newPath);
            firstRemoval.Should().BeGreaterThan(lastFlush, "we remove nothing from the download before the new file is flushed");
            lastFlush.Should().BeGreaterOrEqualTo(0);
        }

        private string CreateBin(BinPlace place)
        {
            var bin = Path.Combine(TempFolder, "bin");

            if (place == BinPlace.SameDisk)
            {
                return bin;
            }

            _otherDisk = new SecondDisk();

            if (place == BinPlace.LinkToOtherDisk)
            {
                Directory.CreateSymbolicLink(bin, _otherDisk.Folder);

                return bin;
            }

            return Path.Combine(_otherDisk.Folder, "bin");
        }

        private static bool IsRemoval(string method)
        {
            return method.StartsWith("Delete") || method.StartsWith("Move") || method.StartsWith("TryRename") || method.StartsWith("Rename");
        }

        private static void ShouldBeFlushedBeforeDelete(List<(string Method, string[] Paths)> calls, string target)
        {
            var named = calls.FindLastIndex(c => c.Method is nameof(IDiskProvider.TryCreateHardLink) or nameof(IExclusiveRename.TryRename) or nameof(IDiskProvider.TryRenameFile) or nameof(IDiskProvider.MoveFile) && c.Paths[1] == target);
            var deleted = calls.FindIndex(Math.Max(named, 0), c => c.Method == nameof(IDiskProvider.DeleteFile));
            named.Should().BeInRange(0, deleted, "we delete the source after {0} has its name", target);

            var folder = Path.GetDirectoryName(target);

            foreach (var path in new[] { target, folder, Path.GetDirectoryName(folder) })
            {
                var flushed = calls.FindIndex(named, c => c.Method == nameof(IDiskFlush.TryFlush) && c.Paths[0] == path);

                flushed.Should().BeInRange(named, deleted, "we flush {0} before we delete the source", path);
            }
        }
    }
}
