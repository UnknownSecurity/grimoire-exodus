using System;
using System.Linq;
using System.Threading;
using Grimoire.Botting;
using Grimoire.Game;
using Grimoire.Networking;
using Grimoire.Tools;

namespace Grimoire.Clients
{
    /// <summary>
    /// Owns the lifetime and Flash boundary for one client. More session-owned
    /// services are added behind this boundary as the legacy static APIs are
    /// migrated.
    /// </summary>
    public sealed class ClientSession : IDisposable
    {
        private readonly CancellationTokenSource lifetimeCancellation;
        private bool disposed;
        private int loadProgress;
        private int latestPingLatency = int.MinValue;
        private int frameRateRequestGeneration;
        private PerformanceCaptureController performanceController;
        private ClientSessionState state;
        private string displayName;
        private string assignedAccountId;
        private string assignedAccountUsername;

        public ClientSession(string displayName, IFlashBridge flashBridge, IBotEngine botEngine = null)
        {
            if (string.IsNullOrWhiteSpace(displayName))
                throw new ArgumentException("A client display name is required.", nameof(displayName));
            if (flashBridge == null)
                throw new ArgumentNullException(nameof(flashBridge));

            Id = Guid.NewGuid();
            DefaultDisplayName = displayName;
            this.displayName = displayName;
            FlashBridge = flashBridge;
            BotEngine = botEngine;
            lifetimeCancellation = new CancellationTokenSource();
            GameState = new GameSessionState();
            OptionState = new ClientOptionState();
            Performance = new Grimoire.Utils.PerformanceCapture();
            HotState = new HotStateCoordinator(this);
            BotDocument = new BotDocumentState();
            LoginState = new ClientLoginState(lifetimeCancellation.Token);
            PacketSpammer = new Spammer(this);
            state = ClientSessionState.Created;
            FlashBridge.SwfLoadProgress += FlashBridge_SwfLoadProgress;
            IGameReadyBridge readiness = FlashBridge as IGameReadyBridge;
            if (readiness != null)
                readiness.GameReady += FlashBridge_GameReady;
            GameState.IdentityChanged += GameState_IdentityChanged;
            GameState.LoginStateChanged += GameState_LoginStateChanged;

            ActiveXFlashBridge activeXBridge = flashBridge as ActiveXFlashBridge;
            activeXBridge?.BindSession(this);
            RuffleFlashBridge ruffleBridge = flashBridge as RuffleFlashBridge;
            ruffleBridge?.BindSession(this);
            (flashBridge as NativeRuffleFlashBridge)?.BindSession(this);
            Bot bot = botEngine as Bot;
            bot?.BindSession(this);
            if (BotEngine != null)
                BotEngine.ConfigurationChanged += BotEngine_ConfigurationChanged;
            using (ClientSessionContext.Push(this))
                GameState.Initialize();
        }

        public Guid Id { get; }

        public string DefaultDisplayName { get; }

        public string DisplayName => displayName;

        public IFlashBridge FlashBridge { get; }
        internal HotStateCoordinator HotState { get; }

        public IBotEngine BotEngine { get; }

        public GameSessionState GameState { get; }

        public ClientOptionState OptionState { get; }

        public BotDocumentState BotDocument { get; }

        public ClientLoginState LoginState { get; }

        internal string AssignedAccountId => assignedAccountId;

        public Spammer PacketSpammer { get; }

        public Proxy PacketDispatcher { get; private set; }

        public CancellationToken LifetimeToken => lifetimeCancellation.Token;

        public int LoadProgress => loadProgress;

        public GameBridgeStatus BootstrapStatus { get; private set; }

        public Grimoire.Utils.PerformanceCapture Performance { get; }

        public int? LatestPingLatency
        {
            get
            {
                int value = Volatile.Read(ref latestPingLatency);
                return value == int.MinValue ? (int?)null : value;
            }
        }

        public ClientSessionState State => state;

        public bool IsReady => state == ClientSessionState.Ready || state == ClientSessionState.Running;

        public bool IsDisposed => disposed;

        public event EventHandler StateChanged;

        public event EventHandler LoadProgressChanged;

        public event EventHandler IdentityChanged;

        public void AssignAccount(string accountId, string username)
        {
            ThrowIfDisposed();
            string normalizedId = NormalizeAccountValue(accountId);
            string normalizedUsername = NormalizeAccountValue(username);
            if (normalizedId == null && normalizedUsername == null)
                throw new ArgumentException("An account identifier or username is required.");

            if (string.Equals(assignedAccountId, normalizedId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(assignedAccountUsername, normalizedUsername, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            assignedAccountId = normalizedId;
            assignedAccountUsername = normalizedUsername;
            IdentityChanged?.Invoke(this, EventArgs.Empty);
        }

        public void ReleaseAssignedAccount()
        {
            ThrowIfDisposed();
            if (assignedAccountId == null && assignedAccountUsername == null)
                return;

            assignedAccountId = null;
            assignedAccountUsername = null;
            IdentityChanged?.Invoke(this, EventArgs.Empty);
        }

        public bool IsAssignedToAccount(string accountId, string username)
        {
            string normalizedId = NormalizeAccountValue(accountId);
            string normalizedUsername = NormalizeAccountValue(username);
            if (normalizedId != null
                && assignedAccountId != null
                && string.Equals(assignedAccountId, normalizedId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (normalizedUsername == null)
                return false;
            if (assignedAccountUsername != null
                && string.Equals(assignedAccountUsername, normalizedUsername, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return GameState.IsLoggedIn
                && !string.IsNullOrWhiteSpace(GameState.Username)
                && string.Equals(GameState.Username.Trim(), normalizedUsername, StringComparison.OrdinalIgnoreCase);
        }

        private void GameState_IdentityChanged(object sender, EventArgs e)
        {
            string nextDisplayName = DefaultDisplayName;
            if (GameState.IsLoggedIn && !string.IsNullOrWhiteSpace(GameState.Username))
                nextDisplayName = GameState.Username.Trim();
            if (displayNameOverride != null) nextDisplayName = displayNameOverride;

            if (string.Equals(displayName, nextDisplayName, StringComparison.Ordinal))
                return;

            displayName = nextDisplayName;
            IdentityChanged?.Invoke(this, EventArgs.Empty);
        }

        private string displayNameOverride;
        internal void Rename(string name)
        {
            ThrowIfDisposed();
            name = (name ?? string.Empty).Trim();
            if (name.Length == 0 || name.Length > 60 || name.Any(char.IsControl))
                throw new ArgumentException("Choose a client name of 1–60 printable characters.");
            displayNameOverride = name;
            GameState_IdentityChanged(this, EventArgs.Empty);
        }

        private void GameState_LoginStateChanged(object sender, EventArgs e)
        {
            HotState.Invalidate();
            TryArmPerformanceCapture();
            if (GameState.IsLoggedIn) OptionsManager.ReapplyAfterReload(this);
            if (GameState.IsLoggedIn || (assignedAccountId == null && assignedAccountUsername == null))
                return;

            assignedAccountId = null;
            assignedAccountUsername = null;
            IdentityChanged?.Invoke(this, EventArgs.Empty);
        }

        private static string NormalizeAccountValue(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        private void BotEngine_ConfigurationChanged(Configuration configuration)
        {
            HotState.Invalidate();
            if (configuration != null)
                BotDocument.UpdateRuntimeConfiguration(configuration);
        }

        internal void AttachPacketDispatcher(Proxy packetDispatcher)
        {
            if (packetDispatcher == null)
                throw new ArgumentNullException(nameof(packetDispatcher));
            ThrowIfDisposed();
            if (PacketDispatcher != null && !ReferenceEquals(PacketDispatcher, packetDispatcher))
                throw new InvalidOperationException("A client session already owns a packet dispatcher.");
            PacketDispatcher = packetDispatcher;
        }

        internal void ReportPingLatency(int? latency)
        {
            Volatile.Write(ref latestPingLatency, latency ?? int.MinValue);
        }

        // Recover connection state when the login packet arrived before native
        // handlers were ready, or its notification was missed. Unknown/failed reads
        // must not turn a connected session into a synthetic logout.
        internal bool TrySynchronizeConnectionState()
        {
            if (disposed || !IsReady) return false;
            try
            {
                using (ClientSessionContext.Push(this))
                {
                    string value = FlashBridge.CallWithStringArguments<string>("IsLoggedIn", new string[0]);
                    bool connected;
                    if (!bool.TryParse((value ?? string.Empty).Trim().Trim('"'), out connected)) return false;
                    GameState.IsLoggedIn = connected;
                    return true;
                }
            }
            catch { return false; }
        }

        public void MarkInitializing()
        {
            SetState(ClientSessionState.Initializing);
        }

        public void MarkRunning()
        {
            ThrowIfDisposed();
            if (!IsReady)
                throw new InvalidOperationException("The client cannot run before its SWF is ready.");
            SetState(ClientSessionState.Running);
        }

        public void MarkFaulted()
        {
            SetState(ClientSessionState.Faulted);
        }

        internal void MarkNotificationTransportFaulted()
        {
            if (disposed) return;
            try { SetState(ClientSessionState.Faulted); }
            finally
            {
                try { GameState.IsLoggedIn = false; }
                finally { if (!lifetimeCancellation.IsCancellationRequested) lifetimeCancellation.Cancel(false); }
            }
        }

        private void FlashBridge_SwfLoadProgress(int progress)
        {
            int normalized = Math.Max(0, Math.Min(100, progress));
            if (loadProgress != normalized)
            {
                loadProgress = normalized;
                LoadProgressChanged?.Invoke(this, EventArgs.Empty);
            }

            if (normalized >= 100 && !(FlashBridge is IGameReadyBridge)
                && (state == ClientSessionState.Created || state == ClientSessionState.Initializing))
            {
                SetState(ClientSessionState.Ready);
            }
        }

        private void FlashBridge_GameReady(GameBridgeStatus status)
        {
            if (disposed || status == null || state != ClientSessionState.Initializing)
                return;
            BootstrapStatus = status;
            OptionState.EffectiveFramesPerSecond = status.FrameRate;
            using (ClientSessionContext.Push(this))
                SetState(ClientSessionState.Ready);
            OptionsManager.ReapplyAfterReload(this);
            TryArmPerformanceCapture();
        }

        internal void TryArmPerformanceCapture()
        {
            if (!disposed && performanceController == null) performanceController = PerformanceCaptureController.TryArm(this);
        }

        internal bool TrySetFrameRate(int requested, bool managedByPolicy)
        {
            if (disposed || !IsReady || requested < 1 || requested > 1000)
                return false;
            int generation = Interlocked.Increment(ref frameRateRequestGeneration);
            if (!(FlashBridge is IGameReadyBridge))
            {
                // Preserve legacy third-party bridge command behavior without
                // claiming an effective rate that cannot be acknowledged.
                FlashBridge.Call<object>("SetFPS", requested);
                return false;
            }
            GameBridgeStatus status;
            string response = FlashBridge.Call<string>("SetFrameRate", requested);
            if (disposed || !IsReady || generation != Volatile.Read(ref frameRateRequestGeneration))
                return false;
            if (!GameBridgeStatus.TryParse(response, out status)
                || status.IsRuffle != (FlashBridge.Engine == GameEngineKind.Ruffle)
                || (status.IsRuffle && !status.ByteLoaded))
            {
                OptionState.LastAppliedFramesPerSecond = -1;
                OptionState.EffectiveFramesPerSecond = null;
                return false;
            }
            OptionState.EffectiveFramesPerSecond = status.FrameRate;
            if (Math.Abs(status.FrameRate - requested) > 0.01)
            {
                OptionState.LastAppliedFramesPerSecond = -1;
                return false;
            }
            OptionState.LastAppliedFramesPerSecond = requested;
            OptionState.FrameRateManagedByPerformancePolicy = managedByPolicy;
            return true;
        }

        private void SetState(ClientSessionState value)
        {
            ThrowIfDisposed();
            if (state == value)
                return;

            state = value;
            HotState.Invalidate();
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        private void ThrowIfDisposed()
        {
            if (disposed)
                throw new ObjectDisposedException(nameof(ClientSession));
        }

        public void Dispose()
        {
            if (disposed)
                return;

            if (state != ClientSessionState.Closing)
            {
                state = ClientSessionState.Closing;
                StateChanged?.Invoke(this, EventArgs.Empty);
            }

            disposed = true;
            HotState.Invalidate();
            performanceController?.Dispose();
            if (!lifetimeCancellation.IsCancellationRequested)
                lifetimeCancellation.Cancel();

            FlashBridge.SwfLoadProgress -= FlashBridge_SwfLoadProgress;
            IGameReadyBridge readiness = FlashBridge as IGameReadyBridge;
            if (readiness != null)
                readiness.GameReady -= FlashBridge_GameReady;
            GameState.IdentityChanged -= GameState_IdentityChanged;
            GameState.LoginStateChanged -= GameState_LoginStateChanged;
            if (BotEngine != null)
                BotEngine.ConfigurationChanged -= BotEngine_ConfigurationChanged;
            LoginState.Dispose();
            PacketSpammer.Dispose();
            OptionState.Dispose();
            PacketDispatcher?.Dispose();
            PacketDispatcher = null;
            FlashBridge.Dispose();
            lifetimeCancellation.Dispose();
            state = ClientSessionState.Disposed;
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
