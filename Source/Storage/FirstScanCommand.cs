using NzbDrone.Core.Messaging.Commands;

namespace NzbDrone.Core.Multifile.Storage
{
    public class FirstScanCommand : Command
    {
        public override bool SendUpdatesToClient => true;
        public override bool IsLongRunning => true;
        public override string CompletionMessage => "Finished the first scan of the library";
    }
}
