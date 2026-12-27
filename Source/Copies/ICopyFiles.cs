using System.Collections.Generic;

namespace NzbDrone.Core.Multifile.Copies
{
    public interface ICopyFiles
    {
        /// <summary>
        /// Return every main file and every row of ours, from the database only. A main
        /// file and the row with the same path and size are one entry.
        /// </summary>
        List<CopyFile> GetAll();

        /// <summary>Return the title of an owner for a message, or null when it is gone.</summary>
        string GetTitle(int ownerId);
    }
}
