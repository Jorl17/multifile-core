using System.IO;

namespace NzbDrone.Common.Multifile
{
    /// <summary>
    /// A rename that changes only upper and lower case goes through a temporary
    /// name. After a crash, the file still has that name and a scan does not find it.
    /// </summary>
    public static class BackupFiles
    {
        public const string Suffix = ".backup~";

        public static void EnsureFree(string backupPath)
        {
            if (File.Exists(backupPath) || FolderLinks.IsLink(backupPath))
            {
                throw new IOException($"'{backupPath}' exists. It can be a file from a rename that did not finish");
            }
        }
    }
}
