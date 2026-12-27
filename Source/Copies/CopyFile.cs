using System.Collections.Generic;
using NzbDrone.Core.MediaFiles.MediaInfo;

namespace NzbDrone.Core.Multifile.Copies
{
    /// <summary>What we read from the database about one video file to change the list of copies.</summary>
    public class CopyFile
    {
        public int OwnerId { get; set; }
        public string RelativePath { get; set; }

        /// <summary>The id of our row, or null for a main file without one.</summary>
        public int? RowId { get; set; }

        /// <summary>Whether the row is marked replaceable, also when the file is missing at the moment.</summary>
        public bool IsMarked { get; set; }

        /// <summary>The copy that a person set, or null.</summary>
        public int? SetCopyId { get; set; }

        public MediaInfoModel MediaInfo { get; set; }

        /// <summary>
        /// The items in the file. Two files share an item when one key is equal, so an
        /// item can have several keys, for example its id and its number.
        /// </summary>
        public HashSet<string> ItemKeys { get; set; } = new HashSet<string>();
    }
}
