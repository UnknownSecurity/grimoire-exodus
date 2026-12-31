using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Grimoire.Utils;

// Fake handles only: never changes a real application's scheduling or memory.
internal static class ProcessTunerSmoke
{
    private sealed class Fake : ApplicationProcessTuner.IProcessHandle
    {
        public int Id { get; set; }
        public string Name { get; set; } = "msedgewebview2";
        public long Started { get; set; } = 1;
        public ProcessPriorityClass Priority { get; set; } = ProcessPriorityClass.Normal;
        public double CpuMilliseconds => Id * 10;
        public long WorkingSet => Id * 100;
        internal int Trims;
        public void Trim() { Trims++; }
        public void Dispose() { }
    }
    private static void Check(bool success, string message)
    { if (!success) throw new InvalidOperationException(message); }

    private static int Main()
    {
        try
        {
            var processes = new Dictionary<int, Fake> {
                [1] = new Fake { Id = 1, Name = "Grimoire" },
                [2] = new Fake { Id = 2, Priority = ProcessPriorityClass.BelowNormal },
                [3] = new Fake { Id = 3 }, // An unrelated browser, never supplied by the environment.
                [4] = new Fake { Id = 4, Name = "other-app" },
                [5] = new Fake { Id = 5, Priority = ProcessPriorityClass.High }
            };
            Func<int, ApplicationProcessTuner.IProcessHandle> open = id => processes[id];
            using (var tuner = new ApplicationProcessTuner(1, open))
            {
                tuner.UpdateBoost(new[] { 2, 2, 4, 5, 99 }, 1, true);
                Check(processes[1].Priority == ProcessPriorityClass.AboveNormal, "Owner not boosted");
                Check(processes[2].Priority == ProcessPriorityClass.AboveNormal, "Associated renderer not boosted");
                Check(processes[3].Priority == ProcessPriorityClass.Normal, "Unrelated browser was changed");
                Check(processes[4].Priority == ProcessPriorityClass.Normal, "Unexpected process was changed");
                Check(processes[5].Priority == ProcessPriorityClass.High, "Higher priority was lowered");
                tuner.Trim(new[] { 2, 2, 4, 99 });
                Check(processes[1].Trims == 1 && processes[2].Trims == 1 && processes[4].Trims == 0,
                    "Trim scope, deduplication or partial failure handling failed");
                Check(tuner.ReadSamples(new[] { 2, 2, 4, 99 }).Length == 2, "Metrics scope differs from action scope");
                processes[6] = new Fake { Id = 6, Priority = ProcessPriorityClass.Idle };
                tuner.UpdateBoost(new[] { 2, 6 }, 1, true);
                Check(processes[6].Priority == ProcessPriorityClass.AboveNormal, "New renderer missed active boost");
                processes[1].Priority = ProcessPriorityClass.High; // An external manual change must win.
                tuner.UpdateBoost(Array.Empty<int>(), 2, false);
                Check(processes[1].Priority == ProcessPriorityClass.High, "Restore overwrote a manual change");
                Check(processes[2].Priority == ProcessPriorityClass.BelowNormal && processes[6].Priority == ProcessPriorityClass.Idle,
                    "Original priorities were not restored");
                tuner.UpdateBoost(new[] { 2 }, 1, true);
                Check(processes[2].Priority == ProcessPriorityClass.BelowNormal, "A stale worker restarted boost");
                tuner.UpdateBoost(new[] { 2 }, 3, true);
                processes[2] = new Fake { Id = 2, Started = 2, Priority = ProcessPriorityClass.AboveNormal };
                tuner.UpdateBoost(Array.Empty<int>(), 4, false);
                Check(processes[2].Priority == ProcessPriorityClass.AboveNormal, "PID reuse restored an unrelated process");
                processes[6].Priority = ProcessPriorityClass.Normal;
                tuner.UpdateBoost(new[] { 6 }, 5, true);
            }
            Check(processes[6].Priority == ProcessPriorityClass.Normal, "Dispose failed to restore browser priority");
            using (var tuner = new ApplicationProcessTuner(1, open))
            {
                tuner.Dispose();
                tuner.UpdateBoost(new[] { 6 }, 99, true);
                Check(processes[6].Priority == ProcessPriorityClass.Normal, "Queued boost survived shutdown");
            }
            int opened = 0;
            using (var tuner = new ApplicationProcessTuner(1, id => { opened++; return new Fake { Id = id }; }))
            {
                tuner.ReadSamples(Enumerable.Range(1, 1000));
                Check(opened == ApplicationProcessTuner.MaximumProcesses, "Process ingress was not bounded");
            }
            Console.WriteLine("PASS: associated-process scope, trim, metrics, new renderers, priority restoration, stale requests, PID reuse, shutdown and bounds.");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
