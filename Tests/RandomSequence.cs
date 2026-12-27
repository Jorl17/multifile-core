using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using FluentAssertions;
using NzbDrone.Common.Multifile;
using NzbDrone.Common.Serializer;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.Housekeeping;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Multifile;
using NzbDrone.Core.Multifile.Copies;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.RootFolders;

namespace NzbDrone.Core.Test.Multifile
{
    /// <summary>
    /// Random actions of a person and of the server, also with a crash, a full disk or
    /// a disk that is not mounted. After each step we compare the content of the files
    /// on the disk with what we remember. The same seed gives the same steps. Each app
    /// can add actions in another part of this class.
    ///
    /// The narrow sequence has one owner and one library folder. The wide sequence has
    /// two owners and a second library folder on another file system, and it adds
    /// folder moves, removed owners, links and another program.
    /// </summary>
    public sealed partial class RandomSequence
    {
        private const string DiskSuffix = "-disk";

        private static readonly string[] Qualities = { "720p.WEB-DL", "1080p.HDTV", "1080p.WEB-DL", "1080p.BluRay", "2160p.WEB-DL", "2160p.BluRay" };
        private static readonly string[] OwnerTitles = { "Quiet Harbour", "Second Lake" };
        private static readonly string[] DiskMethods = { nameof(IVersionFiles.LinkOrCopy), nameof(IVersionFiles.Move), nameof(IVersionFiles.WriteText) };

        private readonly string _folder;
        private readonly Random _random;
        private readonly HashSet<string> _kept = new HashSet<string>();
        private readonly HashSet<string> _seen = new HashSet<string>();
        private readonly HashSet<string> _removedByPerson = new HashSet<string>();
        private readonly List<string> _log = new List<string>();

        /// <summary>The old files below the mount of the library that is not mounted.</summary>
        private readonly List<string> _filesBelowMount = new List<string>();

        /// <summary>Contents that are only in the folder of a removed owner, or in a folder that an older database does not know.</summary>
        private readonly HashSet<string> _withoutOwner = new HashSet<string>();

        /// <summary>The owners before the actions that can remove some of them, until the next check.</summary>
        private readonly List<Owner> _possiblyRemovedOwners = new List<Owner>();
        private readonly List<(string Path, string Content)> _shownBeforeRemoval = new List<(string Path, string Content)>();

        /// <summary>Contents of the downloads. When one of these is in the library, the app put it there.</summary>
        private readonly HashSet<string> _downloads = new HashSet<string>();

        /// <summary>Contents of the files that the app has shown and must still know.</summary>
        private readonly HashSet<string> _shown = new HashSet<string>();
        private readonly HashSet<(string Name, string Content)> _shownWithName = new HashSet<(string Name, string Content)>();
        private readonly HashSet<string> _everShown = new HashSet<string>();

        /// <summary>Contents of downloads that we imported with a fault or without a disk, so the import can be open.</summary>
        private readonly HashSet<string> _interruptedImports = new HashSet<string>();

        /// <summary>The new files of open imports that the app shows with the entry of the old file, and whether the entry must get the mark at the end.</summary>
        private readonly Dictionary<string, bool> _openImports = new Dictionary<string, bool>();

        /// <summary>The owners with a completed scan or import since the last check. After that, no import of the owner is open.</summary>
        private readonly HashSet<int> _finishedOwnerIds = new HashSet<int>();
        private readonly HashSet<string> _writtenByOthers = new HashSet<string>();
        private readonly HashSet<long> _changedSizes = new HashSet<long>();
        private readonly Dictionary<KnownLimit, int> _limitCounts = new Dictionary<KnownLimit, int>();

        /// <summary>The folder moves that a person started in this step.</summary>
        private readonly List<(int OwnerId, string Source, string Destination)> _moves = new List<(int OwnerId, string Source, string Destination)>();

        /// <summary>Contents of files that the app never showed, in a folder that an owner left while its library was not mounted.</summary>
        private readonly HashSet<string> _leftWithoutDisk = new HashSet<string>();

        /// <summary>Contents of files that the app did not know, with the path and size of a replaceable file that we wrote below the mount.</summary>
        private readonly HashSet<string> _sameEntryAsBelowMount = new HashSet<string>();
        private readonly List<(int Weight, string Name, Action Act)> _changes;
        private readonly List<(int Weight, string Name, Action Act)> _actions;
        private readonly SecondDisk _secondDisk;
        private readonly string _recycleBin;

        private List<(string Path, string Content)> _shownAtLastCheck = new List<(string Path, string Content)>();
        private MultifileTestApp _app;
        private FaultInjector _faults;
        private Owner _owner;
        private string _savedDatabase;
        private bool _isFaulty;
        private bool _isDiskAway;

        /// <summary>The library that is not mounted at the moment, or null.</summary>
        private UnmountedLibrary _unmounted;

        /// <summary>Whether an earlier step can leave two files with the same content in the library.</summary>
        private bool _canHaveCopies;

        private QualityProfile _profile;

        public RandomSequence(string folder, int seed, SecondDisk secondDisk = null)
        {
            _folder = folder;
            _random = new Random(seed);
            _secondDisk = secondDisk;

            if (IsWide)
            {
                Directory.CreateDirectory(SecondLibrary);
                _recycleBin = _random.Next(2) == 0 ? Path.Combine(secondDisk.Folder, "bin") : null;
            }

            // The changes also run with a fault or without a disk.
            _changes = new List<(int Weight, string Name, Action Act)>
            {
                (5, "pick", () => Import(ReleaseSourceType.InteractiveSearch)),
                (5, "automatic", () => Import(ReleaseSourceType.Rss)),
                (2, "manual import", ManualImport),
                (3, "scan", Scan),
                (3, "keep", () => ChangeKeep(true)),
                (3, "keep off", () => ChangeKeep(false)),
                (2, "copy", ChangeCopy),
                (2, "list of copies", ChangeList),
                (2, "rename", Rename),
                (1, "delete", Delete),
                (2, "housekeeping", Housekeep)
            };

            _changes.AddRange(GetAppChanges());

            if (IsWide)
            {
                _changes.AddRange(new List<(int Weight, string Name, Action Act)>
                {
                    (3, "move folder", MoveFolder),
                    (1, "remove owner", RemoveOwner),
                    (1, "list sync", SyncLists),
                    (2, "import through another path", ImportThroughOtherPath)
                });
            }

            _actions = new List<(int Weight, string Name, Action Act)>(_changes)
            {
                (2, "own file", AddOwnFile),
                (1, "file removed on disk", RemoveOnDisk),
                (1, "file replaced on disk", ReplaceOnDisk),
                (2, "restart", RestartAndCheck),
                (1, "save database", SaveDatabase),
                (1, "restore database", RestoreDatabase),
                (3, "crash", ActWithCrash),
                (2, "full disk", ActWithFullDisk),
                (1, "library not mounted", () => ActWithoutDisk(Libraries[IsWide ? _random.Next(Libraries.Count) : 0])),
                (1, "bin not mounted", () => ActWithoutDisk(_app.RecycleBin)),
                (1, "library goes away", ActWhileLibraryGoesAway)
            };

            if (IsWide)
            {
                _actions.Add((3, "another program", ActWithOtherProgram));
                _actions.Add((1, "folder link", AddFolderLink));
            }
        }

        /// <summary>Every step so far, one on each line.</summary>
        public string Steps => string.Join(Environment.NewLine, _log);
        public int SeenCount => _seen.Count;

        /// <summary>How often each known limit had an effect that we accepted.</summary>
        public IReadOnlyDictionary<KnownLimit, int> LimitCounts => _limitCounts;

        /// <summary>How often we accepted that the app does not show a file, because its owner does not have the item of the file.</summary>
        public int MissingItemCount { get; private set; }

        /// <summary>
        /// How often we accepted that the app does not show the files of an owner, because
        /// none of the known files is in the library. Then the app cannot know whether the
        /// disk is mounted, and it refuses every action.
        /// </summary>
        public int BlockedOwnerCount { get; private set; }

        private bool IsWide => _secondDisk != null;
        private string SecondLibrary => Path.Combine(_secondDisk.Folder, "library");
        private string FirstLibrary => Path.Combine(_folder, "library");
        private List<string> Libraries => IsWide ? new List<string> { FirstLibrary, SecondLibrary } : new List<string> { FirstLibrary };

        public void Run(int steps)
        {
            Start();
            _profile = _app.Configure();

            if (IsWide)
            {
                _app.Get<IRootFolderRepository>().Insert(new RootFolder { Path = SecondLibrary });
            }
            else
            {
                _owner = _app.AddOwner(_profile);
            }

            try
            {
                for (var step = 1; step <= steps; step++)
                {
                    _log.Add($"{step}.");
                    _moves.Clear();
                    AddMissingOwners();
                    ActRandomly(_actions);
                    _app.WaitUntilIdle();
                    Check($"at step {step}");
                }

                CheckThatFilesAreShown("at the end");
            }
            finally
            {
                _app.Dispose();
            }
        }

        private void Check(string because)
        {
            FindRemovedOwners();

            // A folder move can leave files at the old path, so we search all library folders.
            var library = (IsWide ? Libraries : new List<string> { _owner.Path })
                .SelectMany(ReadLibraryVideos)
                .ToList();

            // A full disk leaves incomplete files, which do not have the content of a release.
            var everywhere = ReadAllVideos().Where(content => content.Contains('|')).ToHashSet();

            _kept.Except(library.Select(v => v.Content)).Should().BeEmpty("a kept file stays in the library {0}", because);
            _seen.Except(_removedByPerson).Except(everywhere).Should().BeEmpty("no file is lost {0}", because);
            _seen.UnionWith(everywhere);

            var owners = IsWide ? _app.GetOwners() : new List<Owner> { _owner };
            var otherContents = owners.SelectMany(o => _app.GetVersions(o).Where(v => !v.IsReplaceable).Select(v => ReadIfExists(o, v))).ToHashSet();

            foreach (var owner in owners)
            {
                CheckVersions(owner, otherContents, because);
            }

            _sameEntryAsBelowMount.Clear();
            _finishedOwnerIds.Clear();
            RememberShownFiles();
        }

        /// <summary>
        /// Scan every owner, and check that the app shows each video in the folder of an
        /// owner exactly once, and that every kept file is in such a folder. Call this only
        /// while every disk is there.
        /// </summary>
        private void CheckThatFilesAreShown(string because)
        {
            FindRemovedOwners();

            var owners = IsWide ? _app.GetOwners() : new List<Owner> { _owner };
            var isEveryLibraryKnown = GetUnknownLibraries(owners).Count == 0;

            owners.ForEach(_app.Scan);

            if (!isEveryLibraryKnown)
            {
                // The scan of a later owner can find the first file, and then the others can be scanned too.
                owners.ForEach(_app.Scan);
            }

            _app.WaitUntilIdle();

            var blockedOwners = GetBlockedOwners(owners);
            BlockedOwnerCount += blockedOwners.Count;
            _finishedOwnerIds.UnionWith(owners.Except(blockedOwners).Select(o => o.Id));

            CheckTemporaryNames(owners.Except(blockedOwners).ToList(), because);

            var videos = Libraries.SelectMany(ReadLibraryVideos).Where(v => v.Content.Contains('|')).ToList();
            var ownVideos = videos.Where(v => owners.Any(o => IsInFolder(o.Path, v.Path))).ToList();
            var ownContents = ownVideos.Select(v => v.Content).ToHashSet();
            var shownPaths = GetShownVideos().Where(v => v.Content.Contains('|')).Select(v => v.Path).ToList();

            shownPaths.Should().BeEquivalentTo(ownVideos.Where(v => shownPaths.Contains(v.Path) || !(blockedOwners.Any(o => IsInFolder(o.Path, v.Path)) || IsUnknownExtra(v) || IsForMissingItem(v))).Select(v => v.Path), "the app shows every file once {0}", because);

            // A new owner can get the folder of a removed one.
            _withoutOwner.ExceptWith(ownContents);
            _leftWithoutDisk.ExceptWith(ownContents);
            AcceptFilesLeftWithoutDisk();
            _kept.Except(_withoutOwner).Except(ownContents).Except(GetFilesLeftByMoves(videos)).Should().BeEmpty("each kept file is in the folder of an owner {0}", because);

            Check(because);
        }

        /// <summary>
        /// When the app does not know the files of an owner and its library is not mounted, a
        /// person can give the owner another path. The files stay in the old folder.
        /// </summary>
        private void AcceptFilesLeftWithoutDisk()
        {
            var accepted = _leftWithoutDisk.Intersect(_kept).Except(_withoutOwner).ToList();

            if (accepted.Any())
            {
                CountLimit(KnownLimit.FileLeftWithoutOwner);
                _withoutOwner.UnionWith(accepted);
            }

            _leftWithoutDisk.Clear();
        }

        private void CountLimit(KnownLimit limit)
        {
            _limitCounts[limit] = _limitCounts.GetValueOrDefault(limit) + 1;
            Log($"known limit: {limit}");
        }

        /// <summary>Return the library folders with entries of which none is on the disk.</summary>
        private List<string> GetUnknownLibraries(List<Owner> owners)
        {
            var paths = owners.SelectMany(o => _app.GetVersions(o).Select(v => _app.PathOf(o, v.RelativePath))).ToList();

            return Libraries.Where(l => paths.Any(p => IsInFolder(l, p)) && !paths.Any(p => IsInFolder(l, p) && File.Exists(p))).ToList();
        }

        private List<Owner> GetBlockedOwners(List<Owner> owners)
        {
            return GetUnknownLibraries(owners)
                .Select(library => owners.Where(o => IsInFolder(library, o.Path)).ToList())
                .SelectMany(ownersInLibrary => ownersInLibrary.Where(o => ownersInLibrary.Any(other => other.Id != o.Id && _app.GetVersions(other).Count > 0)))
                .ToList();
        }

        /// <summary>Return the path and the content of each file that the app shows and that is on the disk.</summary>
        private List<(string Path, string Content)> GetShownVideos()
        {
            return (IsWide ? _app.GetOwners() : new List<Owner> { _owner })
                .SelectMany(o => _app.GetVersions(o).Select(v => (_app.PathOf(o, v.RelativePath), ReadIfExists(o, v))))
                .Where(v => v.Item2 != null)
                .ToList();
        }

        /// <summary>The official scan leaves out a video with the name of an extra. We show it only when the app knew the file before or imported it.</summary>
        private bool IsUnknownExtra((string Path, string Content) video)
        {
            var folder = Path.GetDirectoryName(video.Path);

            return !_shown.Contains(video.Content) && !_downloads.Contains(video.Content) && _app.Get<IDiskScanService>().FilterPaths(folder, new[] { video.Path }).Count == 0;
        }

        /// <summary>
        /// There can be no entry for a video of an item that the owner does not have. A file
        /// that the app showed under the same name must keep its entry. We count these files,
        /// because we check them less.
        /// </summary>
        private bool IsForMissingItem((string Path, string Content) video)
        {
            if (_shownWithName.Contains((Path.GetFileName(video.Path), video.Content)) || !HasMissingItem(video.Path))
            {
                return false;
            }

            MissingItemCount++;

            return true;
        }

        /// <summary>Return the files that another program wrote into a folder during its move, when the app has a warning about them.</summary>
        private IEnumerable<string> GetFilesLeftByMoves(List<(string Path, string Content)> videos)
        {
            var warnings = _app.Get<IMultifileStateRepository>().GetWarnings().Select(w => w.Value).ToList();

            return videos
                .Where(v => _writtenByOthers.Contains(v.Content) && warnings.Any(w => w.StartsWith($"Some files are still in '{GetOwnerFolder(v.Path)}'")))
                .Select(v => v.Content);
        }

        private void RememberShownFiles()
        {
            _shownAtLastCheck = GetShownVideos();
            _shown.UnionWith(_shownAtLastCheck.Select(v => v.Content));
            _everShown.UnionWith(_shownAtLastCheck.Select(v => v.Content));
            _shownWithName.UnionWith(_shownAtLastCheck.Select(v => (Path.GetFileName(v.Path), v.Content)));
        }

        /// <summary>
        /// Return the files that the app showed before this moment. While a library is not
        /// mounted, we can read them only in the result of the last check.
        /// </summary>
        private List<(string Path, string Content)> GetShownBefore()
        {
            return _shownAtLastCheck.Concat(GetShownVideos()).ToList();
        }

        /// <summary>
        /// After an action removed the entries of these files, the app can no longer know
        /// them. It can leave out the ones with the name of an extra, and delete them with
        /// their folder. Every other file must still be known.
        /// </summary>
        private void ForgetFiles(IEnumerable<string> contents)
        {
            var forgotten = contents.Except(GetShownVideos().Select(v => v.Content)).ToHashSet();

            _shown.ExceptWith(forgotten);
            _downloads.ExceptWith(forgotten);
            _shownWithName.RemoveWhere(v => forgotten.Contains(v.Content));
            _kept.ExceptWith(Libraries.SelectMany(ReadLibraryVideos).Where(v => forgotten.Contains(v.Content) && IsUnknownExtra(v)).Select(v => v.Content));
        }

        private static bool IsInFolder(string folder, string path)
        {
            return path.StartsWith(folder + Path.DirectorySeparatorChar);
        }

        /// <summary>Return the folder directly in the library folder that contains the file.</summary>
        private string GetOwnerFolder(string path)
        {
            var library = Libraries.Single(l => IsInFolder(l, path));

            return Path.Combine(library, Path.GetRelativePath(library, path).Split(Path.DirectorySeparatorChar)[0]);
        }

        /// <summary>Remember the files in folders that a restored database does not know.</summary>
        private void FindFilesWithoutOwner(IEnumerable<string> contentsBefore)
        {
            var folders = _app.GetOwners().Select(o => o.Path).ToList();

            _withoutOwner.UnionWith(Libraries.SelectMany(ReadLibraryVideos).Where(v => !folders.Any(f => IsInFolder(f, v.Path))).Select(v => v.Content));
            ForgetFiles(contentsBefore);
        }

        /// <param name="owner">The owner of the versions.</param>
        /// <param name="otherContents">The contents of the files that the app shows as not replaceable.</param>
        /// <param name="because">The step.</param>
        private void CheckVersions(Owner owner, HashSet<string> otherContents, string because)
        {
            var versions = _app.GetVersions(owner);

            foreach (var version in versions)
            {
                var content = ReadIfExists(owner, version);

                if (content == null)
                {
                    continue;
                }

                if (!_kept.Contains(content) && IsOpenImport(owner, version, content, because))
                {
                    continue;
                }

                if (_kept.Contains(content))
                {
                    // One of two copies can be replaceable when the other one is not.
                    if (_canHaveCopies && otherContents.Contains(content))
                    {
                        continue;
                    }

                    if (version.IsReplaceable && _sameEntryAsBelowMount.Contains(content))
                    {
                        // A later import can move the file to the recycle bin, so from here we only check that it exists.
                        CountLimit(KnownLimit.MarkOfFileBelowMount);
                        _kept.Remove(content);
                        continue;
                    }

                    version.IsReplaceable.Should().BeFalse("only a person can turn Keep off {0}", because);
                }
                else if (_app.IsKept(version))
                {
                    _kept.Add(content);
                }
            }

            LibraryState.CheckCopies(versions, because);
        }

        /// <summary>
        /// Return whether this is the new file of an open import under the entry of the old
        /// file, which has another size. The app shows it as kept until the import has ended.
        /// Then the file must have an entry with its size and the mark of the old one.
        /// </summary>
        private bool IsOpenImport(Owner owner, OwnerVersion version, string content, string because)
        {
            var hasOwnEntry = version.Size == content.Length;

            if (_openImports.TryGetValue(content, out var getsMark))
            {
                if (!hasOwnEntry && !_finishedOwnerIds.Contains(owner.Id))
                {
                    return true;
                }

                hasOwnEntry.Should().BeTrue("the import of {0} has ended {1}", version.RelativePath, because);

                if (getsMark)
                {
                    version.IsReplaceable.Should().BeTrue("the import of {0} replaced a file with the mark {1}", version.RelativePath, because);
                }

                _openImports.Remove(content);
                _interruptedImports.Remove(content);

                return false;
            }

            if (hasOwnEntry || !_interruptedImports.Contains(content) || _finishedOwnerIds.Contains(owner.Id))
            {
                return false;
            }

            _openImports.Add(content, true);
            CountLimit(KnownLimit.EntryOfOpenImport);

            return true;
        }

        /// <summary>After this change, the end of an open import does not give the new file the mark.</summary>
        private void ExpectNoMarkOfOpenImports()
        {
            foreach (var content in _openImports.Keys.ToList())
            {
                _openImports[content] = false;
            }
        }

        private void FinishOwner()
        {
            if (!_isFaulty && !_isDiskAway)
            {
                _finishedOwnerIds.Add(_owner.Id);
            }
        }

        private void RememberDownloads(IEnumerable<string> contents)
        {
            _downloads.UnionWith(contents);

            if (_isFaulty || _isDiskAway)
            {
                _interruptedImports.UnionWith(contents);
            }
        }

        private static IEnumerable<(string Path, string Content)> ReadLibraryVideos(string folder)
        {
            return Directory.Exists(folder)
                ? Directory.GetFiles(folder, "*.mkv", SearchOption.AllDirectories)
                    .Where(path => !path.Split(Path.DirectorySeparatorChar).Contains(ReplacementRecordStore.FolderName))
                    .Select(path => (path, File.ReadAllText(path)))
                : Enumerable.Empty<(string Path, string Content)>();
        }

        /// <summary>After a scan, no video has one of our temporary names, except when another file took its own name.</summary>
        private void CheckTemporaryNames(List<Owner> owners, string because)
        {
            var ownerIds = owners.Select(o => o.Id).ToHashSet();
            var moveFolders = _app.Get<IMultifileStateRepository>().GetFolderMoves().Where(m => ownerIds.Contains(m.OwnerId)).Select(m => m.Move.TemporaryPath);

            owners.SelectMany(o => ReadBackups(o.Path)).Select(b => b.Path).Where(path => !File.Exists(path.Replace(BackupFiles.Suffix, "")))
                .Should().BeEmpty("the scan gives each file its name back {0}", because);

            owners.Select(o => _app.PathOf(o, ReplacementRecordStore.FolderName)).Concat(moveFolders).SelectMany(LibraryState.ReadVideos)
                .Should().BeEmpty("no video stays in a temporary folder {0}", because);
        }

        private static IEnumerable<(string Path, string Content)> ReadBackups(string folder)
        {
            return Directory.Exists(folder)
                ? Directory.GetFiles(folder, "*.mkv" + BackupFiles.Suffix, SearchOption.AllDirectories).Select(path => (path, File.ReadAllText(path)))
                : Enumerable.Empty<(string Path, string Content)>();
        }

        private List<string> ReadAllVideos()
        {
            var folders = IsWide ? new[] { _folder, _secondDisk.Folder } : new[] { _folder };

            // After an unfinished delete, a video has the name of a backup until the next
            // scan of its owner. The owner can be removed before that scan.
            var backups = folders.SelectMany(ReadBackups).Select(b => b.Content);

            return folders.SelectMany(LibraryState.ReadVideos).Concat(backups).ToList();
        }

        private void AddMissingOwners()
        {
            if (!IsWide)
            {
                return;
            }

            var paths = _app.GetOwners().Select(o => o.Path).ToList();

            foreach (var title in OwnerTitles.Take(Math.Max(0, OwnerTitles.Length - paths.Count)))
            {
                // A new owner can get a folder with files that the removed one left there.
                var isFree = !paths.Any(path => Path.GetFileName(path).StartsWith(title) && Path.GetDirectoryName(path) == FirstLibrary);

                paths.Add(_app.AddOwner(_profile, isFree ? title : $"{title} {_log.Count}").Path);
            }

            PickOwner();
        }

        private bool PickOwner()
        {
            var owners = _app.GetOwners();

            _owner = owners.Count == 0 ? null : owners[_random.Next(owners.Count)];

            return _owner != null;
        }

        private void MoveFolder()
        {
            var library = Libraries[_random.Next(Libraries.Count)];
            var destination = Path.Combine(library, Path.GetFileName(_owner.Path) + (_random.Next(3) == 0 ? "+" : string.Empty));

            if (_app.GetOwners().Any(o => o.Path == destination))
            {
                return;
            }

            Log($"{_owner.Path} to {destination}");
            _canHaveCopies |= _isFaulty;
            _moves.Add((_owner.Id, _owner.Path, destination));
            _app.MoveOwner(_owner, destination);
        }

        private void RemoveOwner()
        {
            var isWithFiles = _random.Next(2) == 0;

            Log($"{_owner.Path}, with files: {isWithFiles}");

            if (isWithFiles)
            {
                _kept.ExceptWith(ReadLibraryVideos(_owner.Path).Select(v => v.Content));
            }

            RemoveOwners(new List<int> { _owner.Id }, () => _app.RemoveOwner(_owner, isWithFiles));

            if (isWithFiles)
            {
                // The folder is deleted as a whole, with a file that another program wrote into it in the meantime.
                _kept.ExceptWith(_writtenByOthers.Except(Libraries.SelectMany(ReadLibraryVideos).Select(v => v.Content)));
            }
        }

        /// <summary>Run an action that can remove these owners, and remember the files that it leaves in their folders.</summary>
        private void RemoveOwners(List<int> ownerIds, Action action)
        {
            _possiblyRemovedOwners.AddRange(_app.GetOwners());
            _shownBeforeRemoval.AddRange(GetShownBefore());
            action();
            _unmounted?.Forget(ownerIds.Except(_app.GetOwners().Select(o => o.Id)));
        }

        /// <summary>Find the files of removed owners. We do this when every disk is there, and also after the app ended during the removal.</summary>
        private void FindRemovedOwners()
        {
            var ids = _app.GetOwners().Select(o => o.Id).ToHashSet();
            var removedOwners = _possiblyRemovedOwners.Where(o => !ids.Contains(o.Id)).ToList();

            var contents = _shownBeforeRemoval.Where(v => removedOwners.Any(o => IsInFolder(o.Path, v.Path))).Select(v => v.Content).ToList();

            _possiblyRemovedOwners.Clear();
            _shownBeforeRemoval.Clear();

            if (removedOwners.Any())
            {
                _withoutOwner.UnionWith(removedOwners.SelectMany(o => ReadLibraryVideos(o.Path)).Select(v => v.Content));
                ForgetFiles(contents);
            }
        }

        /// <summary>Import a file of the library again, through a second path to the library folder.</summary>
        private void ImportThroughOtherPath()
        {
            OnRandomVersion(version =>
            {
                var library = Path.GetDirectoryName(_owner.Path);
                var release = RandomRelease();

                using var otherPath = new OtherPath(library, Path.Combine(_folder, "other-path"));
                var path = Path.Combine(otherPath.Path, Path.GetFileName(_owner.Path), version.RelativePath);

                if (!File.Exists(path))
                {
                    return;
                }

                _canHaveCopies = true;

                if (_random.Next(2) == 0)
                {
                    _app.ManualImport(_owner, FileImportMode.Move, path);
                }
                else
                {
                    _app.ImportExistingDownload(_owner, release, path, _app.Grab(_owner, release, ReleaseSourceType.InteractiveSearch));
                }
            });
        }

        /// <summary>
        /// Between two steps of a change, another program puts a different file at the path
        /// of a version, also when the change moved that version away.
        /// </summary>
        private void ActWithOtherProgram()
        {
            var method = DiskMethods.Append(nameof(IVersionFiles.Rename)).ElementAt(_random.Next(DiskMethods.Length + 1));
            var call = _random.Next(1, 5);
            var paths = _app.GetVersions(_owner).Select(v => _app.PathOf(_owner, v.RelativePath)).ToList();

            if (paths.Count == 0)
            {
                return;
            }

            var path = paths[_random.Next(paths.Count)];
            var isSameSize = _random.Next(2) == 0;

            Log($"before {method} {call}: {path}, same size: {isSameSize}");
            _faults.RunBeforeCall(method, call, () => WriteAsOtherProgram(path, isSameSize));

            ActWithFaults();
        }

        private void WriteAsOtherProgram(string path, bool isSameSize)
        {
            if (!Directory.Exists(Path.GetDirectoryName(path)))
            {
                return;
            }

            var content = RandomRelease().Content;
            var oldContent = File.Exists(path) ? File.ReadAllText(path) : null;

            Log(oldContent == null ? "written to a free name" : "changed");

            if (oldContent != null)
            {
                _kept.Remove(oldContent);
                _removedByPerson.Add(oldContent);
                File.Delete(path);
            }

            if (isSameSize && oldContent != null)
            {
                // The unique part at the end has 36 characters.
                var start = oldContent.Length - 36;
                content = content.Length > oldContent.Length ? content[..start] + content[^36..] : content.PadRight(oldContent.Length, '+');
                File.WriteAllText(path, content);

                // We know a file by its path and size, so this one can be replaced like the
                // old one. It must still exist somewhere afterwards.
                _seen.Add(content);
                return;
            }

            content = WithOtherSize(content);
            File.WriteAllText(path, content);
            _writtenByOthers.Add(content);
            _kept.Add(content);
        }

        /// <summary>
        /// Make the content longer than every release and different in size from every other
        /// changed file, because we compare the size to find a changed file.
        /// </summary>
        private string WithOtherSize(string content)
        {
            content = content.PadRight(1000, '+') + new string('+', _random.Next(1, 1000));

            while (!_changedSizes.Add(content.Length))
            {
                content += "+";
            }

            return content;
        }

        private void AddFolderLink()
        {
            var release = RandomRelease();
            var target = Path.Combine(_folder, "elsewhere", _log.Count.ToString());
            var link = _app.PathOf(_owner, $"Linked {_log.Count}");

            release.WriteTo(Path.Combine(target, $"{release.Title}.linked.mkv"));
            Directory.CreateDirectory(_owner.Path);
            Directory.CreateSymbolicLink(link, target);
            _kept.Add(release.Content);
        }

        private void Import(ReleaseSourceType source)
        {
            var release = RandomRelease();

            Log(release.Title);
            RememberDownloads(new[] { release.Content });

            var results = _app.ImportDownload(_owner, release, source, _random.Next(2) == 0);

            if (results.Any(result => result.Result == FileImportResultType.Imported))
            {
                FinishOwner();
            }
        }

        private void Scan()
        {
            _app.Scan(_owner);
            FinishOwner();
        }

        private void ManualImport()
        {
            var releases = Enumerable.Range(0, _random.Next(1, 4)).Select(_ => RandomRelease()).ToList();
            var mode = _random.Next(2) == 0 ? FileImportMode.Copy : FileImportMode.Move;

            Log($"{mode} {string.Join(", ", releases.Select(r => r.Title))}");
            RememberDownloads(releases.Select(r => r.Content).ToList());
            _app.ManualImport(_owner, mode, releases.Select(r => r.CreateIn(_app.DownloadFolder)).ToArray());
        }

        private void AddOwnFile()
        {
            var release = RandomRelease();
            var path = _app.PathOf(_owner, $"{release.Title}.own{_log.Count}.mkv");

            Log(release.Title);
            release.WriteTo(path);
            _kept.Add(release.Content);

            if (_random.Next(2) == 0)
            {
                Log("import");
                _app.ManualImport(_owner, FileImportMode.Auto, path);
            }
        }

        private void ChangeKeep(bool keep)
        {
            OnRandomVersion(version =>
            {
                ChangeByPerson(version, !keep, () => _app.Editor.SetKeep(_owner.Id, version.RelativePath, keep));

                if (keep && ReadIfExists(version) is { } content)
                {
                    _kept.Add(content);
                }
            });
        }

        private void ChangeCopy()
        {
            var ids = _app.Get<ICopyListService>().Get().Copies.Select(c => (int?)c.Id).Prepend(null).ToList();
            var copyId = ids[_random.Next(ids.Count)];

            Log(copyId?.ToString() ?? "measured");
            ExpectNoMarkOfOpenImports();
            OnRandomVersion(version => _app.Editor.SetCopy(_owner.Id, version.RelativePath, copyId));
        }

        /// <summary>Add, remove, rename and move copies. No file may become replaceable.</summary>
        private void ChangeList()
        {
            var starts = Enum.GetValues<CopyStart>().Where(s => s == CopyStart.Lowest || _random.Next(2) == 0).ToList();
            var ids = _app.Get<ICopyListService>().Get().Copies.Select(c => c.Id).Where(_ => _random.Next(4) > 0).OrderBy(_ => _random.Next()).ToList();
            var copies = starts.Select((start, i) => (Id: ids.ElementAtOrDefault(i), Name: $"Copy {start} {_random.Next(100)}", Start: start)).ToArray();
            var markedBefore = GetMarkedFiles();

            Log(string.Join(", ", copies.Select(c => $"{c.Id} {c.Start}")));
            ExpectNoMarkOfOpenImports();
            _app.SaveCopies(copies);
            GetMarkedFiles().Except(markedBefore).Should().BeEmpty("a change of the list makes no file replaceable");
        }

        private List<string> GetMarkedFiles()
        {
            return _app.Get<IMultifileFileRepository>().All().Where(f => f.Replaceable).Select(f => $"{f.OwnerId} {f.RelativePath}").ToList();
        }

        private void Rename()
        {
            var format = MultifileTestApp.NamingFormats[_random.Next(MultifileTestApp.NamingFormats.Length)];

            Log(format);
            _app.SetNaming(format);
            _app.Rename(_owner);
        }

        private void Delete()
        {
            OnRandomVersion(version => ChangeByPerson(version, true, () =>
            {
                if (version.IsMain)
                {
                    _app.DeleteMainFile(_owner, version);
                }
                else
                {
                    _app.Editor.Delete(_owner.Id, version);
                }
            }));
        }

        /// <summary>
        /// Run a change that a person makes. When it ends Keep, the file is not kept
        /// afterwards. After a fault we do not know whether the change was made, and
        /// the next check reads the result.
        /// </summary>
        private void ChangeByPerson(OwnerVersion version, bool endsKeep, Action change)
        {
            var content = ReadIfExists(version);

            if (endsKeep && _isFaulty && content != null)
            {
                _kept.Remove(content);
            }

            change();

            if (endsKeep && content != null)
            {
                _kept.Remove(content);
            }
        }

        private void Housekeep()
        {
            foreach (var task in _app.Get<IEnumerable<IHousekeepingTask>>())
            {
                task.Clean();
            }
        }

        private void RemoveOnDisk()
        {
            if (_log.Count % 2 == 0)
            {
                Log("rename");
                OnRandomVersion(ChangeCaseOnDisk);
            }
            else
            {
                OnRandomVersion(version => RemoveByPerson(version, File.Delete));
            }
        }

        /// <summary>Change only upper and lower case in the name. After the next scan, it is another file, and the app keeps it.</summary>
        private void ChangeCaseOnDisk(OwnerVersion version)
        {
            var path = _app.PathOf(_owner, version.RelativePath);
            var name = Path.GetFileName(path);
            var lowerName = name.ToLowerInvariant();
            var rest = name[1..];
            var newPath = Path.Combine(Path.GetDirectoryName(path), name == lowerName ? $"{char.ToUpperInvariant(name[0])}{rest}" : lowerName);
            var content = ReadIfExists(version);

            if (content == null || Directory.GetFiles(Path.GetDirectoryName(path)).Contains(newPath))
            {
                return;
            }

            // On a disk that ignores case, a direct rename can do nothing.
            File.Move(path, path + ".tmp");
            File.Move(path + ".tmp", newPath);
            _app.Scan(_owner);
            ForgetFiles(new[] { content });

            if (GetShownVideos().Any(v => v.Path == newPath))
            {
                _kept.Add(content);
            }
        }

        private void ReplaceOnDisk()
        {
            var content = WithOtherSize(RandomRelease().Content);

            OnRandomVersion(version => RemoveByPerson(version, path =>
            {
                // The file can be a hard link, so we do not write into it.
                File.Delete(path);
                File.WriteAllText(path, content);
                _kept.Add(content);
            }));
        }

        private void RemoveByPerson(OwnerVersion version, Action<string> change)
        {
            var content = ReadIfExists(version);

            if (content == null)
            {
                return;
            }

            change(_app.PathOf(_owner, version.RelativePath));
            _kept.Remove(content);
            _removedByPerson.Add(content);
        }

        private void Start(FaultInjector faults = null)
        {
            _faults = faults ?? new FaultInjector();
            _app = new MultifileTestApp(_folder, _faults, _recycleBin, IsWide ? ReplaceServices : null);
        }

        private void Restart()
        {
            _app.Dispose();
            Start();
        }

        private void RestartAndCheck()
        {
            Restart();
            CheckAfterRestart();
        }

        /// <summary>The scan in this check can hide errors in later steps, so we check only after some restarts.</summary>
        private void CheckAfterRestart()
        {
            if (_log.Count % 2 == 0)
            {
                CheckThatFilesAreShown("after the restart");
            }
        }

        private void SaveDatabase()
        {
            _app.Dispose();
            _savedDatabase = Path.Combine(_folder, "saved.db");
            File.Copy(Path.Combine(_app.DataFolder, MultifileTestApp.DatabaseName), _savedDatabase, true);
            Start();
        }

        private void RestoreDatabase()
        {
            if (_savedDatabase == null)
            {
                return;
            }

            var shownBefore = GetShownBefore().Select(v => v.Content).ToList();

            _app.Dispose();
            File.Copy(_savedDatabase, Path.Combine(_app.DataFolder, MultifileTestApp.RestoreName));
            Start();

            // Otherwise the next steps run before the first scan has started.
            if (_random.Next(3) > 0)
            {
                Log("first scan");
                _app.Get<IExecute<FirstScanCommand>>().Execute(new FirstScanCommand());
            }

            _openImports.Clear();
            _interruptedImports.Clear();
            FindFilesWithoutOwner(shownBefore);
        }

        private void ActWithCrash()
        {
            var moment = IsWide
                ? Enum.GetValues<FaultMoment>()[_random.Next(3)]
                : _random.Next(2) == 0 ? FaultMoment.BeforeCall : FaultMoment.AfterCall;

            _app.Dispose();
            Start(new FaultInjector(_random.Next(1, 40), moment));
            ActWithFaults();
            Log(_faults.FailedCall ?? "no crash");
            Restart();
            CheckAfterRestart();
        }

        private void ActWithFullDisk()
        {
            var method = DiskMethods[_random.Next(DiskMethods.Length)];
            var call = _random.Next(1, 5);
            var times = _random.Next(3) == 0 ? 1000 : _random.Next(1, 4);

            Log($"{method} {call}, {times} times");
            _faults.FillDisk(method, call, times);
            ActWithFaults();
        }

        private void ActWhileLibraryGoesAway()
        {
            var method = DiskMethods[_random.Next(DiskMethods.Length)];
            var call = _random.Next(1, 4);
            var library = Libraries[IsWide ? _random.Next(Libraries.Count) : 0];
            var isAway = false;
            var unmounted = FindShownFiles(library);

            Log($"before {method} {call}");
            _faults.RunBeforeCall(method, call, () =>
            {
                Unmount(library);
                _unmounted = unmounted;
                _unmounted.FindLimit();
                isAway = true;
            });

            ActWithFaults();

            if (isAway)
            {
                CheckBelowMount(library);
                Mount(library);
            }
        }

        private void ActWithFaults()
        {
            _faults.IsActive = true;
            _isFaulty = true;

            try
            {
                ActRandomly(_changes);
            }
            finally
            {
                _app.WaitUntilIdle();
                _faults.IsActive = false;
                _isFaulty = false;
            }
        }

        private void ActWithoutDisk(string folder)
        {
            _app.WaitUntilIdle();
            _unmounted = Libraries.Contains(folder) ? FindShownFiles(folder) : null;
            Unmount(folder);
            _isDiskAway = true;

            if (_unmounted != null)
            {
                AddOldFolders(folder);
            }

            for (var i = _random.Next(1, 4); i > 0; i--)
            {
                if (_random.Next(6) == 0)
                {
                    Log("restart");
                    Restart();
                }

                _unmounted?.FindLimit();
                ActRandomly(_changes);
                _app.WaitUntilIdle();
                CheckBelowMount(folder);
            }

            Mount(folder);
        }

        private static void Unmount(string folder)
        {
            Directory.Move(folder, folder + DiskSuffix);
            Directory.CreateDirectory(folder);
        }

        /// <summary>
        /// Find the owners with files that the app has shown, before the disk of a library goes
        /// away. We read the disk and our memory, not the entries in the app.
        /// </summary>
        private UnmountedLibrary FindShownFiles(string library)
        {
            var owners = IsWide ? _app.GetOwners() : new List<Owner> { _owner };

            var ownersWithFiles = owners
                .Where(o => IsInFolder(library, o.Path) && ReadLibraryVideos(o.Path).Any(v => _shown.Contains(v.Content)))
                .ToDictionary(o => o.Id, o => o.Path);

            return new UnmountedLibrary(library, ownersWithFiles);
        }

        private static string OnRealDisk(string library, string path)
        {
            return library + DiskSuffix + path[library.Length..];
        }

        /// <summary>
        /// Write old videos into the folders of the owners below the mount. We do this only
        /// when at least two owners have files in the library. With one owner, the app
        /// cannot tell an old folder from the real one.
        /// </summary>
        private void AddOldFolders(string library)
        {
            if (_random.Next(2) == 0)
            {
                return;
            }

            var owners = _app.GetOwners().Where(o => IsInFolder(library, o.Path) && _app.GetVersions(o).Count > 0).ToList();

            if (owners.Count < 2)
            {
                return;
            }

            Log("old folders");

            foreach (var owner in owners)
            {
                var release = TestRelease.Create(Qualities[_random.Next(Qualities.Length)], "OLD");
                release.WriteTo(_app.PathOf(owner, release.Title + ".mkv"));
            }

            _filesBelowMount.AddRange(ReadBelowMount(library));
        }

        /// <summary>Return every folder and file, with the content of the files.</summary>
        private static List<string> ReadBelowMount(string folder)
        {
            return Directory.GetFileSystemEntries(folder, "*", SearchOption.AllDirectories)
                .OrderBy(path => path, StringComparer.Ordinal)
                .Select(path => File.Exists(path) ? $"{path}: {File.ReadAllText(path)}" : path)
                .ToList();
        }

        /// <summary>
        /// Check that the last action changed nothing in the folder of a disk that is not
        /// mounted. We accept a change only when the app could not know that the disk is away.
        /// </summary>
        private void CheckBelowMount(string folder)
        {
            if (_unmounted?.Limit is { } limit)
            {
                if (!_unmounted.IsCounted && !ReadBelowMount(folder).SequenceEqual(_filesBelowMount))
                {
                    CountLimit(limit);
                    _unmounted.IsCounted = true;
                }

                return;
            }

            ReadBelowMount(folder).Should().Equal(_filesBelowMount, "we change nothing in the folder of a disk that is not mounted");
        }

        /// <summary>Put the disk back. The mount hides the files below it, so we move them out of the way.</summary>
        private void Mount(string folder)
        {
            if (_unmounted != null)
            {
                FindEffectsOfMount(folder);
            }

            _filesBelowMount.Clear();
            _unmounted = null;
            _isDiskAway = false;

            Directory.Move(folder, Directory.CreateDirectory(folder + "-hidden").FullName + $"/{_log.Count}");
            Directory.Move(folder + DiskSuffix, folder);
        }

        /// <summary>
        /// Find the files that the mount hides, the files on the real disk with the path and
        /// size of a hidden one, and the files whose owner has another path.
        /// </summary>
        private void FindEffectsOfMount(string library)
        {
            var hidden = ReadLibraryVideos(library).ToList();
            var shownContents = _shownAtLastCheck.Select(v => v.Content).ToHashSet();

            hidden.Where(v => _kept.Contains(v.Content) && shownContents.Contains(v.Content) && !_moves.Any(m => IsInFolder(m.Destination, v.Path)))
                .Should().BeEmpty("a file that the app showed leaves its disk only when a person moves its folder");

            foreach (var video in hidden.Where(v => !_kept.Contains(v.Content)))
            {
                var path = OnRealDisk(library, video.Path);
                var content = File.Exists(path) ? File.ReadAllText(path) : null;

                if (content?.Length == video.Content.Length && !shownContents.Contains(content))
                {
                    _sameEntryAsBelowMount.Add(content);
                }
            }

            _kept.ExceptWith(hidden.Select(v => v.Content));
            _leftWithoutDisk.UnionWith(_moves
                .Where(m => IsInFolder(library, m.Source) && !_unmounted.HasShownFiles(m.OwnerId))
                .SelectMany(m => ReadLibraryVideos(OnRealDisk(library, m.Source)))
                .Select(v => v.Content)
                .Except(_everShown));
        }

        private void OnRandomVersion(Action<OwnerVersion> act)
        {
            var versions = _app.GetVersions(_owner);

            if (versions.Count == 0)
            {
                return;
            }

            var version = versions[_random.Next(versions.Count)];

            Log(version.RelativePath);
            act(version);
        }

        private string ReadIfExists(OwnerVersion version)
        {
            return ReadIfExists(_owner, version);
        }

        private string ReadIfExists(Owner owner, OwnerVersion version)
        {
            var path = _app.PathOf(owner, version.RelativePath);

            return File.Exists(path) ? File.ReadAllText(path) : null;
        }

        private TestRelease RandomRelease()
        {
            var name = TestRelease.Names[_random.Next(TestRelease.Names.Length)];

            return TestRelease.Create(Qualities[_random.Next(Qualities.Length)], _random.Next(2) == 0 ? "GROUP" : _log.Count % 2 == 0 ? "SECOND" : "OTHER", name);
        }

        private void ActRandomly(List<(int Weight, string Name, Action Act)> actions)
        {
            if (IsWide && !PickOwner())
            {
                return;
            }

            var number = _random.Next(actions.Sum(a => a.Weight));
            var index = 0;

            while (number >= actions[index].Weight)
            {
                number -= actions[index].Weight;
                index++;
            }

            _log[^1] += $" {actions[index].Name}";

            var stateBefore = ReadState();

            try
            {
                actions[index].Act();
            }
            catch (MultifileConflictException e)
            {
                Log(e.Message);
            }
            catch (NzbDroneClientException e) when (_isFaulty && e.Message.StartsWith("Unable to delete"))
            {
                Log(e.Message);
            }
            catch (Exception e) when (e is OwnerNotReadyException or NzbDroneClientException)
            {
                CheckRefusalWithoutLibrary(stateBefore);
                Log(e.Message);
            }
            catch (Exception e) when (_isFaulty && (e is IOException or SQLiteException))
            {
                Log(e.Message);
            }
        }

        /// <summary>
        /// The app refuses these actions only when it finds none of the files, for
        /// example because the disk is not mounted. Then nothing may have changed.
        /// </summary>
        private void CheckRefusalWithoutLibrary(string stateBefore)
        {
            _app.GetVersions(_owner).Select(ReadIfExists).Should().NotContain(content => content != null, "the app refuses the action only without its files");

            if (!_isFaulty)
            {
                ReadState().Should().Be(stateBefore, "a refused action changes no file and no row");
            }
        }

        /// <summary>Return every video with its content, and the rows about them.</summary>
        private string ReadState()
        {
            var videos = Directory.GetFiles(_folder, "*.mkv", SearchOption.AllDirectories)
                .OrderBy(path => path, StringComparer.Ordinal)
                .Select(path => $"{path}: {File.ReadAllText(path)}");

            var rows = _app.Get<IMultifileFileRepository>().All().OrderBy(f => f.Id).Select(f => f.ToJson());

            return string.Join(Environment.NewLine, videos.Concat(rows).Concat(_app.GetOfficialRows()));
        }

        private void Log(string text)
        {
            _log[^1] += $" ({text})";
        }
    }
}
