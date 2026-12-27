using System.Collections.Generic;

namespace NzbDrone.Core.Multifile.Files
{
    /// <summary>
    /// The files that a person imports with one manual import. A file of the batch
    /// never replaces another file of the same batch.
    /// </summary>
    public class ManualImportBatch
    {
        public HashSet<string> ImportedPaths { get; } = new HashSet<string>();
    }
}
