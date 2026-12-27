using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Multifile;
using NzbDrone.Core.Multifile.Copies;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Qualities;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Multifile
{
    /// <summary>A person changes the list of copies in the complete app.</summary>
    [TestFixture]
    [NonParallelizable]
    public class CopyChangeFixture : TestBase
    {
        private const int Uhd = 1;
        private const int Lower = 2;

        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

        private readonly (int, string, CopyStart) _uhd = (Uhd, "4K", CopyStart.From2160p);
        private readonly (int, string, CopyStart) _lower = (Lower, "1080p and lower", CopyStart.Lowest);
        private readonly (int, string, CopyStart) _new1080p = (0, "1080p", CopyStart.From1080p);

        private FaultInjector _faults;
        private MultifileTestApp _app;
        private QualityProfile _profile;
        private Owner _owner;

        private ICopyListService Copies => _app.Get<ICopyListService>();
        private IProfileCopies ProfileCopies => _app.Get<IProfileCopies>();

        [SetUp]
        public void SetUp()
        {
            Start(new FaultInjector());
            _profile = _app.Configure();
            _owner = _app.AddOwner(_profile);
        }

        [TearDown]
        public void TearDown()
        {
            _app.Dispose();
        }

        [Test]
        public void should_not_replace_a_1080p_file_with_a_4k_release_after_4k_was_removed()
        {
            var file = Import("1080p.WEB-DL", ReleaseSourceType.Rss);

            _app.SaveCopies((Lower, "Everything", CopyStart.Lowest)).BecomesKept.Should().ContainSingle();

            _app.GetVersions(_owner).Single().IsReplaceable.Should().BeFalse();
            _app.ImportDownload(_owner, TestRelease.Create("2160p.BluRay"), ReleaseSourceType.Rss);
            Library().Should().BeEquivalentTo(file.Content);
        }

        [Test]
        public void should_leave_marks_and_settings_when_a_copy_is_split()
        {
            Import("1080p.WEB-DL", ReleaseSourceType.Rss);
            Save(Lower, false, Quality.WEBDL720p.Id);

            _app.SaveCopies(_uhd, _new1080p, _lower).BecomesKept.Should().BeEmpty();

            var newId = IdOf("1080p");
            var version = _app.GetVersions(_owner).Single();
            version.IsReplaceable.Should().BeTrue();
            version.CopyId.Should().Be(newId);

            foreach (var copyId in new[] { newId, Lower })
            {
                Settings(copyId).UpgradesOn.Should().BeFalse();
                Settings(copyId).StopQuality.Should().Be(Quality.WEBDL720p.Id);
            }

            Settings(newId).EffectiveStopQuality.Should().BeNull("the stop quality is below the copy");
            Settings(Lower).EffectiveStopQuality.Should().Be(Quality.WEBDL720p.Id);
            Settings(Uhd).UpgradesOn.Should().BeTrue();
        }

        [Test]
        public void should_take_the_settings_of_a_copy_that_is_removed_in_the_same_change()
        {
            Save(Lower, false, Quality.WEBDL720p.Id);

            _app.SaveCopies(_uhd, (0, "Lower", CopyStart.Lowest));

            Settings(IdOf("Lower")).UpgradesOn.Should().BeFalse();
            Settings(IdOf("Lower")).StopQuality.Should().Be(Quality.WEBDL720p.Id);
            _app.Get<IMultifileProfileCopyRepository>().All().Should().NotContain(s => s.CopyId == Lower);
        }

        [Test]
        public void should_not_replace_a_file_whose_new_copy_has_upgrades_on()
        {
            var file = Import("1080p.WEB-DL", ReleaseSourceType.Rss);
            Save(Lower, false, null);

            _app.SaveCopies((0, "4K", CopyStart.From2160p), (Uhd, "1080p", CopyStart.From1080p), _lower);

            _app.ImportDownload(_owner, TestRelease.Create("1080p.BluRay"), ReleaseSourceType.Rss);
            Library().Should().BeEquivalentTo(file.Content);
        }

        [Test]
        public void should_change_nothing_else_when_a_copy_gets_another_name()
        {
            Import("1080p.WEB-DL", ReleaseSourceType.Rss);
            Save(Lower, false, null);
            _app.Editor.SetCopy(_owner.Id, _app.GetVersions(_owner).Single().RelativePath, Lower);

            _app.SaveCopies(_uhd, (Lower, "HD", CopyStart.Lowest));

            _app.GetVersions(_owner).Single().CopyId.Should().Be(Lower);
            _app.GetVersions(_owner).Single().IsReplaceable.Should().BeTrue();
            Settings(Lower).UpgradesOn.Should().BeFalse();
        }

        [Test]
        public void should_add_a_release_that_was_picked_before_the_change()
        {
            var file = Import("1080p.WEB-DL", ReleaseSourceType.Rss);
            var picked = TestRelease.Create("2160p.BluRay");
            var path = picked.CreateIn(_app.DownloadFolder);
            var downloadId = _app.Grab(_owner, picked, ReleaseSourceType.InteractiveSearch);

            _app.SaveCopies((Lower, "Everything", CopyStart.Lowest));
            _app.ImportExistingDownload(_owner, picked, path, downloadId);

            Library().Should().BeEquivalentTo(file.Content, picked.Content);
        }

        [Test]
        public void should_have_one_replaceable_file_in_each_of_three_copies()
        {
            _app.SaveCopies(_uhd, _new1080p, _lower);
            var hd = Import("1080p.WEB-DL", ReleaseSourceType.Rss);
            var sd = Import("720p.WEB-DL", ReleaseSourceType.InteractiveSearch);
            var uhd = Import("2160p.WEB-DL", ReleaseSourceType.InteractiveSearch);
            _app.GetVersions(_owner).Should().HaveCount(3).And.OnlyContain(v => v.IsReplaceable);

            var better = Import("1080p.BluRay", ReleaseSourceType.Rss);

            Library().Should().BeEquivalentTo(better.Content, sd.Content, uhd.Content);
            Library().Should().NotContain(hd.Content);
            LibraryState.ShouldBeConsistent(_app, _owner, "with three copies");
        }

        [TestCase(FaultMoment.BeforeCall)]
        [TestCase(FaultMoment.AfterCall)]
        public void should_store_the_whole_change_or_nothing_when_the_process_ends(FaultMoment moment)
        {
            Import("1080p.WEB-DL", ReleaseSourceType.Rss);
            Save(Uhd, false, null);
            _app.Dispose();
            Start(new FaultInjector(1, moment));
            _faults.EndAtCall(nameof(ICopyRepository.Apply), 1);
            _faults.IsActive = true;

            Assert.Throws<ProcessEndedException>(() => _app.SaveCopies((Lower, "Everything", CopyStart.Lowest)));
            _app.Dispose();
            Start(new FaultInjector());

            var isStored = moment == FaultMoment.AfterCall;
            Copies.Get().Copies.Should().HaveCount(isStored ? 1 : 2);
            _app.GetVersions(_owner).Single().IsReplaceable.Should().Be(!isStored);
            _app.Get<IMultifileProfileCopyRepository>().All().Any(s => s.CopyId == Uhd).Should().Be(!isStored);
        }

        [Test]
        public void should_keep_the_file_of_an_import_that_was_open_during_the_change()
        {
            var old = Import("1080p.WEB-DL", ReleaseSourceType.Rss);
            var better = TestRelease.Create("1080p.BluRay");
            var path = better.CreateIn(_app.DownloadFolder);
            var downloadId = _app.Grab(_owner, better, ReleaseSourceType.Rss);

            // The second move gives the new file its final name.
            _faults.EndAtCall(nameof(IVersionFiles.Move), 2);
            _faults.IsActive = true;

            try
            {
                _app.ImportExistingDownload(_owner, better, path, downloadId);
            }
            catch (ProcessEndedException)
            {
            }

            _faults.HasFailed.Should().BeTrue();
            var libraryFolder = _app.LibraryFolder;
            _app.Dispose();

            Directory.Move(libraryFolder, libraryFolder + "-disk");
            Start(new FaultInjector());
            _app.SaveCopies(_uhd, _new1080p, _lower);
            _app.Dispose();

            if (Directory.Exists(libraryFolder))
            {
                Directory.Delete(libraryFolder);
            }

            Directory.Move(libraryFolder + "-disk", libraryFolder);
            Start(new FaultInjector());
            _app.Scan(_owner);

            LibraryState.ReadVideos(TempFolder).Should().Contain(new[] { old.Content, better.Content });
            _app.GetVersions(_owner).Should().NotContain(v => v.IsReplaceable && File.ReadAllText(_app.PathOf(_owner, v.RelativePath)) == better.Content);
            LibraryState.ShouldBeConsistent(_app, _owner, "after the disk is back");
        }

        [Test]
        public void should_refuse_a_change_from_an_old_page()
        {
            var list = Copies.Get().Copies.ToList();
            var withoutUhd = list.Where(c => c.Id == Lower).ToList();
            var token = Copies.Preview(withoutUhd).Token;

            _app.SaveCopies(_uhd, _new1080p, _lower);

            Assert.Throws<MultifileConflictException>(() => Copies.Save(withoutUhd, token));
            Assert.Throws<MultifileConflictException>(() => Copies.Save(withoutUhd, null));
            Copies.Get().Copies.Should().HaveCount(3);

            _app.SaveCopies((Lower, "Everything", CopyStart.Lowest));
            Assert.Throws<MultifileConflictException>(() => Copies.Preview(list));
        }

        [Test]
        public void should_refuse_a_change_when_the_result_is_not_the_confirmed_one()
        {
            var list = Copies.Get().Copies.Where(c => c.Id == Lower).ToList();
            var token = Copies.Preview(list).Token;

            Import("1080p.WEB-DL", ReleaseSourceType.Rss);

            Assert.Throws<MultifileConflictException>(() => Copies.Save(list, token));
            _app.GetVersions(_owner).Single().IsReplaceable.Should().BeTrue();
        }

        [Test]
        public void should_say_what_is_running_when_the_change_cannot_start()
        {
            using var isLocked = new ManualResetEventSlim();
            using var isTested = new ManualResetEventSlim();

            var import = Task.Run(() =>
            {
                using (_app.Get<IOwnerLocks>().Enter(_owner.Id))
                {
                    isLocked.Set();
                    isTested.Wait(Timeout);
                }
            });

            isLocked.Wait(Timeout).Should().BeTrue();

            Assert.Throws<MultifileConflictException>(() => _app.SaveCopies(_uhd, _new1080p, _lower)).Message.Should().Contain("Quiet Harbour");
            isTested.Set();
            import.Wait();
            Copies.Get().Copies.Should().HaveCount(2);
        }

        [Test]
        public void should_calculate_the_stop_quality_inside_each_copy()
        {
            _app.SaveCopies(_uhd, _new1080p, _lower);
            var hd = IdOf("1080p");

            _profile.Cutoff = Quality.Bluray2160p.Id;
            Settings(Uhd).EffectiveStopQuality.Should().Be(Quality.Bluray2160p.Id);
            Settings(hd).EffectiveStopQuality.Should().NotBeNull();

            _profile.Cutoff = Quality.Bluray720p.Id;
            Settings(Uhd).EffectiveStopQuality.Should().BeNull();
            Settings(hd).EffectiveStopQuality.Should().BeNull();
            Settings(Lower).EffectiveStopQuality.Should().Be(Quality.Bluray720p.Id);
        }

        [Test]
        public void should_not_go_higher_in_the_profile_than_the_stop_quality()
        {
            // A person ranks Bluray-720p above every other quality.
            var bluray720p = _profile.Items.Single(i => i.Quality == Quality.Bluray720p);
            _profile.Items.Remove(bluray720p);
            _profile.Items.Add(bluray720p);
            _profile.Cutoff = Quality.Bluray1080p.Id;
            _app.SaveCopies(_uhd, _new1080p, _lower);

            var stopQuality = Settings(Lower).EffectiveStopQuality.Value;

            _profile.GetIndex(stopQuality).Index.Should().BeLessThan(_profile.GetIndex(_profile.Cutoff).Index);
        }

        [Test]
        public void should_accept_a_stored_stop_quality_outside_the_copy_but_not_a_new_one()
        {
            Save(Lower, true, Quality.Bluray720p.Id);
            _app.SaveCopies(_uhd, _new1080p, _lower);
            var hd = IdOf("1080p");

            Save(hd, false, Quality.Bluray720p.Id);

            Settings(hd).UpgradesOn.Should().BeFalse();
            Settings(hd).StopQuality.Should().Be(Quality.Bluray720p.Id);
            Assert.Throws<InvalidCopyListException>(() => Save(hd, false, Quality.HDTV720p.Id));
        }

        [Test]
        public void should_not_turn_keep_off_while_another_marked_file_is_missing()
        {
            Import("1080p.WEB-DL", ReleaseSourceType.Rss);
            var marked = _app.PathOf(_owner, _app.GetVersions(_owner).Single().RelativePath);
            var own = TestRelease.DefaultName + ".Own.1080p.mkv";
            TestRelease.Create("1080p.HDTV").WriteTo(_app.PathOf(_owner, own));
            _app.Scan(_owner);
            File.Move(marked, marked + ".away");

            Assert.Throws<MultifileConflictException>(() => _app.Editor.SetKeep(_owner.Id, own, false));

            File.Move(marked + ".away", marked);
            _app.GetVersions(_owner).Count(v => v.IsReplaceable).Should().Be(1);
        }

        [Test]
        public void should_have_one_replaceable_file_when_a_missing_one_returns_after_a_pick()
        {
            Import("1080p.WEB-DL", ReleaseSourceType.Rss);
            var path = _app.PathOf(_owner, _app.GetVersions(_owner).Single().RelativePath);
            File.Move(path, path + ".away");

            var picked = Import("1080p.BluRay", ReleaseSourceType.InteractiveSearch);
            File.Move(path + ".away", path);

            _app.GetVersions(_owner).Count(v => v.IsReplaceable).Should().Be(1);
            LibraryState.CheckCopies(_app.GetVersions(_owner), "after the file is back");
            Library().Should().HaveCount(2).And.Contain(picked.Content);
        }

        [Test]
        public void should_keep_a_file_with_a_missing_copy()
        {
            Import("1080p.WEB-DL", ReleaseSourceType.Rss);
            var row = _app.Get<IMultifileFileRepository>().GetByOwner(_owner.Id).Single();
            row.CopyId = 99;
            _app.Get<IMultifileFileRepository>().Update(row);

            _app.GetVersions(_owner).Single().CopyId.Should().BeNull();
            _app.GetVersions(_owner).Single().IsReplaceable.Should().BeFalse();
            Assert.Throws<MultifileConflictException>(() => _app.Editor.SetCopy(_owner.Id, row.RelativePath, 98));
        }

        private void Start(FaultInjector faults)
        {
            _faults = faults;
            _app = new MultifileTestApp(TempFolder, _faults);
        }

        private TestRelease Import(string quality, ReleaseSourceType source)
        {
            var release = TestRelease.Create(quality);

            _app.ImportDownload(_owner, release, source).Single().Errors.Should().BeEmpty();

            return release;
        }

        private string[] Library()
        {
            return LibraryState.ReadVideos(_owner.Path).ToArray();
        }

        private int IdOf(string name)
        {
            return Copies.Get().Copies.Single(c => c.Name == name).Id;
        }

        private ProfileCopySettings Settings(int copyId)
        {
            return ProfileCopies.GetSettings(_profile).Single(s => s.CopyId == copyId);
        }

        private void Save(int copyId, bool upgradesOn, int? stopQuality)
        {
            var settings = ProfileCopies.GetSettings(_profile).Where(s => s.CopyId != copyId)
                .Append(new ProfileCopySettings { CopyId = copyId, UpgradesOn = upgradesOn, StopQuality = stopQuality });

            ProfileCopies.Save(_profile, settings.ToList());
        }
    }
}
