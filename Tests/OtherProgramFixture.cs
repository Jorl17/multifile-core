using System;
using System.IO;
using System.Linq;
using DryIoc;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Multifile;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Multifile
{
    /// <summary>Another program or a person changes files between two of our steps.</summary>
    [TestFixture]
    [NonParallelizable]
    public class OtherProgramFixture : TestBase
    {
        private TestRelease _old;
        private TestRelease _better;
        private TestRelease _foreign;
        private SecondDisk _otherDisk;

        [SetUp]
        public void SetUp()
        {
            _old = TestRelease.Create("1080p.WEB-DL");
            _better = TestRelease.Create("1080p.BluRay");
            _foreign = TestRelease.Create("1080p.HDTV", "FOREIGN");
            _otherDisk = new SecondDisk();
        }

        [TearDown]
        public void TearDown()
        {
            _otherDisk.Dispose();
        }

        [TestCase(0)]
        [TestCase(1)]
        public void should_keep_a_file_that_replaced_the_old_one_during_its_copy_to_the_recycle_bin(int namingFormat)
        {
            var faults = new FaultInjector();

            using var app = new MultifileTestApp(TempFolder, faults, Path.Combine(_otherDisk.Folder, "bin"));
            var owner = app.AddOwner(app.Configure());

            app.SetNaming(MultifileTestApp.NamingFormats[namingFormat]);
            app.ImportDownload(owner, _old, ReleaseSourceType.Rss);
            var path = app.PathOf(owner, app.GetVersions(owner).Single().RelativePath);

            faults.RunBeforeCopyGetsName(() => Replace(path));
            faults.IsActive = true;
            app.ImportDownload(owner, _better, ReleaseSourceType.Rss);
            faults.IsActive = false;

            LibraryState.ReadVideos(owner.Path).Should().Contain(_foreign.Content);
            LibraryState.ReadVideos(TempFolder).Concat(LibraryState.ReadVideos(app.RecycleBin)).Should().Contain(new[] { _old.Content, _better.Content });

            app.Scan(owner);
            LibraryState.ShouldBeConsistent(app, owner, "after the next scan");
        }

        [Test]
        public void should_not_replace_a_link()
        {
            var target = _old.WriteTo(Path.Combine(TempFolder, "elsewhere", "target.mkv"));

            using var app = new MultifileTestApp(TempFolder);
            var owner = app.AddOwner(app.Configure());

            app.ImportDownload(owner, _old, ReleaseSourceType.Rss);
            var path = app.PathOf(owner, app.GetVersions(owner).Single().RelativePath);
            File.Delete(path);
            File.CreateSymbolicLink(path, Path.GetRelativePath(Path.GetDirectoryName(path), target));

            var result = app.ImportDownload(owner, _better, ReleaseSourceType.Rss).Single();

            result.Errors.Should().Contain(e => e.Contains("link"));
            File.ReadAllText(path).Should().Be(_old.Content);
            LibraryState.ReadVideos(app.DownloadFolder).Should().BeEquivalentTo(_better.Content);
            app.GetVersions(owner).Should().ContainSingle();
        }

        [TestCase(true)]
        [TestCase(false)]
        public void should_not_lose_a_file_that_is_imported_through_another_path_to_the_library(bool isManual)
        {
            using var app = new MultifileTestApp(TempFolder);
            using var otherPath = new OtherPath(app.LibraryFolder, Path.Combine(TempFolder, "other-path"));
            var owner = app.AddOwner(app.Configure());

            app.ImportDownload(owner, _old, ReleaseSourceType.Rss);
            var path = Path.Combine(otherPath.Path, Path.GetFileName(owner.Path), app.GetVersions(owner).Single().RelativePath);

            if (isManual)
            {
                app.ManualImport(owner, FileImportMode.Move, path);
            }
            else
            {
                app.ImportExistingDownload(owner, _old, path, app.Grab(owner, _old, ReleaseSourceType.InteractiveSearch));
            }

            LibraryState.ReadVideos(owner.Path).Should().BeEquivalentTo(_old.Content);
            LibraryState.ShouldBeConsistent(app, owner, "after the import through the other path");
        }

        [Test]
        public void should_not_delete_a_kept_file_of_another_owner_through_another_path()
        {
            using var app = new MultifileTestApp(TempFolder);
            using var otherPath = new OtherPath(app.LibraryFolder, Path.Combine(TempFolder, "other-path"));
            var profile = app.Configure();
            var owner = app.AddOwner(profile);
            var otherOwner = app.AddOwner(profile, "Second Lake");

            app.ImportDownload(owner, _old, ReleaseSourceType.Rss);
            var path = Path.Combine(otherPath.Path, Path.GetFileName(owner.Path), app.GetVersions(owner).Single().RelativePath);
            app.ImportExistingDownload(otherOwner, _old, path, app.Grab(otherOwner, _old, ReleaseSourceType.InteractiveSearch));

            LibraryState.ReadVideos(owner.Path).Should().BeEquivalentTo(_old.Content);
            LibraryState.ShouldBeConsistent(app, owner, "after the import for another owner");
        }

        [Test]
        public void should_give_a_file_its_name_back_after_an_unfinished_rename()
        {
            using var app = new MultifileTestApp(TempFolder);
            var owner = app.AddOwner(app.Configure());

            app.ImportDownload(owner, _old, ReleaseSourceType.Rss);
            var path = app.PathOf(owner, app.GetVersions(owner).Single().RelativePath);
            File.Move(path, path + ".backup~");

            app.Scan(owner);

            File.ReadAllText(path).Should().Be(_old.Content);
            app.GetVersions(owner).Single().IsReplaceable.Should().BeTrue();
        }

        [Test]
        public void should_keep_both_files_when_another_program_took_the_name_of_a_file()
        {
            using var app = new MultifileTestApp(TempFolder);
            var owner = app.AddOwner(app.Configure());

            app.ImportDownload(owner, _old, ReleaseSourceType.Rss);
            var path = app.PathOf(owner, app.GetVersions(owner).Single().RelativePath);
            File.Move(path, path + ".backup~");
            _foreign = TestRelease.Create("1080p.HDTV", "ANOTHERGROUP");
            _foreign.WriteTo(path);

            app.Scan(owner);

            File.ReadAllText(path).Should().Be(_foreign.Content);
            File.ReadAllText(path + ".backup~").Should().Be(_old.Content);
            app.GetVersions(owner).Single().IsReplaceable.Should().BeFalse();
            ExceptionVerification.ExpectedWarns(1);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void should_give_a_linked_file_its_name_back(bool isFolderLink)
        {
            using var app = new MultifileTestApp(TempFolder);
            var owner = app.AddOwner(app.Configure());
            var target = _old.WriteTo(Path.Combine(TempFolder, "elsewhere", _old.Title + ".mkv"));
            var folder = Path.Combine(owner.Path, "Linked");
            var path = Path.Combine(folder, Path.GetFileName(target));

            if (isFolderLink)
            {
                Directory.CreateDirectory(owner.Path);
                Directory.CreateSymbolicLink(folder, Path.GetDirectoryName(target));
            }
            else
            {
                Directory.CreateDirectory(folder);
                File.CreateSymbolicLink(path, target);
            }

            app.Scan(owner);
            app.GetVersions(owner).Should().ContainSingle();
            File.Move(path, path + ".backup~");

            app.Scan(owner);

            File.ReadAllText(path).Should().Be(_old.Content);
            app.GetVersions(owner).Should().ContainSingle();
        }

        [Test]
        public void should_not_overwrite_a_file_that_appears_while_we_give_a_name_back()
        {
            var faults = new FaultInjector();
            using var app = new MultifileTestApp(TempFolder, faults);
            var owner = app.AddOwner(app.Configure());

            app.ImportDownload(owner, _old, ReleaseSourceType.Rss);
            var path = app.PathOf(owner, app.GetVersions(owner).Single().RelativePath);
            File.Move(path, path + ".backup~");
            var added = TestRelease.Create("1080p.HDTV", "THIRDGROUP");
            var addedPath = added.WriteTo(Path.Combine(Path.GetDirectoryName(path), added.Title + ".mkv"));

            faults.IsActive = true;
            faults.RunBeforeCall(nameof(IExclusiveRename.TryRename), 1, () => _foreign.WriteTo(path));
            app.Scan(owner);

            File.ReadAllText(path).Should().Be(_foreign.Content);
            File.ReadAllText(path + ".backup~").Should().Be(_old.Content);
            app.GetVersions(owner).Select(v => app.PathOf(owner, v.RelativePath)).Should().BeEquivalentTo(path, addedPath);
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void should_scan_the_other_files_when_we_cannot_give_a_name_back()
        {
            using var app = new MultifileTestApp(TempFolder);
            var owner = app.AddOwner(app.Configure());
            var elsewhere = Path.Combine(TempFolder, "elsewhere");
            var backup = _old.WriteTo(Path.Combine(elsewhere, _old.Title + ".mkv.backup~"));

            _foreign.WriteTo(Path.Combine(elsewhere, _foreign.Title + ".mkv"));
            Directory.CreateDirectory(owner.Path);
            Directory.CreateSymbolicLink(Path.Combine(owner.Path, "Linked"), elsewhere);

            using (new LockedFolder(elsewhere, true))
            {
                app.Scan(owner);
            }

            File.ReadAllText(backup).Should().Be(_old.Content);
            File.ReadAllText(app.PathOf(owner, app.GetVersions(owner).Single().RelativePath)).Should().Be(_foreign.Content);
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void should_not_overwrite_a_file_that_appears_during_a_rename_of_the_main_file()
        {
            var faults = new FaultInjector();
            using var app = new MultifileTestApp(TempFolder, faults);
            var owner = app.AddOwner(app.Configure());

            app.ImportDownload(owner, _old, ReleaseSourceType.Rss);
            var path = app.PathOf(owner, app.GetVersions(owner).Single().RelativePath);
            app.SetNaming(MultifileTestApp.NamingFormats[1]);
            string destination = null;

            faults.IsActive = true;
            faults.RunBeforeCall(nameof(IExclusiveRename.TryRename), 1, () =>
            {
                destination = faults.Calls.Last().Paths[1];
                _foreign.WriteTo(destination);
            });
            app.Rename(owner);

            destination.Should().NotBeNull().And.NotBe(path);
            File.ReadAllText(destination).Should().Be(_foreign.Content);
            File.ReadAllText(path).Should().Be(_old.Content);
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void should_not_delete_a_file_that_appears_during_a_rename_of_a_linked_main_file([Values] bool isRelativeLink)
        {
            var faults = new FaultInjector();
            using var app = new MultifileTestApp(TempFolder, faults);
            var owner = app.AddOwner(app.Configure());

            app.ImportDownload(owner, _old, ReleaseSourceType.Rss);
            var path = app.PathOf(owner, app.GetVersions(owner).Single().RelativePath);
            ReplaceWithLink(path, isRelativeLink);
            app.SetNaming(MultifileTestApp.NamingFormats[1]);
            string destination = null;

            faults.IsActive = true;
            faults.RunBeforeCall(nameof(IDiskProvider.MoveFile), 1, () =>
            {
                destination = faults.Calls.Last().Paths[1];
                _foreign.WriteTo(destination);
            });
            app.Rename(owner);
            faults.IsActive = false;

            destination.Should().NotBeNull().And.NotBe(path);
            File.ReadAllText(destination).Should().Be(_foreign.Content);
            File.ReadAllText(path).Should().Be(_old.Content);
            ExceptionVerification.ExpectedWarns(1);

            File.Delete(destination);
            app.Rename(owner);

            File.ReadAllText(destination).Should().Be(_old.Content);
            File.Exists(path).Should().BeFalse();
        }

        [Test]
        public void should_not_delete_a_file_that_appears_during_a_move_of_a_link_to_another_folder([Values] bool isRelativeLink)
        {
            var faults = new FaultInjector();
            using var app = new MultifileTestApp(TempFolder, faults);
            var source = _old.WriteTo(Path.Combine(TempFolder, "first", "video.mkv"));
            var destination = Path.Combine(TempFolder, "second", "video.mkv");
            var transfer = app.Get<IDiskTransferService>();

            ReplaceWithLink(source, isRelativeLink);
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            faults.IsActive = true;
            faults.RunBeforeCall(nameof(IDiskProvider.MoveFile), 1, () => _foreign.WriteTo(destination));

            Assert.Throws<FileAlreadyExistsException>(() => transfer.TransferFile(source, destination, TransferMode.Move));
            faults.IsActive = false;

            File.ReadAllText(source).Should().Be(_old.Content);
            File.ReadAllText(destination).Should().Be(_foreign.Content);

            File.Delete(destination);
            transfer.TransferFile(source, destination, TransferMode.Move);

            File.ReadAllText(destination).Should().Be(_old.Content);
            File.Exists(source).Should().BeFalse();
        }

        [Test]
        public void should_rename_in_one_folder_when_the_disk_has_no_mount()
        {
            var diskProvider = new Mock<IDiskProvider>();
            var files = new VersionFiles(diskProvider.Object, null, null, null, null);
            var folder = Path.Combine(TempFolder, "bin");

            diskProvider.Setup(d => d.GetMount(It.IsAny<string>())).Returns((IMount)null);

            files.IsOnSameDisk(Path.Combine(folder, "video.mkv.multifile-partial"), Path.Combine(folder, "video.mkv")).Should().BeTrue();
            files.IsOnSameDisk(Path.Combine(TempFolder, "video.mkv"), Path.Combine(folder, "video.mkv")).Should().BeFalse();
        }

        [Test]
        public void should_not_overwrite_a_file_that_appears_during_a_move_to_another_disk()
        {
            var faults = new FaultInjector();
            using var app = new MultifileTestApp(TempFolder, faults);
            var source = _old.WriteTo(Path.Combine(TempFolder, "folder", "video.mkv"));
            var destination = Path.Combine(_otherDisk.Folder, "video.mkv");

            faults.IsActive = true;
            faults.RunBeforeCopyGetsName(() => _foreign.WriteTo(destination));

            Assert.Throws<DestinationAlreadyExistsException>(() => app.Get<IVersionFiles>().Move(source, destination));

            File.ReadAllText(source).Should().Be(_old.Content);
            File.ReadAllText(destination).Should().Be(_foreign.Content);
            Directory.GetFiles(_otherDisk.Folder).Should().ContainSingle();
        }

        [Test]
        public void should_not_overwrite_a_file_that_appears_just_before_a_rename()
        {
            using var app = new MultifileTestApp(TempFolder);
            var source = _old.WriteTo(Path.Combine(TempFolder, "folder", "first.mkv"));
            var destination = _foreign.WriteTo(Path.Combine(TempFolder, "folder", "second.mkv"));

            Assert.Throws<DestinationAlreadyExistsException>(() => app.Get<IExclusiveRename>().TryRename(source, destination));

            File.ReadAllText(source).Should().Be(_old.Content);
            File.ReadAllText(destination).Should().Be(_foreign.Content);
            app.Get<IExclusiveRename>().TryRename(source, source + ".renamed").Should().BeTrue();
        }

        [Test]
        public void should_replace_rename_and_delete_on_a_disk_without_the_exclusive_rename([Values] bool isBinOnOtherDisk)
        {
            var exclusiveRename = new UnsupportedRename();
            var bin = isBinOnOtherDisk ? Path.Combine(_otherDisk.Folder, "bin") : null;
            using var app = new MultifileTestApp(TempFolder, null, bin, c => c.RegisterInstance<IExclusiveRename>(exclusiveRename, IfAlreadyRegistered.Replace));
            var owner = app.AddOwner(app.Configure());

            app.ImportDownload(owner, _old, ReleaseSourceType.Rss);
            app.ImportDownload(owner, _better, ReleaseSourceType.Rss);
            app.SetNaming(MultifileTestApp.NamingFormats[1]);
            app.Rename(owner);
            LibraryState.ReadVideos(owner.Path).Should().BeEquivalentTo(_better.Content);
            LibraryState.ShouldBeConsistent(app, owner, "after the rename");

            app.DeleteMainFile(owner);

            LibraryState.ReadVideos(owner.Path).Should().BeEmpty();
            LibraryState.ReadVideos(app.RecycleBin).Should().BeEquivalentTo(_old.Content, _better.Content);
            exclusiveRename.Calls.Should().BeGreaterThan(2);
        }

        [Test]
        public void should_check_the_name_again_on_a_disk_without_the_exclusive_rename()
        {
            var exclusiveRename = new UnsupportedRename();
            using var app = new MultifileTestApp(TempFolder, null, null, c => c.RegisterInstance<IExclusiveRename>(exclusiveRename, IfAlreadyRegistered.Replace));
            var source = _old.WriteTo(Path.Combine(TempFolder, "folder", "first.mkv"));
            var destination = Path.Combine(TempFolder, "folder", "second.mkv");

            exclusiveRename.BeforeAnswer = () => _foreign.WriteTo(destination);

            Assert.Throws<DestinationAlreadyExistsException>(() => app.Get<IVersionFiles>().TryRename(source, destination));
            File.ReadAllText(source).Should().Be(_old.Content);
            File.ReadAllText(destination).Should().Be(_foreign.Content);
        }

        [Test]
        public void should_not_overwrite_the_file_of_an_unfinished_rename()
        {
            using var app = new MultifileTestApp(TempFolder);
            var path = _old.WriteTo(Path.Combine(TempFolder, "folder", "video.mkv"));
            var backup = _foreign.WriteTo(path + ".backup~");

            Assert.Throws<IOException>(() => app.Get<IDiskTransferService>().TransferFile(path, Path.Combine(TempFolder, "folder", "VIDEO.mkv"), TransferMode.Move));

            File.ReadAllText(path).Should().Be(_old.Content);
            File.ReadAllText(backup).Should().Be(_foreign.Content);
        }

        private void ReplaceWithLink(string path, bool isRelative)
        {
            var target = Path.Combine(TempFolder, "elsewhere", "target.mkv");

            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.Move(path, target);
            File.CreateSymbolicLink(path, isRelative ? Path.GetRelativePath(Path.GetDirectoryName(path), target) : target);
        }

        private void Replace(string path)
        {
            var newPath = _foreign.WriteTo(path + ".new");

            File.Move(newPath, path, true);
        }

        /// <summary>The answer on a disk that does not support a rename that refuses an existing name.</summary>
        private class UnsupportedRename : IExclusiveRename
        {
            public int Calls { get; private set; }
            public Action BeforeAnswer { get; set; }

            public bool? TryRename(string source, string destination)
            {
                Calls++;
                BeforeAnswer?.Invoke();

                return null;
            }
        }
    }
}
