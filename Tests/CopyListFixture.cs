using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.MediaFiles.MediaInfo;
using NzbDrone.Core.Multifile.Copies;

namespace NzbDrone.Core.Test.Multifile
{
    /// <summary>The rules for the list of copies and for a change of it, without a database.</summary>
    [TestFixture]
    public class CopyListFixture
    {
        private const int Uhd = 1;
        private const int Lower = 2;
        private const int New = -1;

        private readonly CopyList _firstList = List((Uhd, CopyStart.From2160p), (Lower, CopyStart.Lowest));

        [TestCase(3200, 1, CopyStart.From2160p)]
        [TestCase(3199, 2099, CopyStart.From1080p)]
        [TestCase(1, 2100, CopyStart.From2160p)]
        [TestCase(3201, 2101, CopyStart.From2160p)]
        [TestCase(1800, 1, CopyStart.From1080p)]
        [TestCase(1799, 999, CopyStart.From720p)]
        [TestCase(1, 1000, CopyStart.From1080p)]
        [TestCase(1801, 1001, CopyStart.From1080p)]
        [TestCase(1200, 1, CopyStart.From720p)]
        [TestCase(1199, 699, CopyStart.Lowest)]
        [TestCase(1, 700, CopyStart.From720p)]
        [TestCase(1201, 701, CopyStart.From720p)]
        [TestCase(3840, 1600, CopyStart.From2160p)]
        [TestCase(3840, 2160, CopyStart.From2160p)]
        [TestCase(2880, 2160, CopyStart.From2160p)]
        [TestCase(1920, 800, CopyStart.From1080p)]
        [TestCase(1440, 1080, CopyStart.From1080p)]
        [TestCase(2560, 1440, CopyStart.From1080p)]
        [TestCase(1280, 534, CopyStart.From720p)]
        [TestCase(960, 720, CopyStart.From720p)]
        [TestCase(2160, 3840, CopyStart.From2160p)]
        [TestCase(1080, 1920, CopyStart.From1080p)]
        [TestCase(720, 1280, CopyStart.From1080p)]
        [TestCase(2800, 2076, CopyStart.From1080p)]
        [TestCase(1400, 990, CopyStart.From720p)]
        [TestCase(948, 692, CopyStart.Lowest)]
        [TestCase(720, 576, CopyStart.Lowest)]
        [TestCase(0, 0, null)]
        [TestCase(1920, 0, null)]
        public void should_classify_a_picture_with_the_official_limits(int width, int height, CopyStart? size)
        {
            PictureSizes.FromPicture(width, height).Should().Be(size);
        }

        [Test]
        public void should_find_exactly_one_copy_for_every_size()
        {
            var list = List((1, CopyStart.From2160p), (2, CopyStart.From720p), (3, CopyStart.Lowest));

            list.FindBySize(CopyStart.From2160p).Id.Should().Be(1);
            list.FindBySize(CopyStart.From1080p).Id.Should().Be(2);
            list.FindBySize(CopyStart.From720p).Id.Should().Be(2);
            list.FindBySize(CopyStart.Lowest).Id.Should().Be(3);
            list.Copies.Select(c => (int?)list.GetRange(c).UpTo).Should().Equal(null, 2160, 720);
        }

        [TestCase("", CopyStart.Lowest, "name")]
        [TestCase(" ", CopyStart.Lowest, "name")]
        [TestCase("4k", CopyStart.Lowest, "same name")]
        [TestCase("Lower", CopyStart.From2160p, "same size")]
        [TestCase("Lower", CopyStart.From720p, "lowest")]
        [TestCase("Lower", (CopyStart)480, "2160p, 1080p, 720p")]
        public void should_refuse_a_list_that_breaks_a_rule(string name, CopyStart start, string message)
        {
            var list = new CopyList(new[] { new MultifileCopy { Id = 1, Name = "4K", Start = CopyStart.From2160p }, new MultifileCopy { Id = 2, Name = name, Start = start } });

            Assert.Throws<InvalidCopyListException>(list.Validate).Message.Should().Contain(message);
        }

        [Test]
        public void should_keep_a_file_when_its_copy_gets_a_larger_range()
        {
            var change = Change(List((Lower, CopyStart.Lowest)), File(1920));

            change.BecomesKept.Should().ContainSingle();
            change.Moves.Should().BeEmpty();
        }

        [TestCase(Uhd, CopyStart.From1080p, Lower, CopyStart.Lowest, 1280, false)]
        [TestCase(Uhd, CopyStart.From1080p, Lower, CopyStart.Lowest, 3840, true)]
        [TestCase(Uhd, CopyStart.From1080p, Lower, CopyStart.Lowest, 1920, true)]
        [TestCase(Lower, CopyStart.From2160p, Uhd, CopyStart.Lowest, 1920, true)]
        [TestCase(Lower, CopyStart.From2160p, Uhd, CopyStart.Lowest, 3840, true)]
        public void should_keep_a_file_when_a_start_changes_and_more_releases_could_replace_it(int highId, CopyStart highStart, int lowId, CopyStart lowStart, int width, bool isKept)
        {
            Change(List((highId, highStart), (lowId, lowStart)), File(width)).BecomesKept.Any().Should().Be(isKept);
        }

        [TestCase(1280)]
        [TestCase(1920)]
        [TestCase(3840)]
        public void should_leave_a_file_replaceable_when_its_copy_is_split(int width)
        {
            var change = Change(List((Uhd, CopyStart.From2160p), (New, CopyStart.From1080p), (Lower, CopyStart.Lowest)), File(width));

            change.BecomesKept.Should().BeEmpty();
            change.Moves.Select(m => (m.From.Id, m.To.Id)).Should().BeEquivalentTo(width == 1920 ? new[] { (Lower, New) } : Array.Empty<(int, int)>());
        }

        [Test]
        public void should_keep_a_file_that_moves_to_another_existing_copy()
        {
            // The new range is inside the old one, but the other copy has its own profile settings.
            Change(List((New, CopyStart.From2160p), (Uhd, CopyStart.From1080p), (Lower, CopyStart.Lowest)), File(1920)).BecomesKept.Should().ContainSingle();
        }

        [Test]
        public void should_keep_two_files_of_one_item_that_were_in_the_same_copy_or_are_in_it_now()
        {
            var split = List((Uhd, CopyStart.From2160p), (New, CopyStart.From1080p), (Lower, CopyStart.Lowest));

            Change(split, File(1920), File(1280)).BecomesKept.Should().HaveCount(2);
            Change(split, File(1920), File(3840)).BecomesKept.Should().BeEmpty();
            Change(List((Lower, CopyStart.Lowest)), File(1920), File(3840)).BecomesKept.Should().HaveCount(2);
            Change(split, File(1920, "1"), File(1280, "2")).BecomesKept.Should().BeEmpty();
            Change(split, File(1920, "1", "2"), File(1280, "2"), File(1280, "3")).BecomesKept.Should().HaveCount(2);
        }

        [Test]
        public void should_measure_a_file_again_when_its_copy_is_removed()
        {
            var measured = File(1920);
            var unknown = File(0, "2");
            measured.SetCopyId = Uhd;
            unknown.SetCopyId = Uhd;

            var change = Change(List((Lower, CopyStart.Lowest)), measured, unknown);

            change.Moves.Single(m => m.File == measured).To.Id.Should().Be(Lower);
            change.Moves.Single(m => m.File == unknown).To.Should().BeNull();
            change.BecomesKept.Should().HaveCount(2);
        }

        [Test]
        public void should_keep_a_file_with_a_missing_copy()
        {
            var file = File(1920);
            file.SetCopyId = 99;

            _firstList.GetCopyId(file.SetCopyId, file.MediaInfo).Should().BeNull();
            Change(_firstList, file).BecomesKept.Should().ContainSingle();
        }

        [Test]
        public void should_never_make_more_releases_able_to_replace_a_file()
        {
            var widths = new Dictionary<CopyStart, int> { { CopyStart.Lowest, 720 }, { CopyStart.From720p, 1280 }, { CopyStart.From1080p, 1920 }, { CopyStart.From2160p, 3840 } };
            var oldLists = GetLists(1, 2, 3, 4).ToList();
            var newLists = oldLists.Concat(GetLists(2, 1, -1, 3)).Concat(GetLists(-1, 1, 2, -2)).ToList();
            var replaceable = 0;

            foreach (var oldList in oldLists)
            {
                foreach (var newList in newLists.Where(l => l.Copies.All(c => c.Id < 0 || oldList.Find(c.Id) != null)))
                {
                    foreach (var (size, width) in widths)
                    {
                        if (new CopyListChange(oldList, newList, new List<CopyFile> { File(width) }).BecomesKept.Any())
                        {
                            continue;
                        }

                        replaceable++;

                        var before = oldList.FindBySize(size);
                        var after = newList.FindBySize(size);

                        (after.Id == before.Id || after.Id < 0).Should().BeTrue();
                        widths.Keys.Where(s => newList.FindBySize(s) == after).Should().OnlyContain(s => oldList.FindBySize(s) == before);
                    }
                }
            }

            replaceable.Should().BeGreaterThan(0);
        }

        [Test]
        public void should_have_another_token_for_another_list_or_result()
        {
            var list = List((Lower, CopyStart.Lowest));
            var token = Change(list, File(1920)).Token;

            Change(list, File(1920)).Token.Should().Be(token);
            Change(list).Token.Should().NotBe(token);
            Change(_firstList, File(1920)).Token.Should().NotBe(token);
        }

        /// <summary>Return every possible list of starts, with the ids from the highest copy to the lowest.</summary>
        private static IEnumerable<CopyList> GetLists(params int[] ids)
        {
            var starts = new[] { CopyStart.From2160p, CopyStart.From1080p, CopyStart.From720p };

            for (var choice = 0; choice < 8; choice++)
            {
                var chosen = starts.Where((_, i) => (choice & (1 << i)) != 0).Append(CopyStart.Lowest);

                yield return List(chosen.Select((start, i) => (ids[i], start)).ToArray());
            }
        }

        private static CopyList List(params (int Id, CopyStart Start)[] copies)
        {
            return new CopyList(copies.Select(c => new MultifileCopy { Id = c.Id, Name = $"{c.Id}", Start = c.Start }));
        }

        private static CopyFile File(int width, params string[] items)
        {
            return new CopyFile
            {
                OwnerId = 1,
                RowId = 1,
                RelativePath = $"{width}.mkv",
                IsMarked = true,
                MediaInfo = new MediaInfoModel { Width = width, Height = width * 9 / 16 },
                ItemKeys = (items.Any() ? items : new[] { "1" }).ToHashSet()
            };
        }

        private CopyListChange Change(CopyList newList, params CopyFile[] files)
        {
            return new CopyListChange(_firstList, newList, files.ToList());
        }
    }
}
