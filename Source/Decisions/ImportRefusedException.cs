using NzbDrone.Common.Exceptions;

namespace NzbDrone.Core.Multifile.Decisions
{
    /// <summary>A new file is refused, and nothing in the library changed.</summary>
    public class ImportRefusedException : NzbDroneException
    {
        public ImportRefusedException(string message)
            : base(message)
        {
        }
    }
}
