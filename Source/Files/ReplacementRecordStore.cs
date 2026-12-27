using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using NzbDrone.Common.Serializer;

namespace NzbDrone.Core.Multifile.Files
{
    /// <summary>
    /// Reads and writes operation records in the .multifile folder of an owner.
    /// Folders that start with a dot are ignored in library scans.
    /// </summary>
    public class ReplacementRecordStore
    {
        public const string FolderName = ".multifile";
        private const string RecordExtension = ".json";
        private const string ClosedExtension = ".closed";

        private readonly IVersionFiles _files;

        public ReplacementRecordStore(IVersionFiles files)
        {
            _files = files;
        }

        /// <summary>Return the ids of the records in the folder, also of the ones that we cannot read.</summary>
        public List<string> GetIds(string ownerFolder)
        {
            var folder = Path.Combine(ownerFolder, FolderName);

            if (!_files.FolderExists(folder))
            {
                return new List<string>();
            }

            return Directory.GetFiles(folder)
                .Where(path => Path.GetExtension(path) == RecordExtension)
                .Select(Path.GetFileNameWithoutExtension)
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>
        /// Return the record, or null when its content is damaged. A read error of the
        /// disk throws, because the record can be complete.
        /// </summary>
        public ReplacementRecord Find(string ownerFolder, string id)
        {
            try
            {
                var record = Json.Deserialize<ReplacementRecord>(_files.ReadText(GetPath(ownerFolder, id)));
                var isComplete = record?.Id == id && record.NewFile?.RelativePath != null && record.TemporaryPath != null && record.SourcePath != null &&
                                 record.OldFiles != null && (record.OldFiles.Count == 0 || record.RecycleBin != null);

                return isComplete ? record : null;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        public bool Exists(string ownerFolder, ReplacementRecord record)
        {
            return _files.EntryExists(GetPath(ownerFolder, record.Id));
        }

        public void Save(string ownerFolder, ReplacementRecord record)
        {
            _files.WriteText(GetPath(ownerFolder, record.Id), record.ToJson());
        }

        public void Delete(string ownerFolder, ReplacementRecord record)
        {
            _files.Delete(GetPath(ownerFolder, record.Id));

            var folder = Path.Combine(ownerFolder, FolderName);

            if (!Directory.EnumerateFileSystemEntries(folder).Any())
            {
                Directory.Delete(folder);
            }
        }

        /// <summary>Close a record that we cannot finish or undo. It stays in the folder under another name for a person to read.</summary>
        public void PutAside(string ownerFolder, string id)
        {
            var path = GetPath(ownerFolder, id);

            _files.Move(path, FreePath(path + ClosedExtension));
        }

        private string FreePath(string path)
        {
            return _files.EntryExists(path) ? $"{path}-{Guid.NewGuid():N}" : path;
        }

        private static string GetPath(string ownerFolder, string id)
        {
            return Path.Combine(ownerFolder, FolderName, id + RecordExtension);
        }
    }
}
