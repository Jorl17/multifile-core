using System.Collections.Generic;

namespace NzbDrone.Core.Multifile.Files
{
    /// <summary>
    /// The files in the recycle bin that an import can still put back. This is also
    /// in the database, because the disk with the record can be away.
    /// </summary>
    public class OpenImport
    {
        public string RecordId { get; set; }
        public string RecycleBin { get; set; }
        public List<string> Files { get; set; }
    }
}
