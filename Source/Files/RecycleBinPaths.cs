using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Serializer;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Multifile.Decisions;
using NzbDrone.Core.Multifile.Storage;

namespace NzbDrone.Core.Multifile.Files
{
    public interface IRecycleBinPaths
    {
        /// <summary>
        /// Return the recycle bin in use, or null when none is set or its disk is not
        /// mounted. We write an id file into a new recycle bin and remember the id. A
        /// known folder without its id file is not the recycle bin that we know.
        /// </summary>
        RecycleBin Find();

        /// <summary>Return whether a recycle bin is set that we cannot use at the moment.</summary>
        bool IsUnavailable { get; }

        /// <summary>
        /// Accept a folder as the recycle bin, also when its id file is missing. Call this
        /// only after a person changed the path, and before the setting is saved. Throw when
        /// the id file is missing and an open import has files in this recycle bin.
        /// </summary>
        void Confirm(string path);

        /// <summary>Return whether an open import can still put this file back, or a file in this folder.</summary>
        bool IsInUse(string path);

        /// <summary>Return whether the disk with this recycle bin is mounted.</summary>
        bool IsPresent(RecycleBin recycleBin);

        /// <summary>
        /// Return a free path in the recycle bin for a file of the owner. The paths
        /// in the last list count as taken.
        /// </summary>
        string GetFreePath(RecycleBin recycleBin, string ownerFolder, string relativePath, IEnumerable<string> takenPaths);
    }

    public class RecycleBin
    {
        public string Path { get; set; }
        public string Id { get; set; }
    }

    public class RecycleBinPaths : IRecycleBinPaths
    {
        public const string IdFileName = ".multifile-bin";

        private readonly IConfigService _configService;
        private readonly IMultifileStateRepository _stateRepository;
        private readonly IVersionFiles _files;
        private readonly Logger _logger;
        private readonly object _lock = new object();

        public RecycleBinPaths(IConfigService configService, IMultifileStateRepository stateRepository, IVersionFiles files, Logger logger)
        {
            _configService = configService;
            _stateRepository = stateRepository;
            _files = files;
            _logger = logger;
        }

        public RecycleBin Find()
        {
            var path = _configService.RecycleBin;

            if (path.IsNullOrWhiteSpace() || !_files.FolderExists(path))
            {
                return null;
            }

            lock (_lock)
            {
                var known = GetKnown();

                if (known == null || known.Path != path)
                {
                    return Store(path);
                }

                return ReadId(path) == known.Id ? known : null;
            }
        }

        public bool IsUnavailable => _configService.RecycleBin.IsNotNullOrWhiteSpace() && Find() == null;

        public void Confirm(string path)
        {
            if (path.IsNullOrWhiteSpace() || !_files.FolderExists(path))
            {
                return;
            }

            lock (_lock)
            {
                if (Store(path) == null)
                {
                    throw new MultifileConflictException($"An unfinished import has files in the recycle bin '{path}', and this folder is not that recycle bin. Check that its disk is mounted, then scan the movie or series");
                }
            }
        }

        public bool IsInUse(string path)
        {
            return _stateRepository.GetOpenImports().SelectMany(i => i.Files).Any(file => file.PathEquals(path) || path.IsParentPath(file));
        }

        public bool IsPresent(RecycleBin recycleBin)
        {
            // After a person accepted an emptied folder, it has a new id.
            return ReadId(recycleBin.Path) == recycleBin.Id || Find()?.Path == recycleBin.Path;
        }

        public string GetFreePath(RecycleBin recycleBin, string ownerFolder, string relativePath, IEnumerable<string> takenPaths)
        {
            var ownerName = Path.GetFileName(ownerFolder.TrimEnd(Path.DirectorySeparatorChar));
            var path = Path.Combine(recycleBin.Path, ownerName, relativePath);

            return FreeName.ForPath(path, p => !_files.EntryExists(p) && !takenPaths.Contains(p));
        }

        private RecycleBin GetKnown()
        {
            var value = _stateRepository.GetValue(MultifileStateKind.RecycleBin);

            return value.IsNullOrWhiteSpace() ? null : Json.Deserialize<RecycleBin>(value);
        }

        /// <summary>
        /// Use the id in the folder when there is one, because two apps can share a recycle
        /// bin. Return null when the folder has no id and an open import has files there.
        /// </summary>
        private RecycleBin Store(string path)
        {
            var recycleBin = new RecycleBin { Path = path, Id = ReadId(path) };

            if (recycleBin.Id == null)
            {
                if (_stateRepository.GetOpenImports().Any(i => i.RecycleBin.PathEquals(path)))
                {
                    return null;
                }

                recycleBin.Id = Guid.NewGuid().ToString("N");
                _files.WriteText(Path.Combine(path, IdFileName), recycleBin.Id);
            }

            _stateRepository.SetValue(MultifileStateKind.RecycleBin, recycleBin.ToJson());
            _logger.Info("Using the recycle bin '{0}'", path);

            return recycleBin;
        }

        private string ReadId(string path)
        {
            var idPath = Path.Combine(path, IdFileName);

            if (!_files.EntryExists(idPath))
            {
                return null;
            }

            var id = _files.ReadText(idPath).Trim();

            return id.Length == 0 ? null : id;
        }
    }
}
