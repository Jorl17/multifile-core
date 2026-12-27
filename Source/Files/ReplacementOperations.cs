using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Multifile.Decisions;
using NzbDrone.Core.Multifile.Storage;

namespace NzbDrone.Core.Multifile.Files
{
    public interface IReplacementOperations
    {
        /// <summary>
        /// Link or copy the source into the folder of the owner under a temporary
        /// name. When this fails, we undo the operation before the exception leaves.
        /// </summary>
        void Prepare(string ownerFolder, ReplacementRecord record, bool allowLink);

        /// <summary>
        /// Move the old files to the recycle bin and give the new file its final
        /// name. When this fails, we undo the operation before the exception leaves.
        /// </summary>
        void Replace(string ownerFolder, ReplacementRecord record);

        /// <summary>Delete the import source when the import is a move, and remove the record.</summary>
        void Close(string ownerFolder, ReplacementRecord record);

        /// <summary>
        /// Put the old files back and remove the temporary file. When that is not
        /// possible, or when the new file already has its final name, change nothing,
        /// leave the record for the next recovery and return false.
        /// </summary>
        bool Undo(string ownerFolder, ReplacementRecord record);

        /// <summary>
        /// Stop working on an operation that is not closed, so the next recovery can
        /// finish or undo it.
        /// </summary>
        void Release(ReplacementRecord record);

        bool HasUnfinished(string ownerFolder);

        /// <summary>
        /// Finish or undo every operation that was interrupted. Call store for each new
        /// file that has its final name but may be missing in the database. When files
        /// were changed in the meantime and we can do neither, keep every file, close
        /// the operation and call warn with a text for a person. Return false when an
        /// operation is still open, because a disk is not available.
        /// </summary>
        bool Recover(string ownerFolder, int ownerId, Action<ReplacementRecord> store, Action<string> warn);
    }

    public class ReplacementOperations : IReplacementOperations
    {
        private enum OldFileState
        {
            InLibrary,
            InRecycleBin,

            /// <summary>In our folder, on its way to the recycle bin.</summary>
            Aside,

            /// <summary>In our folder or in the recycle bin, and another file has its name in the library.</summary>
            NameTaken,
            RecycleBinMissing,

            /// <summary>Not in the recycle bin, and a file of another size has its name in the library.</summary>
            Changed,

            /// <summary>Neither in the library nor in the recycle bin. Somebody moved or deleted it.</summary>
            Gone
        }

        private readonly IVersionFiles _files;
        private readonly ReplacementRecordStore _records;
        private readonly IRecycleBinPaths _recycleBinPaths;
        private readonly IDatabaseIdentity _databaseIdentity;
        private readonly IMultifileStateRepository _stateRepository;
        private readonly IFileIdentities _identities;
        private readonly Logger _logger;

        // The operations that a thread of this process is working on. A recovery
        // that starts in the meantime must not touch their files.
        private readonly ConcurrentDictionary<string, bool> _active = new ConcurrentDictionary<string, bool>();

        public ReplacementOperations(IVersionFiles files,
                                     ReplacementRecordStore records,
                                     IRecycleBinPaths recycleBinPaths,
                                     IDatabaseIdentity databaseIdentity,
                                     IMultifileStateRepository stateRepository,
                                     IFileIdentities identities,
                                     Logger logger)
        {
            _files = files;
            _records = records;
            _recycleBinPaths = recycleBinPaths;
            _databaseIdentity = databaseIdentity;
            _stateRepository = stateRepository;
            _identities = identities;
            _logger = logger;
        }

        public void Prepare(string ownerFolder, ReplacementRecord record, bool allowLink)
        {
            record.Step = ReplacementStep.Preparing;
            record.TemporaryPath = Path.Combine(ReplacementRecordStore.FolderName, record.Id + Path.GetExtension(record.SourcePath));
            _active[record.Id] = true;

            RunOrUndo(ownerFolder, record, () =>
            {
                record.OldFiles.ForEach(f => RefuseLink(Path.Combine(ownerFolder, f.RelativePath)));
                _records.Save(ownerFolder, record);

                var temporaryPath = Path.Combine(ownerFolder, record.TemporaryPath);

                _files.LinkOrCopy(record.SourcePath, temporaryPath, allowLink);
                EnsureSize(temporaryPath, record.NewFile.Size);
            });
        }

        public void Replace(string ownerFolder, ReplacementRecord record)
        {
            RunOrUndo(ownerFolder, record, () => MoveFiles(ownerFolder, record));
        }

        public void Release(ReplacementRecord record)
        {
            _active.TryRemove(record.Id, out _);
        }

        private void RunOrUndo(string ownerFolder, ReplacementRecord record, Action action)
        {
            try
            {
                action();
            }
            catch
            {
                try
                {
                    Undo(ownerFolder, record);
                }
                catch (Exception e)
                {
                    _logger.Error(e, "Unable to undo the import of '{0}'. We try again before the next import", record.NewFile.RelativePath);
                }

                throw;
            }
        }

        private void MoveFiles(string ownerFolder, ReplacementRecord record)
        {
            if (record.OldFiles.Any())
            {
                for (var i = 0; i < record.OldFiles.Count; i++)
                {
                    var relativePath = record.OldFiles[i].RelativePath;

                    RefuseLink(Path.Combine(ownerFolder, relativePath));
                    record.OldFiles[i].AsidePath = Path.Combine(ReplacementRecordStore.FolderName, $"{record.Id}-old-{i}{Path.GetExtension(relativePath)}");
                }

                _stateRepository.SaveOpenImport(record.OwnerId, new OpenImport
                {
                    RecordId = record.Id,
                    RecycleBin = record.RecycleBin.Path,
                    Files = record.OldFiles.Select(f => f.RecycleBinPath).ToList()
                });

                SaveStep(ownerFolder, record, ReplacementStep.Recycling);

                foreach (var oldFile in record.OldFiles)
                {
                    var libraryPath = Path.Combine(ownerFolder, oldFile.RelativePath);
                    var asidePath = Path.Combine(ownerFolder, oldFile.AsidePath);

                    _logger.Debug("Moving '{0}' to the recycle bin: '{1}'", libraryPath, oldFile.RecycleBinPath);
                    EnsureSize(libraryPath, oldFile.Size);

                    EnsureAvailable(ownerFolder, record);

                    // The copy to a recycle bin on another disk can take minutes. In our
                    // folder, no other program replaces the file in the meantime.
                    _files.Rename(libraryPath, asidePath);
                    EnsureSize(asidePath, oldFile.Size);

                    // A cleanup of the recycle bin deletes files with an old date, so
                    // the date must be new before the file gets there.
                    _files.RefreshDate(asidePath);
                    _files.Move(asidePath, oldFile.RecycleBinPath);
                    EnsureSize(oldFile.RecycleBinPath, oldFile.Size);
                    _files.RefreshDate(oldFile.RecycleBinPath);
                }
            }

            SaveStep(ownerFolder, record, ReplacementStep.Placing);

            var finalPath = Path.Combine(ownerFolder, record.NewFile.RelativePath);

            EnsureAvailable(ownerFolder, record);
            _files.Move(Path.Combine(ownerFolder, record.TemporaryPath), finalPath);
            EnsureSize(finalPath, record.NewFile.Size);
        }

        public void Close(string ownerFolder, ReplacementRecord record)
        {
            try
            {
                if (record.DeleteSource)
                {
                    SaveStep(ownerFolder, record, ReplacementStep.Stored);

                    if (CanDeleteSource(ownerFolder, record))
                    {
                        DeleteSource(record);
                    }
                }

                DeleteRecord(ownerFolder, record);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The new file and its row are complete. The next recovery closes the record.
                _logger.Warn(e, "Unable to close the import of '{0}'. We try again later", record.NewFile.RelativePath);
            }
            finally
            {
                Release(record);
            }
        }

        public bool Undo(string ownerFolder, ReplacementRecord record)
        {
            Release(record);

            if (!_records.Exists(ownerFolder, record))
            {
                // Without a record in the first step, nothing was made. In a later step,
                // the disk went away, and the record is on that disk.
                return record.Step == ReplacementStep.Preparing;
            }

            if (IsPlaced(ownerFolder, record))
            {
                return false;
            }

            var states = GetOldFileStates(ownerFolder, record);

            if (states.Values.Any(state => state is not OldFileState.InLibrary and not OldFileState.InRecycleBin and not OldFileState.Aside))
            {
                _logger.Error("Unable to undo the import of '{0}': {1}", record.NewFile.RelativePath, states.Select(s => $"{s.Key.RelativePath} {s.Value}").ConcatToString());
                return false;
            }

            foreach (var oldFile in states.Where(s => s.Value != OldFileState.InLibrary).Select(s => s.Key))
            {
                PutBack(ownerFolder, record, oldFile);
            }

            if (record.Step != ReplacementStep.Preparing)
            {
                // Without this step, an old file with the same name and size as the new one
                // would look like the new one after a crash.
                SaveStep(ownerFolder, record, ReplacementStep.Undoing);
            }

            RemoveTemporaryFile(ownerFolder, record);
            DeleteRecord(ownerFolder, record);

            return true;
        }

        public bool HasUnfinished(string ownerFolder)
        {
            return _records.GetIds(ownerFolder).Any(id => !_active.ContainsKey(id));
        }

        public bool Recover(string ownerFolder, int ownerId, Action<ReplacementRecord> store, Action<string> warn)
        {
            var allClosed = true;

            foreach (var id in _records.GetIds(ownerFolder).Where(id => !_active.ContainsKey(id)))
            {
                var record = _records.Find(ownerFolder, id);

                if (record == null)
                {
                    _records.PutAside(ownerFolder, id);
                    _stateRepository.DeleteOpenImport(id);
                    warn($"The record of an interrupted import is damaged. We kept every file. An old file can be in the recycle bin, and a new file can be in the folder {ReplacementRecordStore.FolderName}");
                    continue;
                }

                _logger.Info("Found an unfinished import of '{0}' at step {1}", record.NewFile.RelativePath, record.Step);

                var isSameDatabase = _databaseIdentity.IsKnown(record.DatabaseId) && record.OwnerId == ownerId;

                allClosed &= Recover(ownerFolder, record, isSameDatabase, store, warn);
            }

            return allClosed;
        }

        private bool Recover(string ownerFolder, ReplacementRecord record, bool isSameDatabase, Action<ReplacementRecord> store, Action<string> warn)
        {
            if (record.Step == ReplacementStep.Stored)
            {
                Close(ownerFolder, record);
                return true;
            }

            var isPlaced = IsPlaced(ownerFolder, record);

            if (!isPlaced && isSameDatabase && CanPlace(ownerFolder, record))
            {
                SaveStep(ownerFolder, record, ReplacementStep.Placing);
                EnsureAvailable(ownerFolder, record);
                _files.Move(Path.Combine(ownerFolder, record.TemporaryPath), Path.Combine(ownerFolder, record.NewFile.RelativePath));
                isPlaced = true;
            }

            if (isPlaced)
            {
                // We never take a finished file out of the library. With another
                // database, the next scan adds it as a kept file.
                if (isSameDatabase)
                {
                    store(record);
                }

                Close(ownerFolder, record);
                return true;
            }

            if (Undo(ownerFolder, record))
            {
                return true;
            }

            if (GetOldFileStates(ownerFolder, record).ContainsValue(OldFileState.RecycleBinMissing))
            {
                return false;
            }

            CloseWithEveryFile(ownerFolder, record);
            warn($"An interrupted import of '{record.NewFile.RelativePath}' could not be finished or undone, because files were changed in the meantime. We kept every file. Check the folder and the recycle bin");

            return true;
        }

        /// <summary>
        /// Bring the old files that we find back to the library, under another name
        /// when theirs is taken, and put the record aside.
        /// </summary>
        private void CloseWithEveryFile(string ownerFolder, ReplacementRecord record)
        {
            foreach (var (oldFile, state) in GetOldFileStates(ownerFolder, record))
            {
                if (state is OldFileState.InRecycleBin or OldFileState.Aside or OldFileState.NameTaken)
                {
                    PutBack(ownerFolder, record, oldFile);
                }
            }

            RemoveTemporaryFile(ownerFolder, record);
            _records.PutAside(ownerFolder, record.Id);
            _stateRepository.DeleteOpenImport(record.Id);
        }

        private void DeleteRecord(string ownerFolder, ReplacementRecord record)
        {
            _records.Delete(ownerFolder, record);
            _stateRepository.DeleteOpenImport(record.Id);
        }

        /// <summary>
        /// Delete the source only when the final file is complete and the source is
        /// still the file that we imported. A recovery can run much later, when
        /// another file has the same path.
        /// </summary>
        private bool CanDeleteSource(string ownerFolder, ReplacementRecord record)
        {
            var finalPath = Path.Combine(ownerFolder, record.NewFile.RelativePath);

            if (!_files.HasSize(finalPath, record.NewFile.Size) || !_files.EntryExists(record.SourcePath))
            {
                return false;
            }

            if (_identities.IsSameEntry(record.SourcePath, finalPath) != false)
            {
                _logger.Warn("Leaving '{0}', because it can be the imported file under another path", record.SourcePath);
                return false;
            }

            // Setting the date of a hard link also changes the date of the source.
            var isUnchanged = _files.HasSize(record.SourcePath, record.NewFile.Size) &&
                              (_files.GetDate(record.SourcePath) == record.SourceModified.ToUniversalTime() || _files.GetDate(record.SourcePath) == _files.GetDate(finalPath));

            if (!isUnchanged)
            {
                _logger.Warn("Leaving '{0}', because it changed after the import", record.SourcePath);
            }

            return isUnchanged;
        }

        private void DeleteSource(ReplacementRecord record)
        {
            try
            {
                _files.Delete(record.SourcePath);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _logger.Warn(e, "Unable to delete '{0}' after the import", record.SourcePath);
            }
        }

        /// <summary>
        /// Return whether only the last move is missing. When somebody deleted an old file
        /// in the meantime, the owner would have no file without the new one.
        /// </summary>
        private bool CanPlace(string ownerFolder, ReplacementRecord record)
        {
            return record.Step is ReplacementStep.Recycling or ReplacementStep.Placing &&
                   GetOldFileStates(ownerFolder, record).Values.All(state => state is OldFileState.InRecycleBin or OldFileState.Gone) &&
                   _files.HasSize(Path.Combine(ownerFolder, record.TemporaryPath), record.NewFile.Size) &&
                   !_files.EntryExists(Path.Combine(ownerFolder, record.NewFile.RelativePath));
        }

        /// <summary>
        /// Return whether the new file has its final name. In every step except Placing,
        /// a file with that name is an old one.
        /// </summary>
        private bool IsPlaced(string ownerFolder, ReplacementRecord record)
        {
            var finalPath = Path.Combine(ownerFolder, record.NewFile.RelativePath);

            if (record.Step != ReplacementStep.Placing || !_files.HasSize(finalPath, record.NewFile.Size))
            {
                return false;
            }

            var temporaryPath = Path.Combine(ownerFolder, record.TemporaryPath);

            if (_files.EntryExists(temporaryPath))
            {
                // A move is a hard link followed by a delete, so after a crash between
                // the two, both names belong to the same file. With other content, the
                // final name belongs to a file that is not ours.
                if (!_files.HaveSameContent(temporaryPath, finalPath))
                {
                    return false;
                }

                _files.Delete(temporaryPath);
            }

            return true;
        }

        /// <summary>Return where the old files are. Call this only when the new file does not have its final name.</summary>
        private Dictionary<ReplacedFile, OldFileState> GetOldFileStates(string ownerFolder, ReplacementRecord record)
        {
            // In the first step we have not touched the old files.
            return record.OldFiles.ToDictionary(f => f, f => record.Step == ReplacementStep.Preparing ? OldFileState.InLibrary : GetState(ownerFolder, record, f));
        }

        private OldFileState GetState(string ownerFolder, ReplacementRecord record, ReplacedFile oldFile)
        {
            var libraryPath = Path.Combine(ownerFolder, oldFile.RelativePath);

            if (oldFile.AsidePath != null && _files.EntryExists(Path.Combine(ownerFolder, oldFile.AsidePath)))
            {
                return _files.EntryExists(libraryPath) && !IsBackInLibrary(ownerFolder, oldFile) ? OldFileState.NameTaken : OldFileState.Aside;
            }

            var isInRecycleBin = _files.HasSize(oldFile.RecycleBinPath, oldFile.Size);

            // When both files exist, the move was interrupted before the last step, or
            // another file got the old name.
            if (_files.HasSize(libraryPath, oldFile.Size) && (!isInRecycleBin || _files.HaveSameContent(libraryPath, oldFile.RecycleBinPath)))
            {
                return OldFileState.InLibrary;
            }

            if (isInRecycleBin)
            {
                return _files.EntryExists(libraryPath) ? OldFileState.NameTaken : OldFileState.InRecycleBin;
            }

            if (!_recycleBinPaths.IsPresent(record.RecycleBin))
            {
                return OldFileState.RecycleBinMissing;
            }

            return _files.EntryExists(libraryPath) ? OldFileState.Changed : OldFileState.Gone;
        }

        private void PutBack(string ownerFolder, ReplacementRecord record, ReplacedFile oldFile)
        {
            var asidePath = oldFile.AsidePath == null ? null : Path.Combine(ownerFolder, oldFile.AsidePath);
            var isAside = asidePath != null && _files.EntryExists(asidePath);

            _logger.Info("Putting '{0}' back", oldFile.RelativePath);
            EnsureAvailable(ownerFolder, record);

            if (isAside && IsBackInLibrary(ownerFolder, oldFile))
            {
                _files.Delete(asidePath);
                return;
            }

            _files.Move(isAside ? asidePath : oldFile.RecycleBinPath, GetFreePath(ownerFolder, oldFile.RelativePath));
        }

        /// <summary>
        /// Return whether an old file has both its name in the library and the one in our
        /// folder. This happens when the process ends in the middle of the move back.
        /// </summary>
        private bool IsBackInLibrary(string ownerFolder, ReplacedFile oldFile)
        {
            var libraryPath = Path.Combine(ownerFolder, oldFile.RelativePath);
            var asidePath = Path.Combine(ownerFolder, oldFile.AsidePath);

            return _files.HasSize(libraryPath, oldFile.Size) && _files.HasSize(asidePath, oldFile.Size) && _files.HaveSameContent(libraryPath, asidePath);
        }

        private string GetFreePath(string ownerFolder, string relativePath)
        {
            return FreeName.ForPath(Path.Combine(ownerFolder, relativePath), path => !_files.EntryExists(path));
        }

        private void RemoveTemporaryFile(string ownerFolder, ReplacementRecord record)
        {
            var temporaryPath = Path.Combine(ownerFolder, record.TemporaryPath);

            if (!_files.EntryExists(temporaryPath))
            {
                return;
            }

            if (_files.HasSize(record.SourcePath, record.NewFile.Size) || !_files.HasSize(temporaryPath, record.NewFile.Size))
            {
                _files.Delete(temporaryPath);
                return;
            }

            // The source is gone, so this is the only copy. We keep it in the folder as an unknown video.
            EnsureAvailable(ownerFolder, record);
            _files.Move(temporaryPath, GetFreePath(ownerFolder, record.NewFile.RelativePath));
        }

        /// <summary>
        /// Throw when the record is not in the folder of the owner. Then the disk is not
        /// mounted, and a move would create the folder on another disk.
        /// </summary>
        private void EnsureAvailable(string ownerFolder, ReplacementRecord record)
        {
            if (!_records.Exists(ownerFolder, record))
            {
                throw new DirectoryNotFoundException($"The record of the import into '{ownerFolder}' is missing. Check that the disk is mounted");
            }
        }

        private void SaveStep(string ownerFolder, ReplacementRecord record, ReplacementStep step)
        {
            EnsureAvailable(ownerFolder, record);
            record.Step = step;
            _records.Save(ownerFolder, record);
        }

        /// <summary>A link would lead nowhere in the recycle bin, and its video is not in the folder.</summary>
        private void RefuseLink(string path)
        {
            if (_files.IsLink(path))
            {
                throw new ImportRefusedException($"'{path}' is a link, so it cannot be replaced");
            }
        }

        private void EnsureSize(string path, long size)
        {
            if (!_files.HasSize(path, size))
            {
                throw new IOException($"'{path}' does not have the expected size of {size} bytes");
            }
        }
    }
}
