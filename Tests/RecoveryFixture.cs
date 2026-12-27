using System;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using Dapper;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Multifile
{
    /// <summary>The recovery of an import when files or rows were changed after the process ended.</summary>
    [TestFixture]
    [NonParallelizable]
    public class RecoveryFixture : TestBase
    {
        // The content has the same size as the content of the other releases.
        private readonly TestRelease _foreign = TestRelease.Create("1080p.HDTV", "FOREIGN");

        private TestRelease _old;
        private TestRelease _better;
        private Owner _owner;
        private Owner _otherOwner;
        private string _oldPath;
        private string _downloadPath;

        private string RecordFolder => Path.Combine(_owner.Path, ReplacementRecordStore.FolderName);

        [SetUp]
        public void SetUp()
        {
            _old = TestRelease.Create("1080p.WEB-DL");
            _better = TestRelease.Create("1080p.BluRay");
        }

        [Test]
        public void should_leave_the_new_file_in_the_library_when_the_recycle_bin_was_emptied()
        {
            EndProcess(nameof(IMultifileFileRepository.Save), 1);
            LibraryState.ReadVideos(_owner.Path).Should().BeEquivalentTo(_better.Content);
            Directory.Delete(Directory.GetDirectories(Path.Combine(TempFolder, "bin")).Single(), true);

            ShouldBeUsable(_better);
        }

        [Test]
        public void should_close_the_import_of_an_owner_that_was_removed_and_added_again()
        {
            EndProcess(nameof(IVersionFiles.Move), 2);
            Execute(MultifileTestApp.GetSqlToAddOwnerAgain(_owner, 77));
            _owner.Id = 77;

            ShouldBeUsable(_old, _better);
        }

        [Test]
        public void should_close_the_import_when_a_person_renamed_the_old_file()
        {
            EndProcess(nameof(IVersionFiles.Rename), 1);
            File.Move(_oldPath, Path.Combine(_owner.Path, TestRelease.DefaultName + ".Renamed.mkv"));

            ShouldBeUsable(_old, _better);
        }

        [Test]
        public void should_close_the_import_when_a_person_deleted_the_old_file()
        {
            EndProcess(nameof(IVersionFiles.Rename), 1);
            File.Delete(_oldPath);

            ShouldBeUsable(_better);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void should_place_the_new_file_when_the_old_one_disappeared(bool isDownloadGone)
        {
            EndProcess(nameof(IVersionFiles.Move), 2);
            Directory.Delete(Directory.GetDirectories(Path.Combine(TempFolder, "bin")).Single(), true);

            if (isDownloadGone)
            {
                File.Delete(_downloadPath);
            }

            using var app = new MultifileTestApp(TempFolder);

            LibraryState.ReadVideos(_owner.Path).Should().BeEquivalentTo(_better.Content);
            LibraryState.ShouldBeConsistent(app, _owner, "after the restart");
        }

        [Test]
        public void should_finish_the_undo_when_both_files_have_the_same_name_and_size()
        {
            _better.Content.Should().HaveLength(_old.Content.Length);

            EndProcess(nameof(IVersionFiles.Delete), 1, true, (app, faults) =>
            {
                app.SetNaming(MultifileTestApp.NamingFormats[1]);
                app.Rename(_owner);
                faults.FillDisk(nameof(IVersionFiles.Move), 2);
            });

            using var restarted = new MultifileTestApp(TempFolder);

            LibraryState.ReadVideos(_owner.Path).Should().BeEquivalentTo(_old.Content);
            File.ReadAllText(_downloadPath).Should().Be(_better.Content);
            LibraryState.ShouldBeConsistent(restarted, _owner, "after the restart");
        }

        [TestCase("FOREIGN")]
        [TestCase("ANOTHER-SIZE")]
        public void should_close_the_import_when_another_file_has_the_old_name(string group)
        {
            var foreign = TestRelease.Create("1080p.HDTV", group);

            EndProcess(nameof(IVersionFiles.Move), 2);
            foreign.WriteTo(_oldPath);

            ShouldBeUsable(_old, _better, foreign);
            GetWarnings().Should().Be(1);
        }

        [TestCase("")]
        [TestCase("{\"Id\": \"")]
        [TestCase("{}")]
        public void should_put_an_unreadable_record_aside(string contents)
        {
            EndProcess(nameof(IVersionFiles.Move), 2);
            File.WriteAllText(Directory.GetFiles(RecordFolder, "*.json").Single(), contents);

            using (new MultifileTestApp(TempFolder))
            {
                // The path of the new file was in the record, so we leave the file where it is.
                var newFile = Directory.GetFiles(RecordFolder, "*.mkv").Single();
                File.ReadAllText(newFile).Should().Be(_better.Content);
                Directory.GetFiles(RecordFolder, "*.closed").Should().ContainSingle();
                File.Delete(newFile);
            }

            ShouldBeUsable(_old, _better);
            GetWarnings().Should().Be(1);
        }

        [Test]
        public void should_not_delete_the_row_of_another_owner_with_the_same_file_id()
        {
            EndProcess(nameof(IMultifileFileRepository.Save), 1);
            Execute(MultifileTestApp.GetSqlToGiveMainFileTo(_owner, _otherOwner));

            using (var app = new MultifileTestApp(TempFolder))
            {
                app.GetMainFileOwnerIds().Should().Contain(_otherOwner.Id);
            }
        }

        [Test]
        public void should_not_delete_a_source_that_was_replaced()
        {
            // Without an old file, the only Delete call for this method name deletes the source.
            EndProcess(nameof(IVersionFiles.Delete), 1, false);

            // The source can be a hard link of the library file, so we do not write into it.
            File.Delete(_downloadPath);
            _foreign.WriteTo(_downloadPath);

            using var app = new MultifileTestApp(TempFolder);

            File.ReadAllText(_downloadPath).Should().Be(_foreign.Content);
            LibraryState.ReadVideos(_owner.Path).Should().BeEquivalentTo(_better.Content);
            LibraryState.ShouldBeConsistent(app, _owner, "after the restart");
        }

        private void EndProcess(string method, int call, bool withOldFile = true, Action<MultifileTestApp, FaultInjector> prepare = null)
        {
            var faults = new FaultInjector();

            using var app = new MultifileTestApp(TempFolder, faults);

            var profile = app.Configure();
            _owner = app.AddOwner(profile);
            _otherOwner = app.AddOwner(profile, "Second Lake");

            if (withOldFile)
            {
                app.ImportDownload(_owner, _old, ReleaseSourceType.Rss);
                _oldPath = app.PathOf(_owner, app.GetVersions(_owner).Single().RelativePath);
            }

            _downloadPath = _better.CreateIn(app.DownloadFolder);
            var downloadId = app.Grab(_owner, _better, ReleaseSourceType.Rss);

            prepare?.Invoke(app, faults);
            faults.EndAtCall(method, call);
            faults.IsActive = true;

            try
            {
                app.ImportExistingDownload(_owner, _better, _downloadPath, downloadId);
            }
            catch (ProcessEndedException)
            {
            }

            faults.HasFailed.Should().BeTrue();
            Directory.Exists(RecordFolder).Should().BeTrue();
        }

        /// <summary>
        /// Start the app again and check that the import does not block the owner and that
        /// the contents are still somewhere.
        /// </summary>
        private void ShouldBeUsable(params TestRelease[] releases)
        {
            using var app = new MultifileTestApp(TempFolder);

            app.Scan(_owner);
            app.ImportDownload(_owner, TestRelease.Create("2160p.BluRay"), ReleaseSourceType.InteractiveSearch).Single().Errors.Should().BeEmpty();

            LibraryState.ReadVideos(TempFolder).Should().Contain(releases.Select(r => r.Content));
            LibraryState.ShouldBeConsistent(app, _owner, "after the recovery");
        }

        private int GetWarnings()
        {
            using var app = new MultifileTestApp(TempFolder);

            return app.Get<IMultifileStateRepository>().GetWarnings().Count(w => w.OwnerId == _owner.Id);
        }

        private void Execute(string sql)
        {
            using var connection = new SQLiteConnection($"Data Source={Path.Combine(TempFolder, "config", MultifileTestApp.DatabaseName)};Pooling=False");

            connection.Open();
            connection.Execute(sql);
        }
    }
}
