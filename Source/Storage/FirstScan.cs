using System;
using System.Linq;
using NzbDrone.Common.Serializer;

namespace NzbDrone.Core.Multifile.Storage
{
    /// <summary>
    /// The state of the full scan after a database is adopted or restored. Until a
    /// folder is scanned, it can contain copies that we do not know.
    /// </summary>
    public interface IFirstScan
    {
        /// <summary>Return the state, or null when no scan is open.</summary>
        FirstScanState GetState();

        /// <summary>
        /// Return whether automatic grabs for the owner have to wait: for every owner
        /// during the scan, and after it only for the ones we could not scan.
        /// </summary>
        bool BlocksAutomaticGrab(int ownerId);

        /// <summary>
        /// Note that the full scan has reached the owner. It counts as skipped until
        /// its scan is complete.
        /// </summary>
        void Start(int ownerId);

        void MarkScanned(int ownerId);

        /// <summary>Note that the full scan has tried every owner.</summary>
        void Finish();
    }

    public class FirstScan : IFirstScan
    {
        private readonly IMultifileStateRepository _stateRepository;

        // A scan of one owner and the full scan can change the state at the same time.
        private readonly object _lock = new object();

        public FirstScan(IMultifileStateRepository stateRepository)
        {
            _stateRepository = stateRepository;
        }

        public FirstScanState GetState()
        {
            var value = _stateRepository.GetValue(MultifileStateKind.FirstScan);

            return string.IsNullOrEmpty(value) ? null : Json.Deserialize<FirstScanState>(value);
        }

        public bool BlocksAutomaticGrab(int ownerId)
        {
            var state = GetState();

            return state != null && (!state.HasFinished || state.SkippedOwnerIds.Contains(ownerId));
        }

        public void Start(int ownerId)
        {
            lock (_lock)
            {
                var state = GetState() ?? new FirstScanState();

                state.LastOwnerId = Math.Max(state.LastOwnerId, ownerId);
                state.SkippedOwnerIds.Add(ownerId);
                Store(state);
            }
        }

        public void MarkScanned(int ownerId)
        {
            lock (_lock)
            {
                var state = GetState();

                if (state != null && state.SkippedOwnerIds.Remove(ownerId))
                {
                    Store(state);
                }
            }
        }

        public void Finish()
        {
            lock (_lock)
            {
                var state = GetState() ?? new FirstScanState();

                state.HasFinished = true;
                Store(state);
            }
        }

        private void Store(FirstScanState state)
        {
            var isClosed = state.HasFinished && !state.SkippedOwnerIds.Any();

            _stateRepository.SetValue(MultifileStateKind.FirstScan, isClosed ? null : state.ToJson());
        }
    }
}
