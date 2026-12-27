using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Multifile;
using NzbDrone.Core.Multifile.Storage;

namespace NzbDrone.Core.Multifile.Files
{
    public interface IFolderMoves
    {
        /// <summary>
        /// Prepare a move of the folder of an owner. We save its path at the source until
        /// every file is at the destination. Throw when an earlier move is still open.
        /// </summary>
        IDisposable Start(int ownerId, string source, string destination, Action<string> savePath);

        List<int> GetOpenOwnerIds();

        /// <summary>
        /// Correct the path of an owner whose folder was moving when the app ended. The
        /// path of a removed owner is null. Return false when we cannot find the files,
        /// for example because a disk is not mounted. The move stays open then.
        /// </summary>
        bool Recover(int ownerId, string path, Action<string> savePath);
    }

    /// <summary>
    /// Moves a folder. On another disk, we copy everything to a temporary folder
    /// beside the destination, give the copies their names and only then delete the
    /// source files that did not change. A link is one entry, and we never go into it.
    /// </summary>
    public class FolderMoves : IFolderMoves, IFolderMover
    {
        private const string TemporaryPrefix = ".multifile-move-";

        private readonly IVersionFiles _files;
        private readonly IDiskProvider _diskProvider;
        private readonly IFileIdentityReader _identityReader;
        private readonly IFileIdentities _identities;
        private readonly IMultifileStateRepository _stateRepository;
        private readonly Logger _logger;
        private readonly ConcurrentDictionary<string, ActiveMove> _active = new ConcurrentDictionary<string, ActiveMove>();

        public FolderMoves(IVersionFiles files,
                           IDiskProvider diskProvider,
                           IFileIdentityReader identityReader,
                           IFileIdentities identities,
                           IMultifileStateRepository stateRepository,
                           Logger logger)
        {
            _files = files;
            _diskProvider = diskProvider;
            _identityReader = identityReader;
            _identities = identities;
            _stateRepository = stateRepository;
            _logger = logger;
        }

        public IDisposable Start(int ownerId, string source, string destination, Action<string> savePath)
        {
            // The path of the source must be stored first, because after a crash we use the stored path to find the files.
            savePath(source);

            if (FindOpenMove(ownerId) != null)
            {
                throw new IOException($"An earlier move of '{source}' is not finished. Check that its disks are mounted, then scan the folder");
            }

            var active = new ActiveMove(CreateMove(source, destination),
                move => _stateRepository.SaveFolderMove(ownerId, move),
                () => savePath(destination));

            active.SaveStep(FolderMoveStep.Preparing);
            _active[source] = active;

            return new DisposableAction(() =>
            {
                _active.TryRemove(source, out _);

                if (active.IsPlaced && !IsSameFolder(source, destination))
                {
                    WarnAboutSource(ownerId, active.Move);
                }

                // When we could not undo a step, the files are not at the stored path. We need
                // the record to find them later.
                var isUndone = active.Move.Step == FolderMoveStep.Preparing || _files.EntryExists(source);

                if ((active.IsPlaced || isUndone) && !_files.EntryExists(active.Move.TemporaryPath))
                {
                    _stateRepository.DeleteFolderMove(ownerId);
                }
            });
        }

        public List<int> GetOpenOwnerIds()
        {
            return _stateRepository.GetFolderMoves().Select(m => m.OwnerId).ToList();
        }

        public bool Recover(int ownerId, string path, Action<string> savePath)
        {
            var move = FindOpenMove(ownerId);

            if (move == null || _active.ContainsKey(move.Source))
            {
                return true;
            }

            if (move.Step == FolderMoveStep.Renaming && _files.EntryExists(move.TemporaryPath) && !_files.EntryExists(move.Destination))
            {
                _files.Rename(move.TemporaryPath, move.Destination);
            }

            // Another request can save the path of the destination before the files are there.
            if (path == move.Source || (path == move.Destination && move.Step != FolderMoveStep.InPlace))
            {
                if (!CanDecide(move))
                {
                    _logger.Warn("The move of '{0}' to '{1}' was interrupted, and we cannot find its files. Check that both disks are mounted", move.Source, move.Destination);
                    return false;
                }

                var foundPath = IsAtDestination(move, path) ? move.Destination : move.Source;

                if (foundPath != path)
                {
                    savePath(foundPath);
                    path = foundPath;
                }

                if (path == move.Source && move.Step == FolderMoveStep.Copying && _files.EntryExists(move.Destination))
                {
                    _stateRepository.AddWarning(ownerId, $"The app ended while it moved '{move.Source}' to '{move.Destination}'. We use the files in the first folder. The second one can contain copies of them");
                }
            }

            if (path == move.Destination && !IsSameFolder(move.Source, move.Destination))
            {
                WarnAboutSource(ownerId, move);
            }

            if (move.Step is FolderMoveStep.Copying or FolderMoveStep.InPlace)
            {
                DeleteFolder(move.TemporaryPath);
            }

            _stateRepository.DeleteFolderMove(ownerId);

            return true;
        }

        public bool TryMove(string source, string destination)
        {
            var active = _active.GetValueOrDefault(source) ?? new ActiveMove(CreateMove(source, destination));

            if (IsSameFolder(source, destination))
            {
                ChangeName(active);
                return true;
            }

            if (_identities.IsInside(source, Path.GetDirectoryName(destination)) == true)
            {
                throw new IOException($"'{destination}' is inside '{source}'");
            }

            if (!_files.EntryExists(destination))
            {
                active.SaveStep(FolderMoveStep.Renaming);

                if (_files.TryRename(source, destination))
                {
                    PlaceOrUndo(active);
                    CorrectLinks(active.Move);
                    return true;
                }
            }

            _logger.Debug("Copying '{0}' to '{1}'", source, destination);
            active.SaveStep(FolderMoveStep.Copying);

            var entries = Copy(active.Move);

            active.SaveStep(FolderMoveStep.InPlace);
            active.Place();
            entries.Reverse();
            entries.ForEach(entry => DeleteSource(active.Move, entry));

            if (_files.EntryExists(source))
            {
                _logger.Warn("Some files are still in '{0}', because they changed or were added while we moved the folder to '{1}'", source, destination);
            }

            return true;
        }

        private static FolderMove CreateMove(string source, string destination)
        {
            return new FolderMove
            {
                Source = source,
                Destination = destination,
                TemporaryPath = Path.Combine(Path.GetDirectoryName(destination.TrimEnd(Path.DirectorySeparatorChar)), TemporaryPrefix + Guid.NewGuid().ToString("N"))
            };
        }

        private FolderMove FindOpenMove(int ownerId)
        {
            return _stateRepository.GetFolderMoves().Where(m => m.OwnerId == ownerId).Select(m => m.Move).FirstOrDefault();
        }

        /// <summary>Return whether we can see the folder that has every file. An unmounted disk looks like a missing folder.</summary>
        private bool CanDecide(FolderMove move)
        {
            return move.Step switch
            {
                FolderMoveStep.Preparing => _files.EntryExists(move.Source),
                FolderMoveStep.Renaming => _files.EntryExists(move.Source) || _files.EntryExists(move.Destination),
                FolderMoveStep.Copying => _files.EntryExists(move.Source) && _files.FolderExists(Path.GetDirectoryName(move.TemporaryPath)),
                FolderMoveStep.InPlace => _files.EntryExists(move.Destination),
                _ => throw new InvalidOperationException($"Unknown step {move.Step}")
            };
        }

        /// <summary>Return whether the destination has every file. Call this only when we can decide.</summary>
        private bool IsAtDestination(FolderMove move, string savedPath)
        {
            return move.Step switch
            {
                FolderMoveStep.InPlace => true,
                FolderMoveStep.Renaming => !_files.EntryExists(move.Source) || (savedPath == move.Destination && _files.EntryExists(move.Destination)) || IsRecreated(move),
                _ => false
            };
        }

        /// <summary>Return whether somebody made an empty folder at the source after we renamed it.</summary>
        private bool IsRecreated(FolderMove move)
        {
            return move.Step == FolderMoveStep.Renaming &&
                   _files.EntryExists(move.Destination) &&
                   !_files.IsLink(move.Source) &&
                   !IsSameFolder(move.Source, move.Destination) &&
                   !Directory.EnumerateFiles(move.Source, "*", SearchOption.AllDirectories).Any();
        }

        private void WarnAboutSource(int ownerId, FolderMove move)
        {
            if (_files.EntryExists(move.Source))
            {
                _stateRepository.AddWarning(ownerId, $"Some files are still in '{move.Source}', because they changed or were added while we moved the folder to '{move.Destination}'");
            }
        }

        /// <summary>
        /// Rename a folder when both paths lead to it and differ only in upper and lower
        /// case. For two other paths to one folder, only the saved path changes.
        /// </summary>
        private void ChangeName(ActiveMove active)
        {
            var move = active.Move;

            if (move.Source != move.Destination && move.Source.Equals(move.Destination, StringComparison.OrdinalIgnoreCase))
            {
                active.SaveStep(FolderMoveStep.Renaming);
                _files.Rename(move.Source, move.TemporaryPath);

                if (!_files.EntryExists(move.Destination))
                {
                    RenameOrUndo(move);
                    PlaceOrUndo(active);
                    return;
                }

                _files.Rename(move.TemporaryPath, move.Source);
            }

            if (!active.HasOwner)
            {
                throw new IOException($"'{move.Source}' and '{move.Destination}' lead to the same folder");
            }

            active.Place();
        }

        private void RenameOrUndo(FolderMove move)
        {
            try
            {
                _files.Rename(move.TemporaryPath, move.Destination);
            }
            catch
            {
                _files.Rename(move.TemporaryPath, move.Source);
                throw;
            }
        }

        private void PlaceOrUndo(ActiveMove active)
        {
            try
            {
                active.Place();
            }
            catch
            {
                _files.Rename(active.Move.Destination, active.Move.Source);
                throw;
            }
        }

        /// <summary>
        /// Copy the folder and give the copies their names at the destination. When
        /// something fails, remove the copies. Return the copied entries. A folder
        /// comes before its content.
        /// </summary>
        private List<Entry> Copy(FolderMove move)
        {
            var entries = new List<Entry>();

            if (!_files.FolderExists(Path.GetDirectoryName(move.TemporaryPath)))
            {
                throw new DirectoryNotFoundException($"The folder above '{move.Destination}' does not exist. Check that its disk is mounted");
            }

            try
            {
                CopyEntry(move, string.Empty, entries);

                if (!_files.EntryExists(move.Destination))
                {
                    _files.Rename(move.TemporaryPath, move.Destination);
                }
                else
                {
                    Merge(move.TemporaryPath, move.Destination, entries);
                }

                return entries;
            }
            catch
            {
                TryDeleteFolder(move.TemporaryPath);
                throw;
            }
        }

        private void CopyEntry(FolderMove move, string relativePath, List<Entry> entries)
        {
            var path = Path.Combine(move.Source, relativePath);
            var copy = Path.Combine(move.TemporaryPath, relativePath);

            if (_files.IsLink(path))
            {
                _files.CreateLink(copy, GetLinkTarget(path, relativePath, move), _files.FolderExists(path));
                entries.Add(new Entry(relativePath, EntryKind.Link, null));
                return;
            }

            if (!_files.FolderExists(path))
            {
                var identity = _identityReader.Read(path) ?? throw new IOException($"Unable to read the details of '{path}'");

                _files.LinkOrCopy(path, copy, true);
                entries.Add(new Entry(relativePath, EntryKind.File, identity));
                return;
            }

            Directory.CreateDirectory(copy);
            _diskProvider.CopyPermissions(path, copy);
            entries.Add(new Entry(relativePath, EntryKind.Folder, null));

            foreach (var child in Directory.GetFileSystemEntries(path))
            {
                CopyEntry(move, Path.Combine(relativePath, Path.GetFileName(child)), entries);
            }
        }

        /// <summary>Move the copies into a folder that exists. When one name is taken, move them all back.</summary>
        private void Merge(string temporaryFolder, string destination, List<Entry> entries)
        {
            var moved = new Stack<Entry>();

            try
            {
                foreach (var entry in entries)
                {
                    var copy = Path.Combine(temporaryFolder, entry.RelativePath);
                    var path = Path.Combine(destination, entry.RelativePath);

                    if (entry.Kind != EntryKind.Folder)
                    {
                        MoveEntry(entry, copy, path);
                        moved.Push(entry);
                    }
                    else if (!_files.FolderExists(path))
                    {
                        Directory.CreateDirectory(path);
                        _diskProvider.CopyPermissions(copy, path);
                    }
                }
            }
            catch
            {
                while (moved.TryPop(out var entry))
                {
                    MoveEntry(entry, Path.Combine(destination, entry.RelativePath), Path.Combine(temporaryFolder, entry.RelativePath));
                }

                throw;
            }

            DeleteFolder(temporaryFolder);
        }

        private void MoveEntry(Entry entry, string source, string destination)
        {
            if (entry.Kind == EntryKind.Link)
            {
                _files.Rename(source, destination);
                return;
            }

            // For a file, this cannot overwrite one that appears at the last moment.
            _files.Move(source, destination);
        }

        /// <summary>
        /// After a rename, a relative link can lead to another place, and a link to a
        /// path inside the folder leads to its old name. Give each link its former target.
        /// </summary>
        private void CorrectLinks(FolderMove move)
        {
            try
            {
                foreach (var path in FindLinks(move.Destination).ToList())
                {
                    var target = GetLinkTarget(path, Path.GetRelativePath(move.Destination, path), move);

                    if (target != new FileInfo(path).LinkTarget)
                    {
                        _files.Delete(path);
                        _files.CreateLink(path, target, _files.FolderExists(target));
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _logger.Warn(e, "Unable to correct the links in '{0}' after the move", move.Destination);
            }
        }

        private IEnumerable<string> FindLinks(string path)
        {
            if (_files.IsLink(path))
            {
                return new[] { path };
            }

            return _files.FolderExists(path) ? Directory.GetFileSystemEntries(path).SelectMany(FindLinks) : Array.Empty<string>();
        }

        /// <summary>Return the target with which a link at the destination leads to the same file as at the source.</summary>
        private static string GetLinkTarget(string link, string relativePath, FolderMove move)
        {
            var target = new FileInfo(link).LinkTarget;
            var formerTarget = Path.GetFullPath(target, Path.GetDirectoryName(Path.Combine(move.Source, relativePath)));
            var isInside = move.Source.PathEquals(formerTarget) || move.Source.IsParentPath(formerTarget);
            var newTarget = isInside ? Path.GetFullPath(Path.GetRelativePath(move.Source, formerTarget), move.Destination) : formerTarget;
            var currentTarget = Path.GetFullPath(target, Path.GetDirectoryName(Path.Combine(move.Destination, relativePath)));

            return currentTarget == newTarget ? target : newTarget;
        }

        /// <summary>
        /// Delete an entry that we copied, unless it changed since then or its copy is
        /// not complete. An error does not stop the move, because every file is already
        /// at the destination.
        /// </summary>
        private void DeleteSource(FolderMove move, Entry entry)
        {
            var path = Path.Combine(move.Source, entry.RelativePath);
            var copy = Path.Combine(move.Destination, entry.RelativePath);

            try
            {
                switch (entry.Kind)
                {
                    case EntryKind.Link when _files.IsLink(path) && _files.IsLink(copy):
                        _files.Delete(path);
                        break;
                    case EntryKind.File when !_files.IsLink(path) && _identityReader.Read(path) == entry.Identity && _files.HasSize(copy, entry.Identity.Size):
                        DeleteUnchanged(path, entry.Identity);
                        break;
                    case EntryKind.Folder when _files.FolderExists(path) && !Directory.EnumerateFileSystemEntries(path).Any():
                        Directory.Delete(path);
                        break;
                    default:
                        _logger.Warn("'{0}' stays, because it or its copy changed during the move", path);
                        break;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _logger.Warn(e, "Unable to delete '{0}' after the move", path);
            }
        }

        /// <summary>
        /// Give the file the name of a backup, check it again and delete it. Another
        /// program can put a file at the path at any moment, and we never delete that one.
        /// </summary>
        private void DeleteUnchanged(string path, FileIdentity identity)
        {
            var asidePath = path + BackupFiles.Suffix;

            _files.Rename(path, asidePath);

            try
            {
                if (_identityReader.Read(asidePath) == identity)
                {
                    _files.Delete(asidePath);
                }
                else
                {
                    _logger.Warn("'{0}' stays, because it changed during the move", path);
                }
            }
            finally
            {
                if (_files.EntryExists(asidePath))
                {
                    _files.Rename(asidePath, path);
                }
            }
        }

        private void TryDeleteFolder(string path)
        {
            try
            {
                DeleteFolder(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _logger.Warn(e, "Unable to delete the temporary folder '{0}'", path);
            }
        }

        private void DeleteFolder(string path)
        {
            if (!_files.FolderExists(path))
            {
                return;
            }

            foreach (var entry in Directory.GetFileSystemEntries(path))
            {
                if (_files.IsLink(entry) || !_files.FolderExists(entry))
                {
                    _files.Delete(entry);
                }
                else
                {
                    DeleteFolder(entry);
                }
            }

            Directory.Delete(path);
        }

        /// <summary>Return whether both paths lead to one folder, for example when they differ only in upper and lower case.</summary>
        private bool IsSameFolder(string source, string destination)
        {
            return _identityReader.Read(source)?.IsSameFile(_identityReader.Read(destination)) == true;
        }

        private enum EntryKind
        {
            File,
            Folder,
            Link
        }

        /// <summary>A move that is running. Without an owner, no step or path is saved.</summary>
        private class ActiveMove
        {
            private readonly Action<FolderMove> _save;
            private readonly Action _savePath;

            public ActiveMove(FolderMove move, Action<FolderMove> save = null, Action savePath = null)
            {
                Move = move;
                _save = save;
                _savePath = savePath;
            }

            public FolderMove Move { get; }
            public bool HasOwner => _savePath != null;
            public bool IsPlaced { get; private set; }

            public void SaveStep(FolderMoveStep step)
            {
                Move.Step = step;
                _save?.Invoke(Move);
            }

            /// <summary>Save the path of the destination.</summary>
            public void Place()
            {
                _savePath?.Invoke();
                IsPlaced = true;
            }
        }

        private class Entry
        {
            public Entry(string relativePath, EntryKind kind, FileIdentity identity)
            {
                RelativePath = relativePath;
                Kind = kind;
                Identity = identity;
            }

            public string RelativePath { get; }
            public EntryKind Kind { get; }
            public FileIdentity Identity { get; }
        }
    }
}
