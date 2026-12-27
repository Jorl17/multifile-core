using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Multifile.Files;

namespace NzbDrone.Core.Test.Multifile
{
    [TestFixture]
    public class OwnerLocksFixture
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

        private readonly OwnerLocks _locks = new OwnerLocks();

        [Test]
        public void should_let_only_one_thread_work_on_an_owner()
        {
            var active = 0;
            var mostActive = 0;

            Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 8 }, _ =>
            {
                for (var i = 0; i < 50; i++)
                {
                    using (_locks.Enter(1))
                    {
                        mostActive = Math.Max(mostActive, Interlocked.Increment(ref active));
                        Thread.Yield();
                        Interlocked.Decrement(ref active);
                    }
                }
            });

            mostActive.Should().Be(1);
        }

        [Test]
        public void should_not_wait_for_another_owner()
        {
            using var first = _locks.Enter(1);

            Task.Run(() =>
            {
                using var second = _locks.TryEnter(2, TimeSpan.Zero);
                return second != null;
            }).Result.Should().BeTrue();
        }

        [Test]
        public void should_enter_again_on_the_same_thread_until_every_lock_is_released()
        {
            var outer = _locks.Enter(1);

            using (_locks.Enter(1))
            {
            }

            IsFreeForOthers().Should().BeFalse();
            outer.Dispose();
            IsFreeForOthers().Should().BeTrue();
        }

        [Test]
        public void should_wait_until_the_other_thread_is_ready()
        {
            var isReleased = false;
            var ownerLock = _locks.Enter(1);

            var waiting = Task.Run(() =>
            {
                using (_locks.Enter(1))
                {
                    return isReleased;
                }
            });

            waiting.Wait(100).Should().BeFalse();
            isReleased = true;
            ownerLock.Dispose();

            waiting.Wait(Timeout).Should().BeTrue();
            waiting.Result.Should().BeTrue();
        }

        [Test]
        public void should_enter_again_while_another_thread_waits_for_all_owners()
        {
            var outer = _locks.Enter(1);

            var listChange = Task.Run(() =>
            {
                using var allOwnersLock = _locks.TryEnterAll(Timeout);
                return allOwnersLock != null;
            });

            SpinWait.SpinUntil(() => _locks.IsWaitingForAll, Timeout).Should().BeTrue();
            listChange.Wait(100).Should().BeFalse();

            using (var sameOwner = _locks.TryEnter(1, TimeSpan.Zero))
            using (var otherOwner = _locks.TryEnter(2, TimeSpan.Zero))
            {
                sameOwner.Should().NotBeNull();
                otherOwner.Should().NotBeNull();
            }

            listChange.IsCompleted.Should().BeFalse();
            outer.Dispose();
            listChange.Wait(Timeout).Should().BeTrue();
            listChange.Result.Should().BeTrue();
            _locks.IsWaitingForAll.Should().BeFalse();
        }

        [Test]
        public void should_exclude_everything_else_while_a_thread_has_all_owners()
        {
            Task shared;

            using (_locks.TryEnterAll(TimeSpan.Zero))
            {
                IsFreeForOthers().Should().BeFalse();
                shared = Task.Run(() => _locks.EnterShared().Dispose());
                shared.Wait(100).Should().BeFalse();
            }

            shared.Wait(Timeout).Should().BeTrue();
            IsFreeForOthers().Should().BeTrue();
        }

        [Test]
        public void should_name_the_active_owners_when_not_all_owners_are_free()
        {
            using var ownerLock = _locks.Enter(7);

            Task.Run(() => _locks.TryEnterAll(TimeSpan.Zero) == null && _locks.GetActiveOwners().Single() == 7).Result.Should().BeTrue();
            IsFreeForOthers().Should().BeTrue();
        }

        private bool IsFreeForOthers()
        {
            return Task.Run(() =>
            {
                using var ownerLock = _locks.TryEnter(1, TimeSpan.Zero);
                return ownerLock != null;
            }).Result;
        }
    }
}
