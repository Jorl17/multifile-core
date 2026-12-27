using System.Net;
using NzbDrone.Core.Exceptions;

namespace NzbDrone.Core.Multifile
{
    /// <summary>
    /// A change by a person that is not possible at the moment. The message is shown
    /// to them.
    /// </summary>
    public class MultifileConflictException : NzbDroneClientException
    {
        public MultifileConflictException(string message)
            : base(HttpStatusCode.Conflict, message)
        {
        }
    }
}
