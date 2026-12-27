using System.Collections.Generic;

namespace NzbDrone.Core.Multifile.Decisions
{
    /// <summary>
    /// One video file that an owner already has. An owner has one folder and one id
    /// in the official tables.
    /// </summary>
    public class ExistingVersion
    {
        public string RelativePath { get; set; }

        /// <summary>
        /// The ids of the items in the file, for example one id for each episode. When
        /// an owner has only one item, this is the owner id.
        /// </summary>
        public HashSet<int> Items { get; set; } = new HashSet<int>();

        /// <summary>The id of the copy, or null when it is unknown.</summary>
        public int? CopyId { get; set; }

        /// <summary>True for the file in the official tables, false for an extra version.</summary>
        public bool IsMain { get; set; }

        /// <summary>
        /// True only when the file is marked replaceable and everything we stored
        /// about it still agrees with the disk and with the official tables.
        /// </summary>
        public bool IsReplaceable { get; set; }

        /// <summary>
        /// Whether the stored mark says that the file is replaceable. While the file is
        /// missing, for example, IsReplaceable is false, and it is true again when the
        /// file returns. So the file still counts as the replaceable one of its copy.
        /// </summary>
        public bool IsMarked { get; set; }

        /// <summary>True when the file was imported by the command that imports the new file.</summary>
        public bool IsFromSameCommand { get; set; }
    }
}
