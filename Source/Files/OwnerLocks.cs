using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace NzbDrone.Core.Multifile.Files
{
    /// <summary>
    /// Locks for the files of one owner and for all owners at once. The same thread
    /// can enter again. Dispose every result on the thread that entered.
    /// </summary>
    public interface IOwnerLocks
    {
        /// <summary>Wait until no other thread works on the files of the owner.</summary>
        IDisposable Enter(int ownerId);

        /// <summary>Return null when another thread still works on the files after the timeout.</summary>
        IDisposable TryEnter(int ownerId, TimeSpan timeout);

        /// <summary>
        /// Exclude only a change that needs all owners. Use this to write rows that do
        /// not belong to the files of one owner.
        /// </summary>
        IDisposable EnterShared();

        /// <summary>
        /// Wait until no other thread has any of the other locks, or return null after
        /// the timeout. A thread that already has a lock must not call this.
        /// </summary>
        IDisposable TryEnterAll(TimeSpan timeout);

        /// <summary>Whether a thread has the lock for all owners or waits for it.</summary>
        bool IsWaitingForAll { get; }

        /// <summary>Return the ids of the owners whose files are locked at the moment.</summary>
        List<int> GetActiveOwners();
    }

    public class OwnerLocks : IOwnerLocks
    {
        private readonly ConcurrentDictionary<int, object> _locks = new ConcurrentDictionary<int, object>();

        // Every lock of one owner contains the read part, so no caller can forget it. A
        // thread that has the read part can enter it again while a writer waits.
        private readonly ReaderWriterLockSlim _allOwnersLock = new ReaderWriterLockSlim(LockRecursionPolicy.SupportsRecursion);

        private int _threadsForAll;

        public bool IsWaitingForAll => Volatile.Read(ref _threadsForAll) > 0;

        public IDisposable Enter(int ownerId)
        {
            return TryEnter(ownerId, Timeout.InfiniteTimeSpan);
        }

        public IDisposable TryEnter(int ownerId, TimeSpan timeout)
        {
            var watch = Stopwatch.StartNew();

            if (!_allOwnersLock.TryEnterReadLock(timeout))
            {
                return null;
            }

            var ownerLock = _locks.GetOrAdd(ownerId, _ => new object());

            if (!Monitor.TryEnter(ownerLock, GetRemainingTime(timeout, watch)))
            {
                _allOwnersLock.ExitReadLock();
                return null;
            }

            return new Release(() =>
            {
                Monitor.Exit(ownerLock);
                _allOwnersLock.ExitReadLock();
            });
        }

        public IDisposable EnterShared()
        {
            _allOwnersLock.EnterReadLock();

            return new Release(_allOwnersLock.ExitReadLock);
        }

        public IDisposable TryEnterAll(TimeSpan timeout)
        {
            var hasEntered = false;

            Interlocked.Increment(ref _threadsForAll);

            try
            {
                hasEntered = _allOwnersLock.TryEnterWriteLock(timeout);
            }
            finally
            {
                if (!hasEntered)
                {
                    Interlocked.Decrement(ref _threadsForAll);
                }
            }

            if (!hasEntered)
            {
                return null;
            }

            return new Release(() =>
            {
                _allOwnersLock.ExitWriteLock();
                Interlocked.Decrement(ref _threadsForAll);
            });
        }

        public List<int> GetActiveOwners()
        {
            return _locks.Where(l => IsLocked(l.Value)).Select(l => l.Key).OrderBy(id => id).ToList();
        }

        private static bool IsLocked(object ownerLock)
        {
            if (!Monitor.TryEnter(ownerLock))
            {
                return true;
            }

            Monitor.Exit(ownerLock);

            return false;
        }

        private static TimeSpan GetRemainingTime(TimeSpan timeout, Stopwatch watch)
        {
            if (timeout == Timeout.InfiniteTimeSpan)
            {
                return timeout;
            }

            return timeout > watch.Elapsed ? timeout - watch.Elapsed : TimeSpan.Zero;
        }

        private sealed class Release : IDisposable
        {
            private Action _exit;

            public Release(Action exit)
            {
                _exit = exit;
            }

            public void Dispose()
            {
                _exit?.Invoke();
                _exit = null;
            }
        }
    }
}
