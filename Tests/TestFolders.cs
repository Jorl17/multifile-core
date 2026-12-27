using System;
using System.IO;
using System.Linq;

namespace NzbDrone.Core.Test.Multifile
{
    public static class TestFolders
    {
        /// <summary>Copy a folder with everything in it. The destination must not have these files yet.</summary>
        public static void Copy(string source, string destination)
        {
            foreach (var folder in Directory.GetDirectories(source, "*", SearchOption.AllDirectories).Append(source))
            {
                Directory.CreateDirectory(folder.Replace(source, destination, StringComparison.Ordinal));
            }

            foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                File.Copy(file, file.Replace(source, destination, StringComparison.Ordinal));
            }
        }

        /// <summary>Delete the destination and copy the source there.</summary>
        public static void Restore(string source, string destination)
        {
            if (Directory.Exists(destination))
            {
                Directory.Delete(destination, true);
            }

            Copy(source, destination);
        }
    }
}
