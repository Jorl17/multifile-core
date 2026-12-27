using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Multifile
{
    /// <summary>
    /// Set MULTIFILE_TEST_SEEDS and MULTIFILE_TEST_STEPS for a longer run with new
    /// seeds. To repeat a failure, set MULTIFILE_TEST_FIRST_SEED to its seed, or add
    /// the seed to the fixed test cases.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class RandomSequenceFixture : TestBase
    {
        /// <summary>
        /// In at most this many of 100 sequences a known limit can have an effect. With more,
        /// a new fault can be hidden behind the limit. The numbers are about two times the
        /// usual one for a new library, and more for the rare limits.
        /// </summary>
        private static readonly Dictionary<KnownLimit, int> MostPerHundred = new Dictionary<KnownLimit, int>
        {
            { KnownLimit.ChangeBelowMountOfNewLibrary, 20 },
            { KnownLimit.ChangeBelowMountAfterRemoval, 2 },
            { KnownLimit.MarkOfFileBelowMount, 2 },
            { KnownLimit.FileLeftWithoutOwner, 2 },
            { KnownLimit.EntryOfOpenImport, 2 }
        };

        private readonly Dictionary<KnownLimit, List<int>> _seedsWithLimit = Enum.GetValues<KnownLimit>().ToDictionary(limit => limit, _ => new List<int>());
        private int _missingItemCount;
        private int _blockedOwnerCount;

        [TestCase(1, 60)]
        [TestCase(2, 60)]
        [TestCase(3, 60)]
        [TestCase(4, 60)]
        [TestCase(5, 60)]
        [TestCase(6, 60)]
        [TestCase(7, 60)]
        [TestCase(8, 60)]
        [TestCase(243079579, 60)]
        public void should_never_lose_a_kept_file(int seed, int steps)
        {
            Run(seed, steps, false).Should().BeNull();
        }

        [TestCase(1, 60)]
        [TestCase(2, 60)]
        [TestCase(3, 60)]
        [TestCase(4, 60)]
        [TestCase(5, 60)]
        [TestCase(6, 60)]
        [TestCase(5055, 100)]
        [TestCase(8042, 100)]
        [TestCase(8099, 100)]
        [TestCase(10077, 100)]
        [TestCase(11001, 100)]
        [TestCase(20111, 100)]
        [TestCase(20286, 100)]
        [TestCase(20438, 100)]
        [TestCase(20539, 100)]
        [TestCase(20839, 100)]
        [TestCase(20854, 100)]
        [TestCase(30073, 100)]
        public void should_never_lose_a_kept_file_with_two_owners_and_disks(int seed, int steps)
        {
            Run(seed, steps, true).Should().BeNull();
        }

        [Test]
        public void should_never_lose_a_kept_file_with_new_seeds()
        {
            var count = ReadNumber("MULTIFILE_TEST_SEEDS", 0);

            if (count == 0)
            {
                Assert.Ignore("Set MULTIFILE_TEST_SEEDS to run new seeds");
            }

            var steps = ReadNumber("MULTIFILE_TEST_STEPS", 60);
            var first = ReadNumber("MULTIFILE_TEST_FIRST_SEED", new Random().Next(int.MaxValue / 2));
            var failures = Enumerable.Range(first, count).Select(seed => Run(seed, steps, true)).Where(failure => failure != null).ToList();
            var result = $"Random sequences: {count} seeds from {first}, {steps} steps each, {failures.Count} failed, {_missingItemCount} files for a missing item, {_blockedOwnerCount} blocked owners, {DescribeLimits()}";

            TestContext.Progress.WriteLine(result);

            if (failures.Any())
            {
                Assert.Fail(string.Join(Environment.NewLine, failures.Prepend(result)));
            }

            foreach (var (limit, seeds) in _seedsWithLimit)
            {
                seeds.Count.Should().BeLessThanOrEqualTo(MostAllowed(limit, count), "the limit {0} is rare ({1})", limit, string.Join(", ", seeds));
            }
        }

        /// <summary>Return how many of these sequences can reach the limit. We allow a few more in a small set, because there the number varies more.</summary>
        private static int MostAllowed(KnownLimit limit, int sequences)
        {
            return Math.Max(MostPerHundred[limit], (int)Math.Ceiling(sequences * MostPerHundred[limit] / 100.0));
        }

        private string DescribeLimits()
        {
            return string.Join(", ", _seedsWithLimit.Select(l => $"{l.Key} in {l.Value.Count} [{string.Join(" ", l.Value)}]"));
        }

        /// <summary>Return null, or the error with the seed and all steps.</summary>
        private string Run(int seed, int steps, bool isWide)
        {
            using var secondDisk = isWide ? new SecondDisk() : null;
            var folder = Path.Combine(TempFolder, seed.ToString());
            var sequence = new RandomSequence(folder, seed, secondDisk);

            try
            {
                sequence.Run(steps);
                sequence.SeenCount.Should().BeGreaterThan(5);

                return null;
            }
            catch (Exception e)
            {
                return $"SEED {seed} FAILED: {e}{Environment.NewLine}{sequence.Steps}";
            }
            finally
            {
                foreach (var limit in sequence.LimitCounts.Keys)
                {
                    _seedsWithLimit[limit].Add(seed);
                }

                _missingItemCount += sequence.MissingItemCount;
                _blockedOwnerCount += sequence.BlockedOwnerCount;
                Directory.Delete(folder, true);
            }
        }

        private static int ReadNumber(string variable, int defaultValue)
        {
            return int.TryParse(Environment.GetEnvironmentVariable(variable), out var number) ? number : defaultValue;
        }
    }
}
