using System.Collections.Generic;

namespace NzbDrone.Core.Multifile.Storage
{
    /// <summary>
    /// How far the first scan of an existing library is. We scan the owners in the
    /// order of their ids, so a restart can continue after the last one.
    /// </summary>
    public class FirstScanState
    {
        public int LastOwnerId { get; set; }

        /// <summary>True when we have tried every owner once.</summary>
        public bool HasFinished { get; set; }

        /// <summary>The owners whose folder could not be scanned, for example because a disk was missing.</summary>
        public HashSet<int> SkippedOwnerIds { get; set; } = new HashSet<int>();
    }
}
