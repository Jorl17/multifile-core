using NzbDrone.Core.Messaging.Commands;

namespace NzbDrone.Core.Multifile.Downloads
{
    public class RemoveFinishedDownloadsCommand : Command
    {
        public override bool SendUpdatesToClient => true;
    }
}
