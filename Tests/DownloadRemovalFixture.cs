using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Core.Download;
using NzbDrone.Core.Download.Clients;
using NzbDrone.Core.History;
using NzbDrone.Core.Multifile.Downloads;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Multifile
{
    [TestFixture]
    [NonParallelizable]
    public class DownloadRemovalFixture : TestBase
    {
        private MultifileTestApp _app;
        private Owner _owner;
        private TestRelease _release;
        private DownloadClientItem _item;
        private DownloadDetails _details;
        private string _video;

        [SetUp]
        public void SetUp()
        {
            _app = new MultifileTestApp(TempFolder);
            _owner = _app.AddOwner(_app.Configure());
            _release = TestRelease.Create("1080p.BluRay");
            _video = _release.CreateIn(_app.DownloadFolder);

            _item = new DownloadClientItem
            {
                DownloadId = _app.Grab(_owner, _release, ReleaseSourceType.Rss),
                Title = _release.Title,
                OutputPath = new OsPath(Path.GetDirectoryName(_video)),
                Status = DownloadItemStatus.Completed
            };

            _details = new DownloadDetails { Files = new List<string> { _video }, SharesFiles = false, Ratio = 0.5 };
        }

        [TearDown]
        public void TearDown()
        {
            _app.Dispose();
        }

        [Test]
        public void should_remove_an_imported_download()
        {
            Import();

            CanRemove().Should().BeTrue();
        }

        [Test]
        public void should_not_remove_a_download_without_an_import()
        {
            CanRemove().Should().BeFalse();
        }

        [Test]
        public void should_not_remove_a_download_that_was_grabbed_again()
        {
            Import();
            AddHistory(OwnerHistoryEventType.Grabbed);

            CanRemove().Should().BeFalse();
        }

        [Test]
        public void should_not_remove_a_download_with_a_second_video_that_was_not_imported()
        {
            Import();
            var second = Path.Combine(Path.GetDirectoryName(_video), "Second video.mkv");
            File.WriteAllText(second, "1920x1080|second");
            _details.Files.Add(second);

            CanRemove().Should().BeFalse();
        }

        [Test]
        public void should_not_remove_a_download_when_something_is_unknown()
        {
            Import();

            _details.SharesFiles = null;
            CanRemove().Should().BeFalse();
            _details.SharesFiles = true;
            CanRemove().Should().BeFalse();
            _details.SharesFiles = false;
            CanRemove().Should().BeTrue();
            _details.Files.Add(Path.ChangeExtension(_video, ".r00"));
            CanRemove().Should().BeFalse();
            _details.Files = null;
            CanRemove().Should().BeFalse();
        }

        [Test]
        public void should_not_remove_a_download_when_the_library_file_is_missing_or_changed()
        {
            Import();
            var path = LibraryPath();

            File.AppendAllText(path, "changed");
            CanRemove().Should().BeFalse();
            File.Delete(path);
            CanRemove().Should().BeFalse();
        }

        [Test]
        public void should_not_remove_a_download_when_the_library_file_is_a_link_into_it()
        {
            Import();
            var path = LibraryPath();

            File.Delete(path);
            File.CreateSymbolicLink(path, _video);

            CanRemove().Should().BeFalse();
        }

        [Test]
        public void should_not_remove_a_download_when_the_library_folder_is_a_link_into_it()
        {
            Import();
            var folder = Path.GetDirectoryName(LibraryPath());
            var target = Path.Combine(Path.GetDirectoryName(_video), "linked");

            Directory.Move(folder, target);
            Directory.CreateSymbolicLink(folder, target);

            CanRemove().Should().BeFalse();
        }

        [Test]
        public void should_not_remove_a_download_that_is_the_library_under_another_path()
        {
            Import();
            using var otherPath = new OtherPath(_app.LibraryFolder, Path.Combine(TempFolder, "other-path"));
            var folder = Path.Combine(otherPath.Path, Path.GetFileName(_owner.Path));

            _item.OutputPath = new OsPath(folder);
            _details.Files = new List<string> { Path.Combine(folder, Path.GetFileName(LibraryPath())) };

            CanRemove().Should().BeFalse();
        }

        [Test]
        public void should_find_the_library_file_after_a_rename()
        {
            Import();
            var version = _app.GetVersions(_owner).Single();

            File.Move(LibraryPath(), _app.PathOf(_owner, TestRelease.DefaultName + ".Renamed.mkv"));
            _app.Scan(_owner);

            version.RelativePath.Should().NotBe(TestRelease.DefaultName + ".Renamed.mkv");
            CanRemove().Should().BeTrue();
        }

        [Test]
        public void should_list_the_local_files_for_a_client_without_a_list()
        {
            var client = Client(_item);
            var check = _app.Get<IDownloadRemovalCheck>();

            Import();
            check.CanRemove(_item, client.Object).Should().BeTrue();

            File.WriteAllText(Path.Combine(Path.GetDirectoryName(_video), "Second video.mkv"), "1920x1080|second");
            check.CanRemove(_item, client.Object).Should().BeFalse();

            _item.OutputPath = new OsPath(Path.Combine(TempFolder, "wrong mapping", "folder"));
            check.CanRemove(_item, client.Object).Should().BeFalse();
        }

        [TestCase("")]
        [TestCase("Extras")]
        public void should_not_remove_a_download_with_a_part_that_cannot_be_read(string subfolder)
        {
            var client = Client(_item);
            var check = _app.Get<IDownloadRemovalCheck>();
            var folder = Path.Combine(Path.GetDirectoryName(_video), subfolder);
            Directory.CreateDirectory(folder);
            Import();
            check.CanRemove(_item, client.Object).Should().BeTrue();

            File.WriteAllText(Path.Combine(folder, "Second video.mkv"), "1920x1080|second");

            using (new LockedFolder(folder))
            {
                check.CanRemove(_item, client.Object).Should().BeFalse();
            }
        }

        [Test]
        public void should_not_remove_a_download_when_the_client_does_not_answer()
        {
            Import();
            var client = Client(_item);
            client.Setup(c => c.GetItems()).Throws(new DownloadClientUnavailableException("offline"));

            _app.Get<IDownloadRemovalCheck>().CanRemove(_item, client.Object).Should().BeFalse();
        }

        [Test]
        public void should_have_the_rule_turned_off_by_default()
        {
            _app.Get<IRemovalRuleService>().Get().IsOn.Should().BeFalse();
        }

        [Test]
        public void should_store_the_rule()
        {
            var service = _app.Get<IRemovalRuleService>();

            service.Save(new RemovalRule { IsOn = true, Days = null, Ratio = 1.5 });

            service.Get().IsOn.Should().BeTrue();
            service.Get().Days.Should().BeNull();
            service.Get().Ratio.Should().Be(1.5);
        }

        [TestCase(10, 5, null, true)]
        [TestCase(5, 10, null, true)]
        [TestCase(5, 1, null, false)]
        [TestCase(1, 5, null, false)]
        [TestCase(null, 10, null, false)]
        [TestCase(null, 0, 2.0, true)]
        [TestCase(0, 0, 1.9, false)]
        public void should_count_the_days_from_the_later_moment(int? daysSinceCompletion, int daysSinceImport, double? ratio, bool isDue)
        {
            var now = DateTime.UtcNow;
            var rule = new RemovalRule { Days = 5, Ratio = 2 };

            rule.IsDue(daysSinceCompletion.HasValue ? now.AddDays(-daysSinceCompletion.Value) : null, now.AddDays(-daysSinceImport), ratio, now).Should().Be(isDue);
        }

        [Test]
        public void should_be_due_right_after_the_import_with_zero_days()
        {
            var now = DateTime.UtcNow;
            var rule = new RemovalRule { Days = 0 };

            rule.IsDue(now.AddDays(-3), now, null, now).Should().BeTrue();
            rule.IsDue(null, now, null, now).Should().BeFalse("the completion time is unknown");
        }

        private void Import()
        {
            _app.ImportExistingDownload(_owner, _release, _video, _item.DownloadId, false).Single().Errors.Should().BeEmpty();
        }

        private bool CanRemove()
        {
            return _app.Get<IDownloadRemovalCheck>().CanRemove(_item, _details);
        }

        private string LibraryPath()
        {
            return _app.PathOf(_owner, _app.GetVersions(_owner).Single().RelativePath);
        }

        private void AddHistory(OwnerHistoryEventType eventType)
        {
            var last = _app.Get<IHistoryRepository>().FindByDownloadId(_item.DownloadId).MaxBy(h => h.Date);

            last.Id = 0;
            last.EventType = eventType;
            last.Date = last.Date.AddSeconds(1);
            _app.Get<IHistoryRepository>().Insert(last);
        }

        private static Mock<IDownloadClient> Client(params DownloadClientItem[] items)
        {
            var client = new Mock<IDownloadClient>();

            client.Setup(c => c.GetItems()).Returns(items);

            return client;
        }
    }
}
