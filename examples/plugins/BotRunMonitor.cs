using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Grimoire.PluginSdk;

[PluginEntry]
public sealed class BotRunMonitor : PluginBase
{
    public override string Name => "Bot Run Monitor";
    public override string Description => "Command observations, login alerts, suspected stalls and a small session summary.";

    public override async Task RunAsync(CancellationToken token)
    {
        var services = Context.GetServices();
        string setting = await services.Storage.ReadTextAsync("stall-seconds.txt", token);
        int stallSeconds = 120;
        if (setting != null && (!int.TryParse(setting.Trim(), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out stallSeconds) || stallSeconds < 10 || stallSeconds > 3600))
            throw new InvalidOperationException("stall-seconds.txt must contain an integer from 10 to 3600.");

        var clock = Stopwatch.StartNew();
        var monitor = new Monitor();
        TimeSpan nextCheckpoint = TimeSpan.Zero;
        bool? loggedIn = null;
        Context.Log("Monitoring the captured client. A stall alert is a suggestion to review a command.");
        try
        {
            await Context.ObserveBotAsync(async (bot, cancellation) =>
            {
                var game = await services.Game.GetSnapshotAsync(cancellation);
                if (loggedIn != game.IsLoggedIn)
                {
                    Context.Log(game.IsLoggedIn ? "Client is logged in." : "Client is logged out or disconnected.");
                    loggedIn = game.IsLoggedIn;
                }
                string alert = monitor.Sample(bot, clock.Elapsed, TimeSpan.FromSeconds(stallSeconds));
                if (alert != null) Context.Log(alert);
                if (alert != null || clock.Elapsed >= nextCheckpoint)
                {
                    await services.Storage.WriteTextAsync("last-session.txt", monitor.Summary(), cancellation);
                    nextCheckpoint = clock.Elapsed + TimeSpan.FromSeconds(30);
                }
            }, 1000, token);
        }
        finally
        {
            // Storage observes the host lifetime too. The periodic checkpoint survives
            // cancellation; cleanup does not attempt disk writes with a cancelled lifetime.
            Context.Log(monitor.Summary());
        }
    }

    public override async Task TestAsync(CancellationToken token)
    {
        if (!Context.IsTestMode) throw new InvalidOperationException("Use Plugin Studio Test.");
        var services = Context.GetServices();
        var game = await services.Game.GetSnapshotAsync(token);
        if (game.Engine != "Simulated") throw new Exception("Expected simulated game state.");
        await Context.WaitForBotAsync(bot => !bot.IsRunning, TimeSpan.FromSeconds(2), token);

        var monitor = new Monitor();
        var sample = new BotSnapshot { IsRunning = true, CommandCount = 3, CommandIndex = 0 };
        if (monitor.Sample(sample, TimeSpan.Zero, TimeSpan.FromSeconds(10)) == null)
            throw new Exception("Initial running observation was lost.");
        if (monitor.Sample(sample, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10)) == null || monitor.Stalls != 1)
            throw new Exception("Expected one suspected stall.");
        if (monitor.Sample(sample, TimeSpan.FromSeconds(11), TimeSpan.FromSeconds(10)) != null)
            throw new Exception("Repeated stall alerts must be suppressed.");
        sample.CommandIndex = 1;
        monitor.Sample(sample, TimeSpan.FromSeconds(12), TimeSpan.FromSeconds(10));
        if (monitor.CommandChanges != 1) throw new Exception("Command change was lost.");
        sample.IsRunning = false;
        monitor.Sample(sample, TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(10));
        monitor.Sample(sample, TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(10));
        if (monitor.Stalls != 1) throw new Exception("Idle bots cannot stall.");
        sample.IsRunning = true;
        monitor.Sample(sample, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(10));
        monitor.Sample(sample, TimeSpan.FromSeconds(70), TimeSpan.FromSeconds(10));
        if (monitor.Stalls != 2) throw new Exception("A new running interval must rearm stall detection.");

        await services.Storage.WriteTextAsync("monitor-self-test.txt", monitor.Summary(), token);
        if (await services.Storage.ReadTextAsync("monitor-self-test.txt", token) != monitor.Summary())
            throw new Exception("Summary round trip failed.");
        await services.Storage.DeleteAsync("monitor-self-test.txt", token);
        Context.Log("Monitor assertions passed: transitions, command changes, stall suppression, idle state and summary storage.");
    }

    private sealed class Monitor
    {
        private bool seen, running, stalled;
        private int index, count;
        private TimeSpan lastProgress;
        public int Samples { get; private set; }
        public int CommandChanges { get; private set; }
        public int Stalls { get; private set; }

        public string Sample(BotSnapshot bot, TimeSpan elapsed, TimeSpan stallAfter)
        {
            Samples++;
            bool transition = !seen || running != bot.IsRunning;
            bool commandChanged = seen && running && bot.IsRunning
                && (index != bot.CommandIndex || count != bot.CommandCount);
            if (transition || commandChanged)
            {
                if (commandChanged) CommandChanges++;
                lastProgress = elapsed;
                stalled = false;
            }
            seen = true; running = bot.IsRunning; index = bot.CommandIndex; count = bot.CommandCount;
            if (transition) return running ? "Observed bot running." : "Observed bot idle (stopped, paused or completed).";
            if (running && !stalled && elapsed - lastProgress >= stallAfter)
            {
                stalled = true; Stalls++;
                return "Suspected stall: command position is unchanged. Long-running commands may be working normally.";
            }
            return null;
        }

        public string Summary() => string.Format(CultureInfo.InvariantCulture,
            "Samples: {0}\nObserved command changes: {1}\nSuspected stalls: {2}\n", Samples, CommandChanges, Stalls);
    }
}
