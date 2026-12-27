using System;
using System.IO;
using System.Linq;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Multifile.Files;

namespace NzbDrone.Core.Multifile.Storage
{
    /// <summary>
    /// A file in the data folder with the id of our database. We compare it with
    /// the id in the database to notice a restored or replaced database.
    /// </summary>
    public class MarkerFile
    {
        public const string FileName = "multifile.id";

        private readonly IVersionFiles _files;
        private readonly string _path;

        public MarkerFile(IAppFolderInfo appFolderInfo, IVersionFiles files)
        {
            _files = files;
            _path = Path.Combine(appFolderInfo.GetAppDataPath(), FileName);
        }

        public bool Exists => File.Exists(_path);

        /// <summary>Return whether the id is in the file.</summary>
        public bool Contains(string databaseId)
        {
            return Exists && _files.ReadText(_path).Split('\n', StringSplitOptions.TrimEntries).Contains(databaseId);
        }

        /// <summary>Replace the content. There are two ids only while the id changes.</summary>
        public void Write(params string[] databaseIds)
        {
            _files.WriteText(_path, string.Join('\n', databaseIds));
        }
    }
}
