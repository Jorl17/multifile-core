using System.Net;
using NzbDrone.Core.Exceptions;

namespace NzbDrone.Core.Multifile.Copies
{
    /// <summary>A list of copies, or settings for one of them, that a person entered and that is not possible.</summary>
    public class InvalidCopyListException : NzbDroneClientException
    {
        public InvalidCopyListException(string message)
            : base(HttpStatusCode.BadRequest, message)
        {
        }
    }
}
