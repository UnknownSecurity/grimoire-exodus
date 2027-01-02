using AxShockwaveFlashObjects;
using Grimoire.Networking;
using Grimoire.Tools;
using Grimoire.Utils;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Grimoire.Clients
{
    /// <summary>A session-owned, native child-window adapter for the legacy synchronous bridge.</summary>
    public sealed class NativeRuffleFlashBridge : IFlashBridge, IGameReadyBridge
    {
        private readonly Panel surface = new Panel { BackColor = System.Drawing.Color.Black, Dock = DockStyle.Fill };
        private readonly object lifetime = new object();
        private readonly object notifications = new object();
        private readonly Queue<Notification> queue = new Queue<Notification>();
        private readonly NativeRuffleLibrary library;
        private readonly NativeRuffleLibrary.Ready readyCallback;
        private readonly NativeRuffleLibrary.ExternalCall externalCallback;
        private readonly RuffleQualityPreference quality;
        private ClientSession session;
        private IntPtr engine;
        private string movieDirectory;
        private volatile bool disposed;
        private volatile bool faulted;
        private bool drainScheduled;
        private int queuedCharacters;
        private Task startup;
        private Task shutdown = Task.CompletedTask;
        public GameEngineKind Engine => GameEngineKind.Ruffle;
        public AxShockwaveFlash Control => null;
        public Control HostControl => surface;
        public bool IsGameReady { get; private set; }
        public Task ShutdownCompletion => shutdown;
        public event Action<int> SwfLoadProgress;
        public event Action<GameBridgeStatus> GameReady;
        public event FlashBridgeCallHandler FlashCall;
        public event FlashBridgeErrorHandler FlashError;

        public NativeRuffleFlashBridge(RuffleQualityPreference quality = RuffleQualityPreference.Automatic)
        {
            library = NativeRuffleLibrary.Get();
            this.quality = quality;
            readyCallback = OnNativeReady;
            externalCallback = OnExternalCall;
            surface.Resize += delegate { Resize(); };
            surface.VisibleChanged += delegate { UpdateVisibility(); };
        }

        internal void BindSession(ClientSession value)
        {
            if (session != null && !ReferenceEquals(value, session)) throw new InvalidOperationException("A native runtime cannot move between sessions.");
            session = value ?? throw new ArgumentNullException(nameof(value));
        }

        public void LoadMovie(byte[] swf)
        {
            if (swf == null || swf.Length == 0) throw new ArgumentException("The client SWF is empty.");
            if (surface.InvokeRequired) throw new InvalidOperationException("Load the native runtime on its owning UI thread.");
            if (startup != null) throw new InvalidOperationException("This runtime has already loaded a movie. Create a new session to reload it.");
            IntPtr parent = surface.Handle;
            uint width = (uint)Math.Max(1, surface.ClientSize.Width), height = (uint)Math.Max(1, surface.ClientSize.Height);
            movieDirectory = Path.Combine(AppPaths.DataDirectory, "Native Ruffle", "movies", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(movieDirectory);
            string movie = Path.Combine(movieDirectory, "client.swf");
            File.WriteAllBytes(movie, swf);
            startup = Task.Run(() =>
            {
                try
                {
                    using (var data = new NativeRuffleLibrary.Utf8(Path.Combine(AppPaths.DataDirectory, "Native Ruffle")))
                    using (var file = new NativeRuffleLibrary.Utf8(movie))
                    using (var origin = new NativeRuffleLibrary.Utf8("https://game.aq.com/game/"))
                    using (var spoof = new NativeRuffleLibrary.Utf8("https://game.aq.com/game/grimoire-exodus.swf"))
                    {
                        IntPtr created = library.Start((ulong)parent.ToInt64(), data.Pointer, file.Pointer, origin.Pointer, spoof.Pointer, width, height, readyCallback, externalCallback, UIntPtr.Zero);
                        if (created == IntPtr.Zero) throw new InvalidOperationException("Native Ruffle could not initialize its rendering window. Check GPU and runtime compatibility.");
                        lock (lifetime)
                        {
                            if (disposed) { library.Shutdown(created); return; }
                            engine = created;
                            library.SetTheme?.Invoke(engine, Grimoire.UI.Root.LightMode ? (byte)1 : (byte)0);
                            using (var value = new NativeRuffleLibrary.Utf8(QualityName())) library.SetQuality(engine, value.Pointer);
                        }
                        Post(() => { Resize(); UpdateVisibility(); });
                    }
                }
                catch (Exception exception) { Fail(exception, "initialize"); }
            });
        }

        private string QualityName()
        {
            switch (quality)
            {
                case RuffleQualityPreference.Low: return "low";
                case RuffleQualityPreference.Medium: return "medium";
                case RuffleQualityPreference.Best: return "best";
                default: return "high";
            }
        }

        private void Resize()
        {
            lock (lifetime) if (!disposed && engine != IntPtr.Zero)
                library.Resize(engine, (uint)Math.Max(1, surface.ClientSize.Width), (uint)Math.Max(1, surface.ClientSize.Height));
        }

        private void UpdateVisibility()
        {
            lock (lifetime) if (engine != IntPtr.Zero && !disposed)
                library.SetMinimized(engine, surface.Visible ? (byte)0 : (byte)1);
        }

        private void OnNativeReady(UIntPtr context, ulong window) { Post(Resize); }

        private IntPtr OnExternalCall(UIntPtr context, IntPtr name, IntPtr arguments, byte needsReturn)
        {
            try
            {
                if (disposed || faulted) return IntPtr.Zero;
                string function = NativeRuffleLibrary.ReadUtf8(name);
                string json = NativeRuffleLibrary.ReadUtf8(arguments);
                JArray values = JArray.Parse(json ?? "[]");
                if (function == "modifyServers")
                {
                    using (ClientSessionContext.Push(session))
                    using (var result = new NativeRuffleLibrary.Utf8(Flash.ModifyServerList(values.Count == 0 ? string.Empty : values[0].ToString())))
                        // Rust takes ownership and frees this pointer with its own allocator.
                        return library.Allocate(result.Pointer, (UIntPtr)result.Length);
                }
                if (needsReturn != 0) throw new InvalidOperationException("Unsupported synchronous native callback.");
                lock (notifications)
                {
                    if (queue.Count >= 4096 || queuedCharacters + json.Length > 4 * 1024 * 1024)
                        throw new InvalidOperationException("The native callback queue exceeded its bounded capacity.");
                    queue.Enqueue(new Notification { Function = function, Arguments = values, Characters = json.Length });
                    queuedCharacters += json.Length;
                    if (drainScheduled) return IntPtr.Zero;
                    drainScheduled = true;
                }
                Post(Drain);
            }
            catch (Exception exception) { Fail(exception, "native callback"); }
            return IntPtr.Zero;
        }

        private void Drain()
        {
            Stopwatch slice = Stopwatch.StartNew();
            for (int count = 0; count < 32 && slice.ElapsedMilliseconds < 6; count++)
            {
                Notification value;
                lock (notifications)
                {
                    if (disposed || faulted || queue.Count == 0) { drainScheduled = false; return; }
                    value = queue.Dequeue(); queuedCharacters -= value.Characters;
                }
                using (ClientSessionContext.Push(session))
                {
                    try
                    {
                        session?.HotState.Invalidate();
                        string first = value.Arguments.Count == 0 ? string.Empty : value.Arguments[0].ToString();
                        if (value.Function == "progress")
                        {
                            if (int.TryParse(first, out int progress)) { SwfLoadProgress?.Invoke(progress); Flash.NotifySwfLoadProgress(progress); }
                        }
                        else if (value.Function == "gameReady")
                        {
                            if (!GameBridgeStatus.TryParse(first, out GameBridgeStatus status) || !status.IsRuffle || !status.ByteLoaded)
                                throw new InvalidOperationException("Native Ruffle did not acknowledge the expected game bridge protocol.");
                            if (!IsGameReady) { IsGameReady = true; GameReady?.Invoke(status); }
                        }
                        else if (value.Function == "performanceStats") session?.Performance.AcceptProbe(first);
                        else if (value.Function == "loadError") throw new InvalidOperationException("The native runtime could not load the game.");
                        else if (value.Function == "runtimeError") throw new NativeRuntimeStoppedException();
                        else
                        {
                            object[] args = value.Arguments.Select(a => a.ToObject<object>()).ToArray();
                            FlashCall?.Invoke(null, value.Function, args);
                            Flash.NotifyFlashCall(null, value.Function, args);
                            Proxy.Instance?.LogPackets(value.Function, first);
                        }
                    }
                    catch (Exception exception) { Fail(exception, value.Function); }
                }
            }
            Post(Drain);
        }

        private JToken Invoke(string function, params object[] args)
        {
            CancellationToken cancellation = GameBridgeOperationContext.ForSession(session);
            cancellation.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(function) || function.Length > 256) throw new ArgumentException("Invalid game callback.");
            string json = JsonConvert.SerializeObject(args ?? new object[0]);
            if (json.Length > 1024 * 1024) throw new ArgumentException("Game callback arguments exceeded their limit.");
            PerformanceStamp stamp = session?.Performance.CallStamp(function) ?? default(PerformanceStamp);
            try
            {
                using (var name = new NativeRuffleLibrary.Utf8(function))
                using (var arguments = new NativeRuffleLibrary.Utf8(json))
                lock (lifetime)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (disposed) throw new ObjectDisposedException(nameof(NativeRuffleFlashBridge));
                    if (session != null && (session.IsDisposed || session.LifetimeToken.IsCancellationRequested)) throw new OperationCanceledException();
                    if (faulted) throw new InvalidOperationException("The native game runtime is faulted.");
                    if (engine == IntPtr.Zero) return null;
                    if (!HotStateCoordinator.IsScalarRead(function, args)) session?.HotState.Invalidate();
                    IntPtr result = library.Call(engine, name.Pointer, arguments.Pointer, 2000, out uint status);
                    if (status == 3 || library.State(engine) >= 2)
                    {
                        if (result != IntPtr.Zero) library.Free(result);
                        throw new NativeRuntimeStoppedException();
                    }
                    if (result == IntPtr.Zero)
                    {
                        if (status == 1 || status == 2)
                        {
                            var timeout = new TimeoutException(status == 1
                                ? "The game is busy; this callback expired before it started."
                                : "The game callback is still executing; its result is unknown. The operation was not retried.");
                            // Cancel only the captured run. A delayed call must never stop a newer bot.
                            (session?.BotEngine as Grimoire.Botting.Bot)?.CancelForBridgeFailure(cancellation, timeout);
                            throw timeout;
                        }
                        throw new InvalidOperationException("The native game callback could not be accepted.");
                    }
                    try { cancellation.ThrowIfCancellationRequested(); return JToken.Parse(NativeRuffleLibrary.ReadUtf8(result)); }
                    finally { library.Free(result); }
                }
            }
            finally { session?.Performance.Duration(PerformanceMetric.BridgeRoundTripMs, stamp); }
        }

        public T Call<T>(string function, params object[] args)
        {
            object result = Call(function, typeof(T), args);
            return result == null ? default(T) : (T)result;
        }

        public object Call(string function, Type resultType, params object[] args)
        {
            if (resultType == null) throw new ArgumentNullException(nameof(resultType));
            try { return FlashBridgeValueConverter.Direct(Invoke(function, args), resultType); }
            catch (OperationCanceledException) { return null; }
            catch (Exception exception) { ReportCallError(exception, function); return null; }
        }

        public T CallWithStringArguments<T>(string function, params string[] args)
        {
            try
            {
                object result = FlashBridgeValueConverter.Serialized(Invoke(function, args?.Cast<object>().ToArray()), typeof(T));
                return result == null ? default(T) : (T)result;
            }
            catch (OperationCanceledException) { return default(T); }
            catch (Exception exception) { ReportCallError(exception, function); return default(T); }
        }

        public Task<T> CallAsync<T>(string function, CancellationToken token, params string[] args)
        {
            return Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                using (GameBridgeOperationContext.Push(token, session))
                {
                    T value = CallWithStringArguments<T>(function, args);
                    token.ThrowIfCancellationRequested(); return value;
                }
            }, token);
        }
        public string CallString(string function, params object[] args) => Call<string>(function, args);
        public void RequestMemoryCleanup()
        {
            lock (lifetime) if (!disposed && !faulted && engine != IntPtr.Zero) library.FreeMemory(engine, 1);
        }

        public void ApplyTheme(bool light)
        {
            lock (lifetime) if (!disposed && !faulted && engine != IntPtr.Zero)
                library.SetTheme?.Invoke(engine, light ? (byte)1 : (byte)0);
        }
        public string CallGameFunction(string path, params object[] args) => args == null || args.Length == 0
            ? CallWithStringArguments<string>("callGameFunction0", path)
            : Call<string>("callGameFunction", new object[] { path }.Concat(args).ToArray());
        public string GetGameObject(string path) => CallWithStringArguments<string>("getGameObject", path);
        public string GetGameObjectStatic(string path) => CallWithStringArguments<string>("getGameObjectS", path);
        public T GetGameObject<T>(string path, T defaultValue = default(T))
        { try { return JsonConvert.DeserializeObject<T>(GetGameObject(path)); } catch { return defaultValue; } }
        public void SetGameObject(string path, object value) => Call<object>("setGameObject", path, value);

        private void Post(Action action)
        {
            if (disposed || surface.IsDisposed || !surface.IsHandleCreated) return;
            try { surface.BeginInvoke(new Action(() => { if (!disposed && !surface.IsDisposed) action(); })); }
            catch (InvalidOperationException) { }
        }

        private void ReportCallError(Exception exception, string function)
        {
            if (exception is NativeRuntimeStoppedException) { Fail(exception, "runtime stopped"); return; }
            // Loading a room can delay the native event loop. A deadline is not an
            // initialization failure; the queued call is cancelled and the session can recover.
            if (exception is TimeoutException) session?.HotState.Invalidate();
            Post(() => FlashError?.Invoke(null, exception, function, new object[0]));
        }

        private void Fail(Exception exception, string function)
        {
            lock (notifications) { if (faulted || disposed) return; faulted = true; }
            Post(() =>
            {
                session?.MarkNotificationTransportFaulted();
                StartupDiagnostics.RecordException("Native Ruffle " + function, new InvalidOperationException("The native runtime failed during " + function + "."), false);
                FlashError?.Invoke(null, exception, function, new object[0]);
            });
        }

        public void Dispose()
        {
            lock (lifetime)
            {
                if (disposed) return;
                disposed = true;
                IntPtr current = engine; engine = IntPtr.Zero;
                shutdown = Task.Run(async () =>
                {
                    if (startup != null) await startup.ConfigureAwait(false);
                    if (current != IntPtr.Zero) library.Shutdown(current);
                    // Keep delegates rooted until Rust has joined its event-loop thread.
                    GC.KeepAlive(readyCallback); GC.KeepAlive(externalCallback);
                    if (movieDirectory != null && Directory.Exists(movieDirectory)) Directory.Delete(movieDirectory, true);
                });
                GameRuntimeManager.RegisterShutdown(shutdown);
            }
            lock (notifications) { queue.Clear(); queuedCharacters = 0; }
            surface.Dispose();
        }

        private sealed class Notification { internal string Function; internal JArray Arguments; internal int Characters; }
        private sealed class NativeRuntimeStoppedException : InvalidOperationException
        {
            internal NativeRuntimeStoppedException() : base("This native game session stopped after a runtime error. Close this client and open a new one; other clients can continue.") { }
        }
    }
}
