using System;
using System.IO;
using System.Runtime.InteropServices;
using NUnit.Framework;

namespace NzbDrone.Core.Test.Multifile
{
    /// <summary>
    /// A folder on another file system than the test folder. The variable
    /// MULTIFILE_TEST_SECOND_DISK contains the path of one. Without it, we use the
    /// memory of the computer, and skip the test when that is not possible.
    /// </summary>
    public sealed class SecondDisk : IDisposable
    {
        private const string Variable = "MULTIFILE_TEST_SECOND_DISK";
        private const string MemoryFolder = "/dev/shm";

        public SecondDisk()
        {
            var parent = Environment.GetEnvironmentVariable(Variable);

            if (string.IsNullOrEmpty(parent))
            {
                parent = MemoryFolder;

                if (!Directory.Exists(parent))
                {
                    Assert.Ignore("There is no second file system for this test");
                }
            }

            Folder = Directory.CreateDirectory(Path.Combine(parent, Path.GetRandomFileName())).FullName;

            if (IsSameDisk())
            {
                Dispose();
                Assert.Fail($"'{parent}' is on the same disk as the test folder");
            }
        }

        public string Folder { get; }

        public void Dispose()
        {
            Directory.Delete(Folder, true);
        }

        /// <summary>A hard link is possible only inside one disk. The test folder contains the temporary folder of every test.</summary>
        private bool IsSameDisk()
        {
            var file = Path.Combine(TestContext.CurrentContext.TestDirectory, Path.GetRandomFileName());

            File.WriteAllText(file, string.Empty);

            try
            {
                return link(file, Path.Combine(Folder, "link")) == 0;
            }
            finally
            {
                File.Delete(file);
            }
        }

        [DllImport("libc")]
        private static extern int link(string oldPath, string newPath);
    }
}
