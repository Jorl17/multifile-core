namespace NzbDrone.Common.Multifile
{
    public interface IFolderMover
    {
        /// <summary>
        /// Move a folder without overwriting a file or deleting one that we did not
        /// move. When both paths lead to the same folder, change only its name or the
        /// saved path. Throw when that is not possible or when the move failed. The
        /// result false means that nothing was done, and our implementation never
        /// returns it, because the official move can delete files in these cases.
        /// </summary>
        bool TryMove(string source, string destination);
    }
}
