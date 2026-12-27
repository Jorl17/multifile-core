namespace NzbDrone.Core.Multifile.Files
{
    public enum FolderMoveStep
    {
        /// <summary>We have not changed anything.</summary>
        Preparing = 0,

        /// <summary>The files are in one of the two folders or in the temporary one.</summary>
        Renaming = 1,

        /// <summary>The source is complete, and the destination can contain some of the copies.</summary>
        Copying = 2,

        /// <summary>The destination is complete, and we may have deleted files of the source.</summary>
        InPlace = 3
    }

    /// <summary>A move of the folder of an owner that has started.</summary>
    public class FolderMove
    {
        public string Source { get; set; }
        public string Destination { get; set; }
        public string TemporaryPath { get; set; }
        public FolderMoveStep Step { get; set; }
    }
}
