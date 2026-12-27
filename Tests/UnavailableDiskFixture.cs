using System;
using System.IO;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Multifile;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Multifile
{
    /// <summary>
    /// A disk that is not mounted leaves an empty folder. We simulate that by moving
    /// a folder away and creating an empty one with the same path.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class UnavailableDiskFixture : TestBase
    {
        private FaultInjector _faults;
        private MultifileTestApp _app;
        private Owner _owner;
        private Owner _otherOwner;
        private TestRelease _old;
        private TestRelease _better;

        [SetUp]
        public void SetUp()
        {
            _faults = new FaultInjector();
            _app = new MultifileTestApp(TempFolder, _faults);

            var profile = _app.Configure();

            _owner = _app.AddOwner(profile);
            _otherOwner = _app.AddOwner(profile, "Second Lake");
            _old = TestRelease.Create("1080p.WEB-DL");
            _better = TestRelease.Create("1080p.BluRay");
            _app.ImportDownload(_owner, _old, ReleaseSourceType.Rss);
            _app.ImportDownload(_owner, TestRelease.Create("720p.WEB-DL"), ReleaseSourceType.Rss);
        }

        [TearDown]
        public void TearDown()
        {
            _app.Dispose();
        }

        [TestCase(true)]
        [TestCase(false)]
        public void should_refuse_an_import_when_the_library_is_not_mounted(bool isOtherOwner)
        {
            var owner = isOtherOwner ? _otherOwner : _owner;

            Unmount(_app.LibraryFolder);
            var results = _app.ImportDownload(owner, _better, ReleaseSourceType.Rss);

            results.Should().NotContain(r => r.Result == FileImportResultType.Imported);
            Directory.EnumerateFileSystemEntries(_app.LibraryFolder).Should().BeEmpty();
            LibraryState.ReadVideos(_app.DownloadFolder).Should().Contain(_better.Content);

            Mount(_app.LibraryFolder);
            _app.ImportDownload(owner, _better, ReleaseSourceType.Rss).Last().Errors.Should().BeEmpty();
        }

        [Test]
        public void should_not_delete_the_source_of_a_manual_import_when_the_library_is_not_mounted()
        {
            var path = _better.CreateIn(_app.DownloadFolder);

            Unmount(_app.LibraryFolder);
            _app.ManualImport(_owner, FileImportMode.Move, path);

            Directory.EnumerateFileSystemEntries(_app.LibraryFolder).Should().BeEmpty();
            File.ReadAllText(path).Should().Be(_better.Content);
        }

        [Test]
        public void should_keep_the_rows_when_a_scan_finds_a_mount_folder_with_other_files()
        {
            Unmount(_app.LibraryFolder);
            Directory.CreateDirectory(Path.Combine(_app.LibraryFolder, "lost+found"));

            _app.Scan(_owner);

            Directory.Delete(Path.Combine(_app.LibraryFolder, "lost+found"));
            Mount(_app.LibraryFolder);
            _app.GetVersions(_owner).Should().ContainSingle().Which.IsReplaceable.Should().BeTrue();
            LibraryState.ShouldBeConsistent(_app, _owner, "after the library is back");
        }

        [Test]
        public void should_not_delete_an_old_folder_below_the_mount_of_a_removed_owner([Values] bool hasKnownName)
        {
            var oldFile = TestRelease.Create("720p.HDTV", "OLD");

            _app.ImportDownload(_otherOwner, _better, ReleaseSourceType.Rss);
            _app.Scan(_owner);
            var knownName = _app.GetVersions(_owner).First().RelativePath;
            Unmount(_app.LibraryFolder);
            oldFile.WriteTo(_app.PathOf(_owner, hasKnownName ? knownName : oldFile.Title + ".mkv"));
            _app.RemoveOwner(_owner, true);

            LibraryState.ReadVideos(_app.LibraryFolder).Should().BeEquivalentTo(oldFile.Content);
            ExceptionVerification.ExpectedErrors(1);

            Directory.Delete(_app.LibraryFolder, true);
            Directory.CreateDirectory(_app.LibraryFolder);
            Mount(_app.LibraryFolder);
            LibraryState.ReadVideos(_owner.Path).Should().Contain(_old.Content);
            _app.RemoveOwner(_otherOwner, true);
            LibraryState.ReadVideos(_otherOwner.Path).Should().BeEmpty();
        }

        [Test]
        public void should_refuse_a_replacement_when_the_recycle_bin_is_not_mounted()
        {
            _app.ImportDownload(_owner, TestRelease.Create("1080p.WEBRip"), ReleaseSourceType.Rss);
            var library = LibraryState.ReadVideos(_owner.Path);

            Unmount(_app.RecycleBin);
            var results = _app.ImportDownload(_owner, _better, ReleaseSourceType.Rss);

            results.Should().NotContain(r => r.Result == FileImportResultType.Imported);
            Directory.EnumerateFileSystemEntries(_app.RecycleBin).Should().BeEmpty();
            LibraryState.ReadVideos(_owner.Path).Should().BeEquivalentTo(library);
            LibraryState.ReadVideos(_app.DownloadFolder).Should().Contain(_better.Content);

            // A person accepts the empty folder as the new recycle bin.
            _app.Get<IRecycleBinPaths>().Confirm(_app.RecycleBin);
            _app.ImportDownload(_owner, _better, ReleaseSourceType.Rss).Last().Errors.Should().BeEmpty();
        }

        [TestCase(ReleaseSourceType.Rss)]
        [TestCase(ReleaseSourceType.InteractiveSearch)]
        public void should_refuse_a_replacement_when_no_recycle_bin_is_set(ReleaseSourceType source)
        {
            _app.Get<IConfigService>().RecycleBin = string.Empty;
            var version = _app.GetVersions(_owner).Single();

            var results = _app.ImportDownload(_owner, _better, source);

            version.IsReplaceable.Should().BeTrue();
            results.Last().Errors.Single().Should().Contain("no recycle bin");
            LibraryState.ReadVideos(_owner.Path).Should().Equal(_old.Content);
            LibraryState.ReadVideos(_app.DownloadFolder).Should().Contain(_better.Content);
        }

        [TestCase(nameof(IVersionFiles.WriteText), 1)]
        [TestCase(nameof(IVersionFiles.LinkOrCopy), 1)]
        [TestCase(nameof(IVersionFiles.WriteText), 2)]
        [TestCase(nameof(IVersionFiles.Move), 1)]
        [TestCase(nameof(IVersionFiles.WriteText), 3)]
        [TestCase(nameof(IVersionFiles.Move), 2)]
        public void should_not_write_under_the_mount_folder_when_the_library_goes_away_during_a_replacement(string method, int call)
        {
            _faults.RunBeforeCall(method, call, () => Unmount(_app.LibraryFolder));
            _faults.IsActive = true;
            _app.ImportDownload(_owner, _better, ReleaseSourceType.Rss);
            _faults.IsActive = false;

            Directory.EnumerateFileSystemEntries(_app.LibraryFolder).Should().BeEmpty();

            Mount(_app.LibraryFolder);
            _app.Scan(_owner);

            LibraryState.ReadVideos(TempFolder).Should().Contain(new[] { _old.Content, _better.Content });
            LibraryState.ShouldBeConsistent(_app, _owner, "after the library is back");
        }

        [Test]
        public void should_refuse_a_delete_when_the_recycle_bin_is_not_mounted()
        {
            _app.Get<IRecycleBinPaths>().Find().Should().NotBeNull();

            Unmount(_app.RecycleBin);

            Assert.Throws<MultifileConflictException>(() => _app.DeleteMainFile(_owner));
            LibraryState.ReadVideos(_owner.Path).Should().ContainSingle();
        }

        [Test]
        public void should_not_accept_an_emptied_recycle_bin_while_an_import_has_files_in_it()
        {
            EndAfterFirstMoveToRecycleBin();
            _app.Dispose();
            Unmount(_app.RecycleBin);
            _app = new MultifileTestApp(TempFolder);

            Assert.Throws<MultifileConflictException>(() => _app.Get<IRecycleBinPaths>().Confirm(_app.RecycleBin));
            Directory.EnumerateFileSystemEntries(_app.RecycleBin).Should().BeEmpty();

            Mount(_app.RecycleBin);
            _app.Scan(_owner);
            LibraryState.ReadVideos(TempFolder).Should().Contain(new[] { _old.Content, _better.Content });
            LibraryState.ShouldBeConsistent(_app, _owner, "after the recycle bin is back");

            _app.Get<IRecycleBinPaths>().Confirm(_app.RecycleBin);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void should_not_clean_up_files_of_an_open_import(bool isEmptied)
        {
            EndAfterFirstMoveToRecycleBin();

            foreach (var path in Directory.GetFiles(_app.RecycleBin, "*", SearchOption.AllDirectories))
            {
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddYears(-1));
            }

            if (isEmptied)
            {
                _app.Get<IRecycleBinProvider>().Empty();
            }
            else
            {
                _app.Get<IRecycleBinProvider>().Cleanup();
            }

            LibraryState.ReadVideos(_app.RecycleBin).Should().Contain(_old.Content);
        }

        [Test]
        public void should_keep_the_id_of_the_recycle_bin_when_it_is_emptied()
        {
            var id = _app.Get<IRecycleBinPaths>().Find().Id;

            _app.Get<IRecycleBinProvider>().Empty();

            _app.Get<IRecycleBinPaths>().Find().Id.Should().Be(id);
        }

        private void EndAfterFirstMoveToRecycleBin()
        {
            _app.Dispose();
            _faults = new FaultInjector(0, FaultMoment.AfterCall);
            _app = new MultifileTestApp(TempFolder, _faults);
            _faults.EndAtCall(nameof(IVersionFiles.Move), 1);
            _faults.IsActive = true;

            try
            {
                _app.ImportDownload(_owner, _better, ReleaseSourceType.Rss);
            }
            catch (ProcessEndedException)
            {
            }

            _faults.IsActive = false;
            _faults.HasFailed.Should().BeTrue();
            LibraryState.ReadVideos(_app.RecycleBin).Should().Contain(_old.Content);
        }

        private static void Unmount(string folder)
        {
            Directory.Move(folder, folder + "-disk");
            Directory.CreateDirectory(folder);
        }

        private static void Mount(string folder)
        {
            Directory.Delete(folder);
            Directory.Move(folder + "-disk", folder);
        }
    }
}
