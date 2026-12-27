using System;
using System.Collections.Generic;
using NzbDrone.Core.Multifile.Decisions;
using NzbDrone.Core.Multifile.Storage;

namespace NzbDrone.Core.Multifile.Files
{
    public enum ReplacementStep
    {
        /// <summary>We are making the temporary file. No library file has moved.</summary>
        Preparing = 1,

        /// <summary>We are moving the old files to our folder, and from there to the recycle bin.</summary>
        Recycling = 2,

        /// <summary>
        /// Every old file is in the recycle bin. We are giving the new file its final
        /// name and updating the database.
        /// </summary>
        Placing = 3,

        /// <summary>The database is up to date. Only the import source can still be there.</summary>
        Stored = 4,

        /// <summary>
        /// The import failed. Every old file is back, and we are removing the temporary
        /// file.
        /// </summary>
        Undoing = 5
    }

    public class ReplacedFile
    {
        public string RelativePath { get; set; }
        public long Size { get; set; }

        /// <summary>The id of the row in the official table, or null for an extra version.</summary>
        public int? OfficialFileId { get; set; }

        /// <summary>
        /// The name of the file in our folder while we move it. Another program cannot
        /// replace it there.
        /// </summary>
        public string AsidePath { get; set; }

        public string RecycleBinPath { get; set; }
    }

    /// <summary>
    /// Everything we need to finish or undo an import after a crash. We save it as
    /// a file in the folder of the owner, so restoring the database does not remove
    /// it. All paths except the recycle bin and the source are relative to that folder.
    /// </summary>
    public class ReplacementRecord
    {
        public string Id { get; set; }
        public int OwnerId { get; set; }

        /// <summary>The id of the database at the start of the operation.</summary>
        public string DatabaseId { get; set; }

        public DateTime Started { get; set; }
        public ReplacementStep Step { get; set; }
        public string TemporaryPath { get; set; }

        /// <summary>The new file. Its relative path is the final path.</summary>
        public MultifileFile NewFile { get; set; }

        public ReplacementOutcome Outcome { get; set; }
        public List<ReplacedFile> OldFiles { get; set; } = new List<ReplacedFile>();

        /// <summary>The recycle bin with the old files, or null when nothing is replaced.</summary>
        public RecycleBin RecycleBin { get; set; }

        public string SourcePath { get; set; }

        /// <summary>The date of the source at the start. We delete only the file that we imported.</summary>
        public DateTime SourceModified { get; set; }

        /// <summary>Whether to delete the source at the end, because the import is a move.</summary>
        public bool DeleteSource { get; set; }

        public string DownloadId { get; set; }
        public string SourceTitle { get; set; }
    }
}
