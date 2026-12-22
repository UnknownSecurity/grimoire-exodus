using Grimoire.Utils;
using System;

namespace Grimoire.Clients
{
    /// <summary>Per-client cooperative turns and acknowledged, reversible idle caps.</summary>
    internal sealed class RuffleBackgroundPolicy
    {
        internal const int ForegroundCallbacks = 32;
        internal const int ForegroundMilliseconds = 8;
        internal const int BackgroundCallbacks = 8;
        internal const int BackgroundMilliseconds = 2;
        internal bool IsForeground { get; set; } = true;
        internal int MaximumCallbacks => IsForeground ? ForegroundCallbacks : BackgroundCallbacks;
        internal int MaximumMilliseconds => IsForeground ? ForegroundMilliseconds : BackgroundMilliseconds;
        private int? restoreRate;
        private int revision;
        private int applying;

        internal bool ApplyFrameRate(ClientSession session, AppPreferenceSnapshot preferences, bool isActive, bool realtimeWork)
        {
            int currentRevision = ++revision;
            if (session.IsDisposed || !session.IsReady) return true;
            var options = session.OptionState;
            bool ownsRate = options.FrameRateManagedByPerformancePolicy || applying != 0;
            // A bot/explicit command owns its rate. Only undo a cap we still own.
            if (realtimeWork && !ownsRate) { restoreRate = null; return true; }
            bool throttle = !isActive && !realtimeWork && preferences.ThrottleInactiveClients;
            bool activePreset = isActive && !realtimeWork && !options.UseCustomFrameRate && preferences.UseActiveClientFrameRate;
            bool managed = throttle || activePreset;
            if (!managed && !ownsRate) { restoreRate = null; return true; }

            if (!ownsRate && (!restoreRate.HasValue || options.LastAppliedFramesPerSecond >= 0))
            {
                double actual = options.EffectiveFramesPerSecond ?? session.BootstrapStatus?.FrameRate ?? 24;
                // The legacy cap command accepts integers. Leave a fractional
                // baseline alone unless an explicit integer cap owns restoration.
                if (!options.UseCustomFrameRate && Math.Abs(actual - Math.Round(actual)) > 0.01) return true;
                restoreRate = Clamp((int)Math.Round(actual), 1, 1000);
            }
            int desired = options.UseCustomFrameRate ? options.DesiredFramesPerSecond
                : activePreset ? Clamp(preferences.ActiveClientFramesPerSecond, 1, 240) : restoreRate ?? 24;
            int effective = throttle ? Math.Min(desired, Clamp(preferences.InactiveClientFramesPerSecond, 1, 60)) : desired;
            if (applying == 0 && options.LastAppliedFramesPerSecond == effective && options.EffectiveFramesPerSecond == effective)
            {
                options.FrameRateManagedByPerformancePolicy = managed;
                if (!managed) restoreRate = null;
                return true;
            }
            bool applied;
            applying++;
            try { applied = session.TrySetFrameRate(effective, managed); }
            finally { applying--; }
            if (applied && currentRevision == revision && !managed) restoreRate = null;
            return applied;
        }

        private static int Clamp(int value, int minimum, int maximum) => Math.Max(minimum, Math.Min(maximum, value));
    }
}
