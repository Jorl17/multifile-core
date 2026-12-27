using System.Collections.Generic;
using System.IO;
using System.Linq;
using FluentAssertions;
using NzbDrone.Core.Multifile.Files;

namespace NzbDrone.Core.Test.Multifile
{
    /// <summary>Checks that are true for every owner after every completed action or restart.</summary>
    public static partial class LibraryState
    {
        public static List<string> ReadVideos(string folder)
        {
            return Directory.Exists(folder)
                ? Directory.GetFiles(folder, "*.mkv", SearchOption.AllDirectories).Select(File.ReadAllText).ToList()
                : new List<string>();
        }

        /// <summary>Return the size of the video, also when the path is a link to it.</summary>
        private static long ReadSize(string path)
        {
            var file = new FileInfo(path);

            return ((FileInfo)file.ResolveLinkTarget(true) ?? file).Length;
        }

        /// <summary>
        /// Check that every video in the folder has exactly one entry with its size, that
        /// the main files are linked correctly, and that no import is open.
        /// </summary>
        public static void ShouldBeConsistent(MultifileTestApp app, Owner owner, string because)
        {
            var versions = app.GetVersions(owner);

            var recordFolder = app.PathOf(owner, ReplacementRecordStore.FolderName);

            if (Directory.Exists(recordFolder))
            {
                Directory.GetFiles(recordFolder, "*.json").Should().BeEmpty("no import is open {0}", because);
            }

            versions.Select(v => v.RelativePath).Should().BeEquivalentTo(app.GetVideosOnDisk(owner), "every video has one entry {0}", because);
            versions.Should().NotContain(v => ReadSize(app.PathOf(owner, v.RelativePath)) != v.Size, "sizes are correct {0}", because);
            CheckCopies(versions, because);
            CheckMainFiles(app, owner, versions, because);
        }

        public static void CheckCopies(IEnumerable<OwnerVersion> versions, string because)
        {
            versions.Where(v => v.IsReplaceable)
                .SelectMany(v => v.Items.Select(item => (v.CopyId, item)))
                .Should().OnlyHaveUniqueItems("each copy of an item has at most one replaceable file {0}", because);
        }
    }
}
