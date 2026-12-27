using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace NzbDrone.Core.Test.Multifile
{
    /// <summary>
    /// A library folder whose disk is not mounted, with the owners whose files the app has
    /// shown. From these we calculate whether the app can know that the disk is away.
    /// </summary>
    public class UnmountedLibrary
    {
        private readonly Dictionary<int, string> _ownersWithFiles;
        private bool _hasRemovedOwner;

        public UnmountedLibrary(string path, Dictionary<int, string> ownersWithFiles)
        {
            Path = path;
            _ownersWithFiles = ownersWithFiles;
        }

        public string Path { get; }

        /// <summary>Why the app cannot know that the disk is away, or null when it must know that.</summary>
        public KnownLimit? Limit { get; private set; }

        /// <summary>Whether we already counted a change below the mount.</summary>
        public bool IsCounted { get; set; }

        public bool HasShownFiles(int ownerId)
        {
            return _ownersWithFiles.ContainsKey(ownerId);
        }

        /// <summary>Remove owners that a person or a list removed from the app.</summary>
        public void Forget(IEnumerable<int> ownerIds)
        {
            foreach (var id in ownerIds)
            {
                _hasRemovedOwner |= _ownersWithFiles.Remove(id);
            }
        }

        /// <summary>
        /// Find out before each action whether a limit applies. Without known files, the
        /// folder looks like a new library. With one owner, an old folder of that owner below
        /// the mount looks like the real one. After the first change below the mount, the app
        /// knows files there, so the limit applies until the disk is back.
        /// </summary>
        public void FindLimit()
        {
            var looksMounted = _ownersWithFiles.Count == 0 || (_ownersWithFiles.Count == 1 && Directory.Exists(_ownersWithFiles.Values.Single()));

            if (Limit == null && looksMounted)
            {
                Limit = _hasRemovedOwner ? KnownLimit.ChangeBelowMountAfterRemoval : KnownLimit.ChangeBelowMountOfNewLibrary;
            }
        }
    }
}
