using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NzbDrone.Core.Messaging.Events;

namespace NzbDrone.Core.Test.Multifile
{
    /// <summary>
    /// Runs the asynchronous event handlers of one test app and counts them. The test
    /// waits for them before it copies or deletes the folder of the app, because
    /// they write to the database in that folder.
    /// </summary>
    public sealed class BackgroundWork : TaskScheduler
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(1);

        private readonly object _lock = new object();
        private int _pending;

        public void Attach(IEventAggregator eventAggregator)
        {
            var field = typeof(EventAggregator).GetField("_taskFactory", BindingFlags.Instance | BindingFlags.NonPublic);

            field.SetValue(eventAggregator, new TaskFactory(this));
        }

        public void WaitUntilIdle()
        {
            var end = DateTime.UtcNow + Timeout;

            lock (_lock)
            {
                while (_pending > 0)
                {
                    var remaining = end - DateTime.UtcNow;

                    if (remaining <= TimeSpan.Zero || !Monitor.Wait(_lock, remaining))
                    {
                        throw new TimeoutException($"{_pending} event handlers are still running");
                    }
                }
            }
        }

        protected override void QueueTask(Task task)
        {
            lock (_lock)
            {
                _pending++;
            }

            ThreadPool.UnsafeQueueUserWorkItem(_ => Run(task), null);
        }

        protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued)
        {
            return false;
        }

        protected override IEnumerable<Task> GetScheduledTasks()
        {
            return Enumerable.Empty<Task>();
        }

        private void Run(Task task)
        {
            try
            {
                TryExecuteTask(task);
            }
            finally
            {
                lock (_lock)
                {
                    _pending--;
                    Monitor.PulseAll(_lock);
                }
            }
        }
    }
}
