using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.RootFolders;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Multifile
{
    /// <summary>
    /// The exact result in cases in which the app cannot know that a disk is not mounted,
    /// because no other known file of the library is missing. An empty mount folder looks
    /// the same as a new library.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class UnknownMountFixture : TestBase
    {
        private MultifileTestApp _app;
        private QualityProfile _profile;
        private Owner _owner;
        private string _secondLibrary;

        [SetUp]
        public void SetUp()
        {
            _app = new MultifileTestApp(TempFolder);
            _profile = _app.Configure();
            _owner = _app.AddOwner(_profile);
            _secondLibrary = Directory.CreateDirectory(Path.Combine(TempFolder, "second-library")).FullName;
            _app.Get<IRootFolderRepository>().Insert(new RootFolder { Path = _secondLibrary });
        }

        [TearDown]
        public void TearDown()
        {
            _app.Dispose();
        }

        [Test]
        public void should_import_below_the_mount_after_the_only_other_known_owner_was_removed([Values] bool isWithFiles)
        {
            var otherOwner = _app.AddOwner(_profile, "Second Lake");
            var known = TestRelease.Create("1080p.WEB-DL");
            var imported = TestRelease.Create("1080p.BluRay");
            _app.ImportDownload(otherOwner, known, ReleaseSourceType.Rss);
            var knownPath = _app.PathOf(otherOwner, _app.GetVersions(otherOwner).Single().RelativePath);

            Unmount(_app.LibraryFolder);
            _app.RemoveOwner(otherOwner, isWithFiles);
            _app.ImportDownload(_owner, imported, ReleaseSourceType.Rss);
            var importedPath = _app.PathOf(_owner, _app.GetVersions(_owner).Single().RelativePath);

            ReadFiles(_app.LibraryFolder).Should().Equal((importedPath, imported.Content));
            Mount(_app.LibraryFolder);
            ReadFiles(_app.LibraryFolder).Should().Equal((knownPath, known.Content));
        }

        [Test]
        public void should_import_into_an_old_folder_below_the_mount_when_no_other_owner_is_known()
        {
            var otherOwner = _app.AddOwner(_profile, "Second Lake");
            var kept = TestRelease.Create("1080p.WEB-DL");
            var other = TestRelease.Create("1080p.WEB-DL");
            var old = TestRelease.Create("720p.HDTV", "OLD");
            var imported = TestRelease.Create("2160p.BluRay");
            _app.ManualImport(_owner, FileImportMode.Copy, kept.CreateIn(_app.DownloadFolder));
            _app.Editor.SetKeep(_owner.Id, _app.GetVersions(_owner).Single().RelativePath, true);
            _app.ImportDownload(otherOwner, other, ReleaseSourceType.Rss);
            var filesBefore = ReadFiles(_app.LibraryFolder);

            Unmount(_app.LibraryFolder);
            var oldPath = old.WriteTo(_app.PathOf(_owner, old.Title + ".mkv"));
            _app.RemoveOwner(otherOwner, false);
            _app.ManualImport(_owner, FileImportMode.Copy, imported.CreateIn(_app.DownloadFolder));

            ReadFiles(_app.LibraryFolder).Select(f => f.Content).Should().BeEquivalentTo(old.Content, imported.Content);
            File.ReadAllText(oldPath).Should().Be(old.Content);

            Mount(_app.LibraryFolder);
            ReadFiles(_app.LibraryFolder).Should().Equal(filesBefore);
            _app.Scan(_owner);
            var version = _app.GetVersions(_owner).Single(v => ReadContent(v) == kept.Content);
            version.IsReplaceable.Should().BeFalse();
        }

        [Test]
        public void should_give_an_unknown_file_the_mark_of_an_import_below_the_mount_only_when_path_and_size_are_equal([Values] bool isSameSize)
        {
            var imported = TestRelease.Create("1080p.WEB-DL");

            Unmount(_app.LibraryFolder);
            _app.ImportDownload(_owner, imported, ReleaseSourceType.Rss);
            CheckMarkOfUnknownFile(_app.LibraryFolder, imported, isSameSize);
        }

        [Test]
        public void should_give_an_unknown_file_the_mark_of_a_file_moved_below_the_mount_only_when_path_and_size_are_equal([Values] bool isSameSize)
        {
            var moved = TestRelease.Create("1080p.WEB-DL");
            _app.ImportDownload(_owner, moved, ReleaseSourceType.Rss);
            var source = _owner.Path;

            Unmount(_secondLibrary);
            _app.MoveOwner(_owner, Path.Combine(_secondLibrary, Path.GetFileName(source)));
            _owner = _app.GetOwners().Single();

            Directory.Exists(source).Should().BeFalse();
            CheckMarkOfUnknownFile(_secondLibrary, moved, isSameSize);
        }

        [Test]
        public void should_leave_a_file_that_was_never_scanned_when_the_owner_gets_another_path_without_its_disk()
        {
            var unknown = TestRelease.Create("1080p.WEB-DL");
            var source = _owner.Path;
            var path = unknown.WriteTo(_app.PathOf(_owner, unknown.Title + ".mkv"));

            Unmount(_app.LibraryFolder);
            _app.MoveOwner(_owner, Path.Combine(_secondLibrary, Path.GetFileName(source)));
            Mount(_app.LibraryFolder);

            _owner = _app.GetOwners().Single();
            _owner.Path.Should().Be(Path.Combine(_secondLibrary, Path.GetFileName(source)));
            _app.Scan(_owner);
            _app.GetVersions(_owner).Should().BeEmpty();
            ReadFiles(_app.LibraryFolder).Should().Equal((path, unknown.Content));
            ReadFiles(_secondLibrary).Should().BeEmpty();
        }

        [Test]
        public void should_keep_the_mark_of_a_file_that_another_program_changed_only_when_the_size_is_equal([Values] bool isSameSize)
        {
            _app.ImportDownload(_owner, TestRelease.Create("1080p.WEB-DL"), ReleaseSourceType.Rss);
            var path = _app.PathOf(_owner, _app.GetVersions(_owner).Single().RelativePath);
            var changed = TestRelease.Create("1080p.WEB-DL").Content + (isSameSize ? "" : "+");

            File.WriteAllText(path, changed);
            _app.Scan(_owner);

            ReadFiles(_app.LibraryFolder).Should().Equal((path, changed));
            _app.GetVersions(_owner).Single().IsReplaceable.Should().Be(isSameSize);
        }

        /// <summary>Put an unknown file with the same name on the disk, mount it and check the mark of that file and the place of both.</summary>
        private void CheckMarkOfUnknownFile(string library, TestRelease hidden, bool isSameSize)
        {
            var version = _app.GetVersions(_owner).Single();
            var path = _app.PathOf(_owner, version.RelativePath);
            var unknown = TestRelease.Create("1080p.WEB-DL").Content + (isSameSize ? "" : "+");
            var pathOnDisk = library + "-disk" + path[library.Length..];

            version.IsReplaceable.Should().BeTrue();
            ReadFiles(library).Should().Equal((path, hidden.Content));
            Directory.CreateDirectory(Path.GetDirectoryName(pathOnDisk));
            File.WriteAllText(pathOnDisk, unknown);

            Mount(library);
            _app.Scan(_owner);

            ReadFiles(library).Should().Equal((path, unknown));
            LibraryState.ReadVideos(library + "-hidden").Should().Equal(hidden.Content);
            _app.GetVersions(_owner).Single().IsReplaceable.Should().Be(isSameSize);
        }

        private string ReadContent(OwnerVersion version)
        {
            return File.ReadAllText(_app.PathOf(_owner, version.RelativePath));
        }

        private static List<(string Path, string Content)> ReadFiles(string folder)
        {
            return Directory.GetFiles(folder, "*.mkv", SearchOption.AllDirectories)
                .OrderBy(path => path, StringComparer.Ordinal)
                .Select(path => (path, File.ReadAllText(path)))
                .ToList();
        }

        private static void Unmount(string folder)
        {
            Directory.Move(folder, folder + "-disk");
            Directory.CreateDirectory(folder);
        }

        /// <summary>The mount hides the files below it, so we move them out of the way.</summary>
        private static void Mount(string folder)
        {
            Directory.Move(folder, folder + "-hidden");
            Directory.Move(folder + "-disk", folder);
        }
    }
}
