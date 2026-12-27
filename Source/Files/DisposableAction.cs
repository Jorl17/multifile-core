using System;

namespace NzbDrone.Core.Multifile.Files
{
    /// <summary>Runs an action at the end of a using block.</summary>
    public sealed class DisposableAction : IDisposable
    {
        private readonly Action _action;

        public DisposableAction(Action action)
        {
            _action = action;
        }

        public void Dispose()
        {
            _action();
        }
    }
}
