namespace NzbDrone.Core.Multifile.Decisions
{
    /// <summary>
    /// How a new file was chosen. Automatic is the default because its rules are
    /// the strictest.
    /// </summary>
    public enum VersionSource
    {
        Automatic = 0,

        /// <summary>A person picked the release.</summary>
        PickedRelease = 1,

        /// <summary>A person chose the file in a manual import.</summary>
        ManualImport = 2,

        /// <summary>The file was already in the folder of the item.</summary>
        AlreadyInFolder = 3
    }
}
