using System.IO;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Multifile
{
    [TestFixture]
    [NonParallelizable]
    public class FullDiskFixture : TestBase
    {
        [TestCase(nameof(IVersionFiles.LinkOrCopy), 1)]
        [TestCase(nameof(IVersionFiles.Move), 1)]
        [TestCase(nameof(IVersionFiles.Move), 2)]
        [TestCase(nameof(IVersionFiles.WriteText), 1)]
        [TestCase(nameof(IVersionFiles.WriteText), 2)]
        [TestCase(nameof(IVersionFiles.WriteText), 3)]
        public void should_keep_the_old_file_and_the_download_when_the_disk_is_full(string method, int call)
        {
            var old = TestRelease.Create("1080p.WEB-DL");
            var better = TestRelease.Create("1080p.BluRay");
            var faults = new FaultInjector();

            using var app = new MultifileTestApp(TempFolder, faults);
            var owner = app.AddOwner(app.Configure());
            app.ImportDownload(owner, old, ReleaseSourceType.Rss);

            faults.FillDisk(method, call);
            faults.IsActive = true;
            var results = app.ImportDownload(owner, better, ReleaseSourceType.Rss);

            results.Single().Result.Should().Be(FileImportResultType.Skipped);
            LibraryState.ReadVideos(owner.Path).Should().BeEquivalentTo(old.Content);
            LibraryState.ReadVideos(app.DownloadFolder).Should().BeEquivalentTo(better.Content);
            LibraryState.ShouldBeConsistent(app, owner, "after a failed import");
        }

        // The fourth and fifth texts are for the id of the database, and the last one is the last note.
        [TestCase(4)]
        [TestCase(5)]
        [TestCase(6)]
        public void should_finish_the_import_when_the_disk_is_full_after_the_file_has_its_name(int call)
        {
            const int lastNote = 6;

            var better = TestRelease.Create("1080p.BluRay");
            var faults = new FaultInjector();

            using var app = new MultifileTestApp(TempFolder, faults);
            var owner = app.AddOwner(app.Configure());
            app.ImportDownload(owner, TestRelease.Create("1080p.WEB-DL"), ReleaseSourceType.Rss);

            faults.FillDisk(nameof(IVersionFiles.WriteText), call);
            faults.IsActive = true;
            var result = app.ImportDownload(owner, better, ReleaseSourceType.Rss).Single();

            faults.Calls.Count(c => c.Method == nameof(IVersionFiles.WriteText)).Should().Be(call);
            result.Errors.Any().Should().Be(call < lastNote);
            app.Scan(owner);

            LibraryState.ReadVideos(owner.Path).Should().BeEquivalentTo(better.Content);
            LibraryState.ShouldBeConsistent(app, owner, "after the next scan");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void should_show_the_new_file_as_kept_until_the_import_is_finished(bool isScan)
        {
            var old = TestRelease.Create("1080p.WEB-DL");
            var better = TestRelease.Create("1080p.BluRay", "SECOND");
            var faults = new FaultInjector();

            using var app = new MultifileTestApp(TempFolder, faults);
            var owner = app.AddOwner(app.Configure());
            app.SetNaming(MultifileTestApp.NamingFormats[1]);
            app.ImportDownload(owner, old, ReleaseSourceType.Rss);
            var path = app.PathOf(owner, app.GetVersions(owner).Single().RelativePath);

            faults.FillDisk(nameof(IVersionFiles.WriteText), 4, 2);
            faults.IsActive = true;
            app.ImportDownload(owner, better, ReleaseSourceType.Rss);
            faults.IsActive = false;

            File.ReadAllText(path).Should().Be(better.Content);
            var openVersion = app.GetVersions(owner).Single();
            openVersion.Size.Should().Be(old.Content.Length);
            openVersion.IsReplaceable.Should().BeFalse();

            if (isScan)
            {
                app.Scan(owner);
            }
            else
            {
                app.ImportDownload(owner, TestRelease.Create("720p.WEB-DL"), ReleaseSourceType.InteractiveSearch);
            }

            File.ReadAllText(path).Should().Be(better.Content);
            var version = app.GetVersions(owner).Single(v => app.PathOf(owner, v.RelativePath) == path);
            version.Size.Should().Be(better.Content.Length);
            version.IsReplaceable.Should().BeTrue();
            LibraryState.ReadVideos(app.RecycleBin).Should().Equal(old.Content);
        }

        [Test]
        public void should_finish_the_import_after_the_disk_has_space_again()
        {
            var better = TestRelease.Create("1080p.BluRay");
            var faults = new FaultInjector();

            using var app = new MultifileTestApp(TempFolder, faults);
            var owner = app.AddOwner(app.Configure());
            app.ImportDownload(owner, TestRelease.Create("1080p.WEB-DL"), ReleaseSourceType.Rss);

            faults.FillDisk(nameof(IVersionFiles.LinkOrCopy));
            faults.IsActive = true;
            var path = better.CreateIn(app.DownloadFolder);
            var downloadId = app.Grab(owner, better, ReleaseSourceType.Rss);
            app.ImportExistingDownload(owner, better, path, downloadId);
            var results = app.ImportExistingDownload(owner, better, path, downloadId);

            results.Single().Errors.Should().BeEmpty();
            LibraryState.ReadVideos(owner.Path).Should().BeEquivalentTo(better.Content);
            LibraryState.ShouldBeConsistent(app, owner, "after the second try");
        }

        [TestCase(nameof(IVersionFiles.Move), 1)]
        [TestCase(nameof(IVersionFiles.Move), 2)]
        [TestCase(nameof(IVersionFiles.WriteText), 2)]
        [TestCase(nameof(IVersionFiles.WriteText), 3)]
        [TestCase(nameof(IVersionFiles.WriteText), 4)]
        public void should_lose_nothing_when_the_disk_stays_full(string method, int firstCall)
        {
            var old = TestRelease.Create("1080p.WEB-DL");
            var better = TestRelease.Create("1080p.BluRay");
            var faults = new FaultInjector();

            using var app = new MultifileTestApp(TempFolder, faults);
            var owner = app.AddOwner(app.Configure());
            app.ImportDownload(owner, old, ReleaseSourceType.Rss);

            faults.FillDisk(method, firstCall, int.MaxValue / 2);
            faults.IsActive = true;
            app.ImportDownload(owner, better, ReleaseSourceType.Rss);
            faults.IsActive = false;

            LibraryState.ReadVideos(TempFolder).Should().Contain(new[] { old.Content, better.Content });

            app.Scan(owner);
            LibraryState.ReadVideos(owner.Path).Should().ContainSingle();
            LibraryState.ReadVideos(TempFolder).Should().Contain(new[] { old.Content, better.Content });
            LibraryState.ShouldBeConsistent(app, owner, "after the disk has space again");
        }

        [Test]
        public void should_refuse_imports_until_the_recycle_bin_is_back()
        {
            var old = TestRelease.Create("1080p.WEB-DL");
            var faults = new FaultInjector();
            var movedBin = Path.Combine(TempFolder, "unmounted");

            using var app = new MultifileTestApp(TempFolder, faults);
            var owner = app.AddOwner(app.Configure());
            app.ImportDownload(owner, old, ReleaseSourceType.Rss);

            // Leave the replacement at the moment when the old file is in the recycle bin.
            faults.EndAtCall(nameof(IVersionFiles.Move), 2);
            faults.IsActive = true;
            app.ImportDownload(owner, TestRelease.Create("1080p.BluRay"), ReleaseSourceType.Rss);
            faults.IsActive = false;
            LibraryState.ReadVideos(app.RecycleBin).Should().BeEquivalentTo(old.Content);

            Directory.Move(app.RecycleBin, movedBin);
            var results = app.ImportDownload(owner, TestRelease.Create("2160p.BluRay"), ReleaseSourceType.InteractiveSearch);

            results.Single().Result.Should().NotBe(FileImportResultType.Imported);
            results.Single().Errors.Should().Contain(e => e.Contains("not finished"));

            Directory.Move(movedBin, app.RecycleBin);
            app.ImportDownload(owner, TestRelease.Create("2160p.BluRay"), ReleaseSourceType.InteractiveSearch);

            LibraryState.ReadVideos(owner.Path).Should().HaveCount(2);
            LibraryState.ReadVideos(owner.Path).Concat(LibraryState.ReadVideos(app.RecycleBin)).Should().Contain(old.Content);
            LibraryState.ShouldBeConsistent(app, owner, "after the recycle bin is back");
        }
    }
}
