using System;

namespace NzbDrone.Core.Multifile.Storage
{
    /// <summary>
    /// A file that was in the library and disappeared from the disk. We remember it
    /// until it returns or a person removes the entry.
    /// </summary>
    public partial class VanishedFile
    {
        public string RelativePath { get; set; }
        public long Size { get; set; }
        public DateTime Noticed { get; set; }

        /// <summary>
        /// Whether automatic sources skip the item. This ends when a person picks
        /// another release for it.
        /// </summary>
        public bool BlocksAutomatic { get; set; } = true;
    }
}
