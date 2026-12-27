namespace NzbDrone.Core.Test.Multifile
{
    /// <summary>
    /// Effects that the random sequences accept, and count. UnknownMountFixture and
    /// FullDiskFixture contain a direct test for each of them.
    /// </summary>
    public enum KnownLimit
    {
        /// <summary>The disk was not mounted and the app knew no file of the library, so files got below its mount.</summary>
        ChangeBelowMountOfNewLibrary,

        /// <summary>After a person removed owners, no other known file was missing, so files got below the mount.</summary>
        ChangeBelowMountAfterRemoval,

        /// <summary>A file that the app did not know has the path and size of a file below the mount, and got its mark.</summary>
        MarkOfFileBelowMount,

        /// <summary>The app did not know the files of an owner, so they stayed behind when the owner got another path.</summary>
        FileLeftWithoutOwner,

        /// <summary>An import stopped after the new file got the name of the old one, so the app shows it as kept until the import is finished.</summary>
        EntryOfOpenImport
    }
}
