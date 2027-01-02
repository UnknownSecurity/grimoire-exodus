using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Grimoire.Clients;
using Newtonsoft.Json.Linq;

internal static class NativeRuntimeLifecycleSmoke
{
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    private static void PumpUntil(Func<bool> predicate, int milliseconds)
    {
        Stopwatch watch = Stopwatch.StartNew();
        while (!predicate() && watch.ElapsedMilliseconds < milliseconds) { Application.DoEvents(); Thread.Sleep(2); }
        Check(predicate(), "The native runtime exceeded its lifecycle deadline.");
    }
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            // Synthetic failures belong to the probe, including native crash files.
            string data = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "NativeTestData");
            Directory.CreateDirectory(data);
            string nativeConfig = Path.Combine(data, "Native Ruffle", "config");
            Directory.CreateDirectory(nativeConfig);
            File.WriteAllText(Path.Combine(nativeConfig, "grimcodex-update-notified"), "synthetic-legacy-marker");
            File.WriteAllText(Path.Combine(nativeConfig, "grimcodex-memory-limit.txt"), "2048");
            File.WriteAllText(Path.Combine(nativeConfig, "exodus-memory-limit.txt"), "0");
            typeof(Grimoire.Utils.AppPaths).GetField("<DataDirectory>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic)
                .SetValue(null, data);
            if (args[0] == "unavailable")
            {
                string error;
                Check(GameRuntimeManager.TryGetNativeFailure(out error) && !string.IsNullOrEmpty(error), "Unavailable native runtime was exposed.");
                if (!Environment.Is64BitProcess) Check(GameRuntimeManager.SelectedEngine == GameEngineKind.FlashActiveX, "x86 did not force Flash.");
                Console.WriteLine("PASS: unavailable/incompatible native runtime fails closed."); return 0;
            }
            Application.EnableVisualStyles();
            MethodInfo keyboard=typeof(Grimoire.Tools.KeyboardHook).GetMethod("HookProc",BindingFlags.Instance|BindingFlags.NonPublic);
            Check(keyboard.ReturnType==typeof(IntPtr) && keyboard.GetParameters()[1].ParameterType==typeof(IntPtr)
                && keyboard.GetParameters()[2].ParameterType==typeof(IntPtr), "The keyboard hook lost its pointer-sized Windows ABI.");
            MethodInfo initialize=typeof(GameRuntimeManager).GetMethod("Initialize",BindingFlags.Static|BindingFlags.NonPublic);
            initialize.Invoke(null,new object[]{GameEngineKind.FlashActiveX});
            initialize.Invoke(null,new object[]{GameEngineKind.Ruffle});
            Check(GameRuntimeManager.SelectedEngine==GameEngineKind.FlashActiveX, "The process engine changed without a restart.");
            byte[] movie = File.ReadAllBytes(args[0]);
            using (var host = new Form { Width=960, Height=620, ShowInTaskbar=false, Left=-32000, Top=-32000, StartPosition=FormStartPosition.Manual })
            {
                host.Show();
                for (int iteration=0; iteration<3; iteration++)
                {
                    var first = new NativeRuffleFlashBridge(); var second = new NativeRuffleFlashBridge();
                    var firstSession = new ClientSession("Synthetic native A", first); var secondSession = new ClientSession("Synthetic native B", second);
                    try
                    {
                        host.Controls.Add(first.HostControl); host.Controls.Add(second.HostControl);
                        firstSession.MarkInitializing(); secondSession.MarkInitializing();
                        first.LoadMovie(movie); second.LoadMovie(movie);
                        PumpUntil(() => firstSession.IsReady && secondSession.IsReady, 30000);
                        Check(File.ReadAllText(Path.Combine(nativeConfig, "exodus-update-notified")) == "synthetic-legacy-marker", "Legacy native settings were not migrated.");
                        Check(File.ReadAllText(Path.Combine(nativeConfig, "exodus-memory-limit.txt")) == "0", "Native settings migration replaced a destination.");
                        Check(File.Exists(Path.Combine(nativeConfig, "grimcodex-update-notified")), "Native settings migration removed its source.");
                        first.ApplyTheme(true); second.ApplyTheme(false);
                        if (args.Length > 1 && args[1] == "Faults")
                        {
                            Check(first.Call<string>("__exodus_test_ui_theme") == "light", "Native menu did not receive the light host theme.");
                            Check(second.Call<string>("__exodus_test_ui_theme") == "dark", "Native sessions shared theme state.");
                            first.ApplyTheme(false);
                            Check(first.Call<string>("__exodus_test_ui_theme") == "dark", "Native menu theme did not update.");
                        }
                        Check(first.Control == null && firstSession.BootstrapStatus.IsRuffle, "Native runtime exposed an ActiveX control.");
                        first.Call<object>("FixtureHealth", 25);
                        Check(JObject.Parse(first.Call<string>("GetHotState")).Value<int>("health")==25, "Native state mutation failed.");
                        Check(JObject.Parse(second.Call<string>("GetHotState")).Value<int>("health")==70, "Concurrent native sessions shared game state.");
                        for (int i=0; i<30; i++) { host.Width=800+i*7; host.Height=550+i; Application.DoEvents(); }
                        Check(second.Call<int>("Health")==70, "Native resize changed game state.");
                        second.RequestMemoryCleanup();
                        Check(second.Call<int>("Health")==70, "Explicit native memory cleanup changed game state.");
                        Check(!HasBrowserProcess(), "Native-only fixture started a browser process.");
                        if (args.Length > 1 && args[1] == "Faults")
                            ExerciseFailureIsolation(first, second, firstSession, iteration == 0);
                        firstSession.Dispose();
                        PumpUntil(() => first.ShutdownCompletion.IsCompleted, 30000);
                        first.ShutdownCompletion.GetAwaiter().GetResult();
                        second.Call<object>("FixtureHealth", 85);
                        Check(second.Call<int>("Health")==85, "Closing one native session broke another session.");
                        var operationContext=typeof(ClientSession).Assembly.GetType("Grimoire.Clients.GameBridgeOperationContext");
                        using(var cancelled=new CancellationTokenSource())
                        {
                            cancelled.Cancel();
                            using((IDisposable)operationContext.GetMethod("Push",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{cancelled.Token,secondSession}))
                                second.Call<object>("FixtureHealth", 5);
                        }
                        Check(second.Call<int>("Health")==85, "A cancelled run mutated the native game.");
                    }
                    finally
                    {
                        firstSession.Dispose(); secondSession.Dispose();
                        PumpUntil(() => first.ShutdownCompletion.IsCompleted && second.ShutdownCompletion.IsCompleted, 30000);
                        first.ShutdownCompletion.GetAwaiter().GetResult(); second.ShutdownCompletion.GetAwaiter().GetResult();
                    }
                }
                host.Close();
            }
            Console.WriteLine("PASS: native DLL initialization, concurrent isolated sessions, resizing, repeated shutdown/reinitialization, and browser independence.");
            return 0;
        }
        catch(Exception exception) { Console.Error.WriteLine("FAIL: "+exception.Message); return 1; }
    }
    private static bool HasBrowserProcess()
    {
        // The fixture process must not load the browser's native loader or browser engine.
        foreach (ProcessModule module in Process.GetCurrentProcess().Modules)
            if (module.ModuleName.Equals("WebView2Loader.dll", StringComparison.OrdinalIgnoreCase) || module.ModuleName.Equals("msedge.dll", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Fire(IntPtr handle, IntPtr name, IntPtr arguments);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr TimedCall(IntPtr handle, IntPtr name, IntPtr arguments, uint milliseconds, out uint status);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate uint EngineState(IntPtr handle);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
    [DllImport("kernel32.dll", CharSet=CharSet.Ansi)] private static extern IntPtr GetProcAddress(IntPtr module, string name);

    private static void ExerciseFailureIsolation(NativeRuffleFlashBridge first, NativeRuffleFlashBridge second, ClientSession session, bool loseDevice)
    {
        IntPtr module=GetModuleHandle("exodus_ruffle.dll");
        var fire=(Fire)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module,"grim_engine_call_fire_and_forget"),typeof(Fire));
        var call=(TimedCall)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module,"exodus_engine_call"),typeof(TimedCall));
        var state=(EngineState)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module,"exodus_engine_state"),typeof(EngineState));
        IntPtr handle=(IntPtr)typeof(NativeRuffleFlashBridge).GetField("engine",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(first);
        IntPtr block=Marshal.StringToHGlobalAnsi("__exodus_test_block");
        IntPtr panic=Marshal.StringToHGlobalAnsi(loseDevice ? "__exodus_test_device_loss" : "__exodus_test_panic");
        IntPtr mutation=Marshal.StringToHGlobalAnsi("FixtureHealth");
        IntPtr empty=Marshal.StringToHGlobalAnsi("[]"), arguments=Marshal.StringToHGlobalAnsi("[5]");
        try
        {
            Check(first.Call<bool>("__exodus_test_gpu_resources"),"The GPU allocation regression did not complete.");
            Check(first.Call<int>("Health")==25,"GPU allocation recovery or failed-upload reclamation failed.");
            Check(fire(handle,block,empty)==1,"The synthetic stall was not admitted.");
            // The dedicated test-only native branch blocks its event loop for 2.6s.
            Stopwatch stalled=Stopwatch.StartNew();
            first.Call<int>("Health");
            Check(stalled.ElapsedMilliseconds>=1800,"The test runtime was not built with fault injection.");
            Check(session.State!=ClientSessionState.Faulted && !session.LifetimeToken.IsCancellationRequested,
                "A transient read deadline permanently faulted the client.");
            uint status;
            Check(call(handle,mutation,arguments,25,out status)==IntPtr.Zero && status==1,
                "A queued mutation did not expire before dispatch.");
            PumpUntil(()=>stalled.ElapsedMilliseconds>=3000,5000);
            Check(first.Call<int>("Health")==25,"An expired mutation executed later.");
            Check(second.Call<int>("Health")==70,"A busy session blocked another engine.");
            Check(fire(handle,panic,empty)==1,"The synthetic engine panic was not admitted.");
            PumpUntil(()=>session.State==ClientSessionState.Faulted,10000);
            PumpUntil(()=>state(handle)>=2,10000);
            Check(second.Call<bool>("__exodus_test_assert_gpu_healthy"),"Another client's GPU failure affected the independent device.");
            Check(second.Call<int>("Health")==70,"An engine panic terminated another session.");
            Console.WriteLine("PASS: upload-reservation reclamation, allocation retry, stall recovery, expired mutation suppression, and isolated " + (loseDevice ? "GPU device loss." : "engine panic."));
        }
        finally
        {
            Marshal.FreeHGlobal(block); Marshal.FreeHGlobal(panic); Marshal.FreeHGlobal(mutation);
            Marshal.FreeHGlobal(empty); Marshal.FreeHGlobal(arguments);
        }
    }
}
