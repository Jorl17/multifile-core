using System.Collections.Generic;

namespace NzbDrone.Core.Multifile.Decisions
{
    public class ReplacementRequest
    {
        /// <summary>The ids of the items in the new file, for example one id for each episode.</summary>
        public HashSet<int> Items { get; set; } = new HashSet<int>();

        /// <summary>The id of the copy of the new file, or null when it is unknown.</summary>
        public int? CopyId { get; set; }

        public VersionSource Source { get; set; }

        /// <summary>
        /// True when a file of one of the items disappeared from the disk and
        /// nobody has picked another one since.
        /// </summary>
        public bool HasVanishedFile { get; set; }

        /// <summary>
        /// True when the folder contains a video of one of the items that is in
        /// neither the official table nor ours.
        /// </summary>
        public bool HasUnknownVideo { get; set; }

        /// <summary>Every main file, extra version and unknown video of the owner.</summary>
        public List<ExistingVersion> Existing { get; set; } = new List<ExistingVersion>();
    }
}
