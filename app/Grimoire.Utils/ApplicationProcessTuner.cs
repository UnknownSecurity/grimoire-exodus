using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

namespace Grimoire.Utils
{
    // Callers supply IDs obtained from this application's WebView2 environments.
    // Never discovers processes by a system-wide executable-name search.
    internal sealed class ApplicationProcessTuner : IDisposable
    {
        internal interface IProcessHandle : IDisposable
        {
            int Id { get; }
            string Name { get; }
            long Started { get; }
            ProcessPriorityClass Priority { get; set; }
            double CpuMilliseconds { get; }
            long WorkingSet { get; }
            void Trim();
        }

        internal sealed class Sample
        {
            internal int Id;
            internal long Started, WorkingSet;
            internal double CpuMilliseconds;
            internal string Key => Id + ":" + Started;
        }

        private sealed class Lease
        {
            internal long Started;
            internal ProcessPriorityClass Original;
        }

        private readonly object gate = new object();
        private readonly int ownerId;
        private readonly Func<int, IProcessHandle> open;
        private readonly Dictionary<int, Lease> leases = new Dictionary<int, Lease>();
        private long revision;
        private bool disposed;
        internal const int MaximumProcesses = 128;

        internal ApplicationProcessTuner() : this(CurrentId(), id => new NativeProcess(id)) { }
        internal ApplicationProcessTuner(int ownerId, Func<int, IProcessHandle> open)
        {
            this.ownerId = ownerId;
            this.open = open;
        }

        private static int CurrentId() { using (var process = Process.GetCurrentProcess()) return process.Id; }
        private bool Allowed(IProcessHandle process) => process.Id == ownerId
            || string.Equals(process.Name, "msedgewebview2", StringComparison.OrdinalIgnoreCase);
        private IEnumerable<int> Bounded(IEnumerable<int> ids) => new[] { ownerId }.Concat(ids ?? Enumerable.Empty<int>())
            .Where(id => id > 0).Distinct().Take(MaximumProcesses);

        internal void UpdateBoost(IEnumerable<int> ids, long requestRevision, bool enabled)
        {
            lock (gate)
            {
                if (disposed || requestRevision < revision) return;
                revision = requestRevision;
                if (!enabled) { Restore(); return; }
                foreach (int id in Bounded(ids))
                {
                    try
                    {
                        using (var process = open(id))
                        {
                            if (!Allowed(process)) continue;
                            long started = process.Started;
                            Lease existing;
                            if (leases.TryGetValue(id, out existing))
                            {
                                if (existing.Started == started) continue;
                                leases.Remove(id);
                            }
                            if (leases.Count >= MaximumProcesses) break;
                            var original = process.Priority;
                            if (original == ProcessPriorityClass.AboveNormal || original == ProcessPriorityClass.High
                                || original == ProcessPriorityClass.RealTime) continue;
                            process.Priority = ProcessPriorityClass.AboveNormal;
                            leases[id] = new Lease { Started = started, Original = original };
                        }
                    }
                    catch { /* Exited or protected browser processes are best effort. */ }
                }
            }
        }

        private void Restore()
        {
            foreach (var lease in leases)
            {
                try
                {
                    using (var process = open(lease.Key))
                        if (Allowed(process) && process.Started == lease.Value.Started
                            && process.Priority == ProcessPriorityClass.AboveNormal)
                            process.Priority = lease.Value.Original;
                }
                catch { }
            }
            leases.Clear();
        }

        internal void Trim(IEnumerable<int> ids)
        {
            foreach (int id in Bounded(ids))
                try { using (var process = open(id)) if (Allowed(process)) process.Trim(); }
                catch { }
        }

        internal Sample[] ReadSamples(IEnumerable<int> ids)
        {
            var samples = new List<Sample>();
            foreach (int id in Bounded(ids))
                try
                {
                    using (var process = open(id))
                        if (Allowed(process)) samples.Add(new Sample { Id = id, Started = process.Started,
                            CpuMilliseconds = process.CpuMilliseconds, WorkingSet = process.WorkingSet });
                }
                catch { }
            return samples.ToArray();
        }

        public void Dispose()
        {
            lock (gate) { if (disposed) return; disposed = true; Restore(); }
        }

        private sealed class NativeProcess : IProcessHandle
        {
            private readonly Process process;
            internal NativeProcess(int id) { process = Process.GetProcessById(id); }
            public int Id => process.Id;
            public string Name => process.ProcessName;
            public long Started => process.StartTime.ToUniversalTime().Ticks;
            public ProcessPriorityClass Priority { get => process.PriorityClass; set => process.PriorityClass = value; }
            public double CpuMilliseconds => process.TotalProcessorTime.TotalMilliseconds;
            public long WorkingSet => process.WorkingSet64;
            public void Trim() { SetProcessWorkingSetSize(process.Handle, new IntPtr(-1), new IntPtr(-1)); }
            public void Dispose() { process.Dispose(); }
            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr minimum, IntPtr maximum);
        }
    }
}
