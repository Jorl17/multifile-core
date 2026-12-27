namespace NzbDrone.Common.Multifile
{
    public interface IExclusiveRename
    {
        /// <summary>
        /// Rename a file or folder, and throw when the new name exists. The system checks
        /// that in one step, so we never overwrite a file that appears at the last moment.
        /// Return false when the paths are on different disks, and null when the system or
        /// the disk does not support this kind of rename.
        /// </summary>
        bool? TryRename(string source, string destination);
    }
}
