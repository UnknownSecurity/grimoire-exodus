using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Grimoire.PluginSdk
{
    /// <summary>Composable observation helpers. These never request bot lifecycle changes.</summary>
    public static class PluginAutomation
    {
        public static IPluginServices GetServices(this IPluginContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            return context as IPluginServices
                ?? throw new NotSupportedException("This plugin requires SDK 1.1 services.");
        }

        /// <summary>Polls immediately, then at a bounded interval until a predicate matches or time expires.</summary>
        public static async Task<BotSnapshot> WaitForBotAsync(this IPluginContext context,
            Func<BotSnapshot, bool> predicate, TimeSpan timeout, CancellationToken cancellationToken,
            int pollMilliseconds = 250)
            => await WaitForAsync(context, token => context.Bot.GetSnapshotAsync(), predicate,
                timeout, cancellationToken, pollMilliseconds).ConfigureAwait(false);

        /// <summary>Waits on cached game state. For example, wait for readiness and login before requesting StartAsync.</summary>
        public static Task<GameSnapshot> WaitForGameAsync(this IPluginContext context,
            Func<GameSnapshot, bool> predicate, TimeSpan timeout, CancellationToken cancellationToken,
            int pollMilliseconds = 250)
        {
            var game = context.GetServices().Game;
            return WaitForAsync(context, game.GetSnapshotAsync, predicate, timeout, cancellationToken, pollMilliseconds);
        }

        private static async Task<T> WaitForAsync<T>(IPluginContext context, Func<CancellationToken, Task<T>> read,
            Func<T, bool> predicate, TimeSpan timeout, CancellationToken cancellationToken, int pollMilliseconds)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            if (predicate == null) throw new ArgumentNullException(nameof(predicate));
            ValidateInterval(pollMilliseconds);
            if (timeout <= TimeSpan.Zero || timeout.TotalMilliseconds > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(timeout));
            using (var lifetime = Link(context, cancellationToken))
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token))
            {
                deadline.CancelAfter(timeout);
                var elapsed = Stopwatch.StartNew();
                try
                {
                    while (true)
                    {
                        deadline.Token.ThrowIfCancellationRequested();
                        var snapshot = await AwaitCancellation(read(deadline.Token), deadline.Token).ConfigureAwait(false);
                        deadline.Token.ThrowIfCancellationRequested();
                        if (elapsed.Elapsed >= timeout) throw new TimeoutException("The snapshot condition was not observed before the timeout.");
                        if (predicate(snapshot)) return snapshot;
                        await AwaitCancellation(context.DelayAsync(pollMilliseconds, deadline.Token), deadline.Token).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) when (!lifetime.IsCancellationRequested && deadline.IsCancellationRequested)
                { throw new TimeoutException("The snapshot condition was not observed before the timeout."); }
            }
        }

        /// <summary>Delivers sequential samples with no queue. Slow callbacks reduce sampling frequency.</summary>
        public static async Task ObserveBotAsync(this IPluginContext context,
            Func<BotSnapshot, CancellationToken, Task> observer, int pollMilliseconds,
            CancellationToken cancellationToken)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            if (observer == null) throw new ArgumentNullException(nameof(observer));
            ValidateInterval(pollMilliseconds);
            using (var linked = Link(context, cancellationToken))
            {
                while (true)
                {
                    linked.Token.ThrowIfCancellationRequested();
                    var snapshot = await AwaitCancellation(context.Bot.GetSnapshotAsync(), linked.Token).ConfigureAwait(false);
                    linked.Token.ThrowIfCancellationRequested();
                    await observer(snapshot, linked.Token).ConfigureAwait(false);
                    await AwaitCancellation(context.DelayAsync(pollMilliseconds, linked.Token), linked.Token).ConfigureAwait(false);
                }
            }
        }

        private static void ValidateInterval(int milliseconds)
        {
            if (milliseconds < 100 || milliseconds > 60000)
                throw new ArgumentOutOfRangeException(nameof(milliseconds), "Poll between 100 and 60,000 milliseconds.");
        }

        private static CancellationTokenSource Link(IPluginContext context, CancellationToken token)
            => CancellationTokenSource.CreateLinkedTokenSource(token,
                (context as IPluginServices)?.LifetimeToken ?? CancellationToken.None);

        private static async Task<T> AwaitCancellation<T>(Task<T> task, CancellationToken token)
        {
            await AwaitCancellation((Task)task, token).ConfigureAwait(false);
            return await task.ConfigureAwait(false);
        }

        private static async Task AwaitCancellation(Task task, CancellationToken token)
        {
            // Old IBotService implementations have no cancellation parameter. A hung read must
            // not prevent a wait timing out. Observe a late fault if cancellation wins.
            using (var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                var interrupted = Task.Delay(Timeout.Infinite, cancellation.Token);
                if (await Task.WhenAny(task, interrupted).ConfigureAwait(false) != task)
                {
                    _ = task.ContinueWith(completed => { var ignored = completed.Exception; },
                        CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                    token.ThrowIfCancellationRequested();
                }
                cancellation.Cancel();
                await task.ConfigureAwait(false);
            }
        }
    }
}
