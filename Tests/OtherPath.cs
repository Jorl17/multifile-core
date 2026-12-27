using System;
using System.IO;

namespace NzbDrone.Core.Test.Multifile
{
    /// <summary>A second path to a folder. We use a link, because mounting a folder twice is possible only for an administrator.</summary>
    public sealed class OtherPath : IDisposable
    {
        public OtherPath(string folder, string path)
        {
            Path = path;
            Directory.CreateSymbolicLink(path, folder);
        }

        public string Path { get; }

        public void Dispose()
        {
            File.Delete(Path);
        }
    }
}
