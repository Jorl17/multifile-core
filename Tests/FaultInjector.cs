using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NzbDrone.Common.Multifile;
using NzbDrone.Core.Multifile.Files;

namespace NzbDrone.Core.Test.Multifile
{
    public enum FaultMoment
    {
        BeforeCall,

        /// <summary>Leave an incomplete file when the call copies one.</summary>
        DuringCall,
        AfterCall
    }

    public class ProcessEndedException : IOException
    {
        public ProcessEndedException()
            : base("The process has ended")
        {
        }
    }

    /// <summary>
    /// Simulates the end of the process. We count the calls that change files or
    /// rows. The chosen call and every later one throw, so nothing changes after
    /// that moment, not even in a catch block.
    /// </summary>
    public class FaultInjector
    {
        private const int Never = 0;
        private const string PartialSuffix = ".multifile-partial";

        private static readonly string[] ChangePrefixes = { "Insert", "Update", "Upsert", "Delete", "Save", "SetFields", "SetValue", "Add", "Link", "Move", "Refresh", "Write", "TryCreateHardLink", "TryRename", "Rename", "CreateLink", "Apply" };

        private readonly FaultMoment _moment;
        private int _failingCall;
        private string _failingMethod;
        private int _calls;
        private string _hookedMethod;
        private int _hookedCall;
        private int _hookedTimes;
        private int _hookedCalls;
        private Action<object[]> _hook;

        public FaultInjector()
            : this(Never, FaultMoment.BeforeCall)
        {
        }

        public FaultInjector(int failingCall, FaultMoment moment)
        {
            _failingCall = failingCall;
            _moment = moment;
        }

        public bool IsActive { get; set; }
        public bool HasFailed { get; private set; }
        public string FailedCall { get; private set; }

        /// <summary>The method and the path arguments of every call while the injector is active, in order.</summary>
        public List<(string Method, string[] Paths)> Calls { get; } = new List<(string Method, string[] Paths)>();

        /// <summary>
        /// Throw an exception for a full disk in some calls of the method, counted from
        /// the moment that the faults are active. The other calls work.
        /// </summary>
        public void FillDisk(string method, int firstCall = 1, int times = 1)
        {
            _hookedMethod = method;
            _hookedCalls = 0;
            _hookedCall = firstCall;
            _hookedTimes = times;
            _hook = args =>
            {
                if (FindPartialFile(method, args) is { } partialFile)
                {
                    WritePartOfFile(partialFile);
                }

                throw new IOException("No space left on device");
            };
        }

        /// <summary>Run an action just before one call of the method.</summary>
        public void RunBeforeCall(string method, int call, Action action)
        {
            _hookedMethod = method;
            _hookedCalls = 0;
            _hookedCall = call;
            _hookedTimes = 1;
            _hook = _ => action();
        }

        /// <summary>Run an action when a copy to another disk is complete, just before it gets its name.</summary>
        public void RunBeforeCopyGetsName(Action action)
        {
            var hasRun = false;

            _hookedMethod = nameof(IExclusiveRename.TryRename);
            _hookedCalls = 0;
            _hookedCall = 1;
            _hookedTimes = 1000;
            _hook = args =>
            {
                if (!hasRun && ((string)args[0]).EndsWith(PartialSuffix))
                {
                    hasRun = true;
                    action();
                }
            };
        }

        /// <summary>End the process before this call of the method, counted from the moment that the faults are active.</summary>
        public void EndAtCall(string method, int call)
        {
            _failingMethod = method;
            _failingCall = call;
        }

        public T Wrap<T>(T inner)
            where T : class
        {
            var proxy = DispatchProxy.Create<T, FaultProxy>();
            var faultProxy = (FaultProxy)(object)proxy;

            faultProxy.Inner = inner;
            faultProxy.Injector = this;

            return proxy;
        }

        private object Call(object inner, MethodInfo method, object[] args)
        {
            if (IsActive)
            {
                lock (Calls)
                {
                    Calls.Add((method.Name, args.OfType<string>().ToArray()));
                }
            }

            if (IsActive && method.Name == _hookedMethod)
            {
                _hookedCalls++;

                if (_hookedCalls >= _hookedCall && _hookedCalls < _hookedCall + _hookedTimes)
                {
                    _hook(args);
                }
            }

            if (!IsActive || !ChangePrefixes.Any(prefix => method.Name.StartsWith(prefix)))
            {
                return Invoke(inner, method, args);
            }

            if (HasFailed)
            {
                throw new ProcessEndedException();
            }

            if (_failingMethod != null && method.Name != _failingMethod)
            {
                return Invoke(inner, method, args);
            }

            _calls++;

            if (_calls != _failingCall)
            {
                return Invoke(inner, method, args);
            }

            FailedCall = $"{_moment} {_calls}: {inner.GetType().Name}.{method.Name}";

            if (_moment == FaultMoment.AfterCall)
            {
                Invoke(inner, method, args);
            }

            if (_moment == FaultMoment.DuringCall && FindPartialFile(method.Name, args) is { } partialFile)
            {
                WritePartOfFile(partialFile);
            }

            HasFailed = true;

            throw new ProcessEndedException();
        }

        /// <summary>Return the path of the incomplete file that the real method leaves, or null for a method that copies nothing.</summary>
        private static string FindPartialFile(string method, object[] args)
        {
            return method switch
            {
                nameof(IVersionFiles.WriteText) => (string)args[0] + PartialSuffix,
                nameof(IVersionFiles.Move) => (string)args[1] + PartialSuffix,
                nameof(IVersionFiles.LinkOrCopy) => (string)args[1],
                _ => null
            };
        }

        private static void WritePartOfFile(string destination)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            File.WriteAllText(destination, "part");
        }

        private static object Invoke(object inner, MethodInfo method, object[] args)
        {
            try
            {
                return method.Invoke(inner, args);
            }
            catch (TargetInvocationException e)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                throw;
            }
        }

        public class FaultProxy : DispatchProxy
        {
            public object Inner { get; set; }
            public FaultInjector Injector { get; set; }

            protected override object Invoke(MethodInfo targetMethod, object[] args)
            {
                return Injector.Call(Inner, targetMethod, args);
            }
        }
    }
}
