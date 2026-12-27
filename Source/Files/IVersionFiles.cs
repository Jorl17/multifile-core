using System;
using System.Collections.Generic;

namespace NzbDrone.Core.Multifile.Files
{
    /// <summary>
    /// The disk actions for library files. No action overwrites an existing entry,
    /// and a link with a missing target also counts as an existing entry.
    /// </summary>
    public interface IVersionFiles
    {
        bool EntryExists(string path);

        /// <summary>
        /// Return the path of every file in the folder and its subfolders, with the letters
        /// that the disk has. Throw when we cannot read one of the folders.
        /// </summary>
        List<string> ReadFiles(string folder);

        /// <summary>Return whether the file exists, can be reached and has this size.</summary>
        bool HasSize(string path, long size);

        /// <summary>Compare two files byte by byte.</summary>
        bool HaveSameContent(string first, string second);

        bool FolderExists(string path);
        bool IsLink(string path);

        /// <summary>
        /// Make a second file with the same content and date, as a hard link when that
        /// is allowed and possible. Throw when the source changes during a copy.
        /// </summary>
        void LinkOrCopy(string source, string destination, bool allowLink);

        void CreateLink(string path, string target, bool isFolder);

        /// <summary>
        /// Give a file or folder another path on the same disk in one step. This never
        /// copies. Throw when the destination is on another disk.
        /// </summary>
        void Rename(string source, string destination);

        /// <summary>The same as Rename, but return false when the destination is on another disk.</summary>
        bool TryRename(string source, string destination);

        /// <summary>
        /// Move a file and create the folder of the destination. The new name is
        /// written to the disk before we delete the source. Throw when the source
        /// changes during a copy.
        /// </summary>
        void Move(string source, string destination);

        /// <summary>Delete a file or a link, but never the target of the link.</summary>
        void Delete(string path);

        DateTime GetDate(string path);

        /// <summary>Set the date to the current time, and throw when the date on disk is still old.</summary>
        void RefreshDate(string path);

        string ReadText(string path);

        /// <summary>Replace the content of one of our own small files and flush it to the disk.</summary>
        void WriteText(string path, string contents);
    }
}
