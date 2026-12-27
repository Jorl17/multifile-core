using NzbDrone.Core.Datastore;

namespace NzbDrone.Core.Multifile.Storage
{
    public enum MultifileStateKind
    {
        SchemaNumber = 1,
        DatabaseId = 2,
        VanishedFile = 3,
        RemovalRule = 4,
        FirstScan = 5,

        /// <summary>The folder and the id of the recycle bin.</summary>
        RecycleBin = 6,

        /// <summary>A text for a person about an import that we closed without finishing or undoing it.</summary>
        Warning = 7,

        /// <summary>A move of the folder of an owner that has started.</summary>
        FolderMove = 8,

        /// <summary>The files in the recycle bin that an open import refers to.</summary>
        OpenImport = 9,
        EarlierDatabaseIds = 10
    }

    public class MultifileState : ModelBase
    {
        public MultifileStateKind Kind { get; set; }

        /// <summary>The owner id for a vanished file, a warning, a folder move or an open import, and 0 for everything else.</summary>
        public int OwnerId { get; set; }

        public string Value { get; set; }
    }
}
