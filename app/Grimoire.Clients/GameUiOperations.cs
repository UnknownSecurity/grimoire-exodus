using Grimoire.Botting;
using Grimoire.Game.Data;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Grimoire.Clients
{
    /// <summary>Captured execution ownership; never resolve a queued call against a newer run.</summary>
    internal static class GameBridgeOperationContext
    {
        private static readonly AsyncLocal<Ownership> ambient = new AsyncLocal<Ownership>();
        internal static CancellationToken ForSession(ClientSession session) =>
            ambient.Value != null && ReferenceEquals(ambient.Value.Session, session) ? ambient.Value.Token : CancellationToken.None;
        internal static IDisposable Push(CancellationToken token, ClientSession session) { return new Scope(token, session); }
        private sealed class Ownership
        {
            internal CancellationToken Token;
            internal ClientSession Session;
        }
        private sealed class Scope : IDisposable
        {
            private readonly Ownership previous;
            private bool disposed;
            internal Scope(CancellationToken token, ClientSession session)
            { previous = ambient.Value; ambient.Value = new Ownership { Token = token, Session = session }; }
            public void Dispose() { if (!disposed) { disposed = true; ambient.Value = previous; } }
        }
    }

    /// <summary>Internal UI reads, pinned to one session and one location/configuration lifetime.</summary>
    internal sealed class GameUiReadOperation : IDisposable
    {
        private readonly ClientSession session;
        private readonly Func<bool> isCurrent;
        private readonly CancellationTokenSource cancellation;
        private readonly CancellationToken token;
        private readonly Configuration configuration;
        private readonly IBotEngine bot;
        private readonly Map map;
        private readonly object sync = new object();
        private bool disposed;

        internal GameUiReadOperation(ClientSession session, Func<bool> isCurrent, CancellationToken caller)
        {
            this.session = session;
            this.isCurrent = isCurrent;
            bot = session.BotEngine;
            configuration = bot?.Configuration;
            map = session.GameState.CurrentMap;
            cancellation = CancellationTokenSource.CreateLinkedTokenSource(session.LifetimeToken, caller);
            token = cancellation.Token;
            if (bot != null) bot.ConfigurationChanged += ConfigurationChanged;
            session.GameState.IdentityChanged += IdentityChanged;
            session.GameState.LoginStateChanged += IdentityChanged;
        }

        private void ConfigurationChanged(Configuration value) { Cancel(); }
        private void IdentityChanged(object sender, EventArgs args) { Cancel(); }
        internal void Cancel() { lock (sync) if (!disposed) cancellation.Cancel(); }

        internal void Guard()
        {
            token.ThrowIfCancellationRequested();
            if (disposed || session.IsDisposed || session.State == ClientSessionState.Faulted
                || session.State == ClientSessionState.Closing || !session.GameState.IsLoggedIn || !isCurrent()
                || !ReferenceEquals(map, session.GameState.CurrentMap)
                || !ReferenceEquals(bot, session.BotEngine) || !ReferenceEquals(configuration, bot?.Configuration))
                throw new OperationCanceledException("The UI read was superseded.", token);
        }

        internal async Task<T> ReadAsync<T>(string function, params string[] arguments)
        {
            Guard();
            T value = await GameBridgeUiAdapter.ReadAsync<T>(session, function, token, arguments);
            Guard();
            return value;
        }

        public void Dispose()
        {
            lock (sync) { if (disposed) return; disposed = true; }
            if (bot != null) bot.ConfigurationChanged -= ConfigurationChanged;
            session.GameState.IdentityChanged -= IdentityChanged;
            session.GameState.LoginStateChanged -= IdentityChanged;
            cancellation.Dispose();
        }
    }

    internal static class GameBridgeUiAdapter
    {
        internal static Task<T> ReadAsync<T>(ClientSession session, string function, CancellationToken cancellation, params string[] arguments)
        {
            cancellation.ThrowIfCancellationRequested();
            if (session.IsDisposed) throw new OperationCanceledException(cancellation);
            NativeRuffleFlashBridge native = session.FlashBridge as NativeRuffleFlashBridge;
            if (native != null) return native.CallAsync<T>(function, cancellation, arguments);
            RuffleFlashBridge ruffle = session.FlashBridge as RuffleFlashBridge;
            if (ruffle != null)
                return ruffle.CallAsync<T>(function, cancellation, true, arguments?.Cast<object>().ToArray());

            // ActiveX keeps its synchronous STA ABI. No COM call is sent to Task.Run.
            if (session.FlashBridge.HostControl.InvokeRequired)
                throw new InvalidOperationException("UI bridge reads must begin on their owning UI thread.");
            using (ClientSessionContext.Push(session))
                return Task.FromResult(session.FlashBridge.CallWithStringArguments<T>(function, arguments));
        }
    }
}
