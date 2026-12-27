using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Multifile.Decisions;

namespace NzbDrone.Core.Test.Multifile
{
    [TestFixture]
    public class ReplacementPolicyFixture
    {
        private const int Uhd = 1;
        private const int Hd = 2;

        private TestComparer _comparer;

        [SetUp]
        public void SetUp()
        {
            _comparer = new TestComparer();
        }

        [TestCase(VersionSource.Automatic)]
        [TestCase(VersionSource.PickedRelease)]
        [TestCase(VersionSource.ManualImport)]
        public void should_add_a_replaceable_main_file_when_there_is_no_file(VersionSource source)
        {
            var decision = Decide(Request(source, Hd, 1));

            ShouldAdd(decision, ReplacementOutcome.Main, true);
        }

        [Test]
        public void should_keep_the_first_file_of_unknown_size_from_a_manual_import()
        {
            var decision = Decide(Request(VersionSource.ManualImport, null, 1));

            ShouldAdd(decision, ReplacementOutcome.Main, false);
        }

        [TestCase(VersionSource.Automatic)]
        [TestCase(VersionSource.PickedRelease)]
        public void should_refuse_a_file_of_unknown_size(VersionSource source)
        {
            Decide(Request(source, null, 1)).Reason.Should().Be(RefusalReason.UnknownCopy);
        }

        [Test]
        public void should_only_refuse_an_automatic_file_after_a_file_vanished()
        {
            var automatic = Request(VersionSource.Automatic, Hd, 1);
            var picked = Request(VersionSource.PickedRelease, Hd, 1);
            automatic.HasVanishedFile = true;
            picked.HasVanishedFile = true;

            Decide(automatic).Reason.Should().Be(RefusalReason.VanishedFile);
            Decide(picked).IsRefused.Should().BeFalse();
        }

        [Test]
        public void should_refuse_an_automatic_file_when_the_folder_has_an_unknown_video()
        {
            var request = Request(VersionSource.Automatic, Hd, 1);
            request.HasUnknownVideo = true;

            Decide(request).Reason.Should().Be(RefusalReason.UnknownVideo);
        }

        [TestCase(true, ReplacementOutcome.Extra)]
        [TestCase(false, ReplacementOutcome.Main)]
        public void should_always_keep_a_file_that_is_already_in_the_folder(bool hasMain, ReplacementOutcome outcome)
        {
            var request = Request(VersionSource.AlreadyInFolder, Hd, 1);
            request.HasVanishedFile = true;
            request.Existing = new List<ExistingVersion> { Version("a", Hd, hasMain, true, 1) };

            ShouldAdd(Decide(request), outcome, false);
        }

        [Test]
        public void should_never_replace_a_kept_file_automatically()
        {
            var decision = Decide(Request(VersionSource.Automatic, Hd, 1), Version("a", Hd, true, false, 1));

            decision.Reason.Should().Be(RefusalReason.ItemHasFile);
        }

        [Test]
        public void should_never_upgrade_hd_to_uhd_automatically()
        {
            var decision = Decide(Request(VersionSource.Automatic, Uhd, 1), Version("a", Hd, true, true, 1));

            decision.Reason.Should().Be(RefusalReason.ItemHasFile);
        }

        [TestCase(VersionSource.PickedRelease)]
        [TestCase(VersionSource.ManualImport)]
        public void should_keep_a_new_file_while_the_replaceable_one_is_missing(VersionSource source)
        {
            var missing = Version("a", Hd, true, false, 1);
            missing.IsMarked = true;

            ShouldAdd(Decide(Request(source, Hd, 1), missing), ReplacementOutcome.Extra, false);
            ShouldAdd(Decide(Request(source, Uhd, 1), missing), ReplacementOutcome.Extra, true);
        }

        [Test]
        public void should_replace_only_the_candidate_in_the_same_copy()
        {
            var hd = Version("hd", Hd, true, true, 1);
            var uhd = Version("uhd", Uhd, false, true, 1);

            var decision = Decide(Request(VersionSource.Automatic, Uhd, 1), hd, uhd);

            decision.Outcome.Should().Be(ReplacementOutcome.Extra);
            decision.Replaces.Should().Equal(uhd);
        }

        [Test]
        public void should_refuse_an_automatic_file_that_is_not_an_upgrade()
        {
            _comparer.UpgradeRejection = "equal";

            var decision = Decide(Request(VersionSource.Automatic, Hd, 1), Version("a", Hd, true, true, 1));

            decision.Reason.Should().Be(RefusalReason.NotAnUpgrade);
            decision.Message.Should().Be("equal");
        }

        [Test]
        public void should_refuse_a_lower_pick_and_add_a_lower_manual_import()
        {
            _comparer.LowerReason = "lower";
            var existing = Version("a", Hd, true, true, 1);

            Decide(Request(VersionSource.PickedRelease, Hd, 1), existing).Reason.Should().Be(RefusalReason.NotAnUpgrade);
            ShouldAdd(Decide(Request(VersionSource.ManualImport, Hd, 1), existing), ReplacementOutcome.Extra, false);
        }

        [Test]
        public void should_add_a_pick_next_to_a_kept_file_as_replaceable()
        {
            var decision = Decide(Request(VersionSource.PickedRelease, Hd, 1), Version("a", Hd, true, false, 1));

            ShouldAdd(decision, ReplacementOutcome.Extra, true);
        }

        [Test]
        public void should_not_replace_a_file_of_the_same_command()
        {
            var existing = Version("a", Hd, true, true, 1);
            existing.IsFromSameCommand = true;

            ShouldAdd(Decide(Request(VersionSource.ManualImport, Hd, 1), existing), ReplacementOutcome.Extra, false);
        }

        [Test]
        public void should_replace_two_single_episodes_with_a_double_episode()
        {
            var first = Version("1", Hd, true, true, 1);
            var second = Version("2", Hd, true, true, 2);

            var decision = Decide(Request(VersionSource.Automatic, Hd, 1, 2), first, second);

            decision.Outcome.Should().Be(ReplacementOutcome.Main);
            decision.Replaces.Should().BeEquivalentTo(new[] { first, second });
        }

        [Test]
        public void should_not_replace_a_double_episode_with_a_single_one()
        {
            var both = Version("1-2", Hd, true, true, 1, 2);

            Decide(Request(VersionSource.Automatic, Hd, 1), both).Reason.Should().Be(RefusalReason.PartialCoverage);
            ShouldAdd(Decide(Request(VersionSource.PickedRelease, Hd, 1), both), ReplacementOutcome.Extra, false);
        }

        [Test]
        public void should_not_replace_a_main_file_and_an_extra_version_together()
        {
            var main = Version("1", Uhd, true, true, 1);
            var otherMain = Version("2", Hd, true, false, 2);
            var extra = Version("2 extra", Uhd, false, true, 2);

            var automatic = Decide(Request(VersionSource.Automatic, Uhd, 1, 2), main, otherMain, extra);
            var picked = Decide(Request(VersionSource.PickedRelease, Uhd, 1, 2), main, otherMain, extra);

            automatic.Reason.Should().Be(RefusalReason.MainAndExtra);
            ShouldAdd(picked, ReplacementOutcome.Extra, false);
        }

        [Test]
        public void should_refuse_an_automatic_file_when_one_episode_has_a_kept_file()
        {
            var first = Version("1", Hd, true, true, 1);
            var second = Version("2", Hd, true, false, 2);

            Decide(Request(VersionSource.Automatic, Hd, 1, 2), first, second).Reason.Should().Be(RefusalReason.ItemHasFile);
        }

        /// <summary>
        /// Go through every combination of two existing files and check the rules that
        /// protect files, whatever the decision is.
        /// </summary>
        [Test]
        public void should_only_ever_replace_replaceable_files_in_the_same_copy()
        {
            var booleans = new[] { true, false };
            var copyIds = new int?[] { Hd, Uhd, null };
            var itemSets = new[] { new[] { 1 }, new[] { 2 }, new[] { 1, 2 } };

            var versions = (from copyId in copyIds
                            from isMain in booleans
                            from isReplaceable in booleans
                            from items in itemSets
                            select (copyId, isMain, isReplaceable, items)).ToList();

            foreach (var source in System.Enum.GetValues<VersionSource>())
            {
                foreach (var first in versions)
                {
                    foreach (var second in versions)
                    {
                        foreach (var copyId in copyIds)
                        {
                            foreach (var items in itemSets)
                            {
                                var request = Request(source, copyId, items);
                                var decision = Decide(request,
                                                      Version("a", first.copyId, first.isMain, first.isReplaceable, first.items),
                                                      Version("b", second.copyId, second.isMain, second.isReplaceable, second.items));

                                decision.Replaces.Should().NotContain(r => !r.IsReplaceable || r.CopyId != copyId || !r.Items.IsSubsetOf(request.Items));

                                if (decision.Replaceable)
                                {
                                    request.Existing.Except(decision.Replaces)
                                        .Should().NotContain(e => e.IsReplaceable && e.CopyId == copyId && e.Items.Overlaps(request.Items));
                                }

                                if (source == VersionSource.AlreadyInFolder || decision.IsRefused)
                                {
                                    decision.Replaces.Should().BeEmpty();
                                }
                            }
                        }
                    }
                }
            }
        }

        private ReplacementDecision Decide(ReplacementRequest request, params ExistingVersion[] existing)
        {
            request.Existing.AddRange(existing);

            return ReplacementPolicy.Decide(request, _comparer);
        }

        private static ReplacementRequest Request(VersionSource source, int? copyId, params int[] items)
        {
            return new ReplacementRequest { Source = source, CopyId = copyId, Items = items.ToHashSet() };
        }

        private static ExistingVersion Version(string path, int? copyId, bool isMain, bool isReplaceable, params int[] items)
        {
            return new ExistingVersion { RelativePath = path, CopyId = copyId, IsMain = isMain, IsReplaceable = isReplaceable, Items = items.ToHashSet() };
        }

        private static void ShouldAdd(ReplacementDecision decision, ReplacementOutcome outcome, bool isReplaceable)
        {
            decision.IsRefused.Should().BeFalse();
            decision.Outcome.Should().Be(outcome);
            decision.Replaceable.Should().Be(isReplaceable);
            decision.Replaces.Should().BeEmpty();
        }

        private class TestComparer : IVersionComparer
        {
            public string UpgradeRejection { get; set; }
            public string LowerReason { get; set; }

            public string GetUpgradeRejection(ExistingVersion existing)
            {
                return UpgradeRejection;
            }

            public string GetLowerReason(ExistingVersion existing)
            {
                return LowerReason;
            }
        }
    }
}
