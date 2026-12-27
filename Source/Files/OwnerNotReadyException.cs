using NzbDrone.Common.Exceptions;

namespace NzbDrone.Core.Multifile.Files
{
    /// <summary>
    /// An interrupted import of the owner could not be finished or undone, for
    /// example because the disk of the recycle bin is not mounted.
    /// </summary>
    public class OwnerNotReadyException : NzbDroneException
    {
        public OwnerNotReadyException(string message)
            : base(message)
        {
        }
    }
}
