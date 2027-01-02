using DarkUI.Forms;
using Grimoire.UI;
using Grimoire.Utils;
using System;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Grimoire
{
    internal static class Program
    {
        public static string versionDate = "2027-01-02";

        public static string flashVersion;
        private static bool restartRequested;

        [STAThread]
        private static void Main()
        {
            try
            {
                if (Grimoire.Clients.GameRuntimeManager.LaunchArchitecturePeer()) return;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(defaultValue: false);
                AppPreferenceSnapshot startupPreferences = AppPreferences.Load();
                Grimoire.Clients.GameRuntimeManager.Initialize(Environment.GetCommandLineArgs().Contains("--native-ruffle")
                    ? Grimoire.Clients.GameEngineKind.Ruffle : Environment.GetCommandLineArgs().Contains("--flash")
                    ? Grimoire.Clients.GameEngineKind.FlashActiveX : startupPreferences.GameEngine);
                SingleInstanceBroker instanceBroker = null;
                try
                {
                    if (ShouldCreateSingleInstanceBroker(startupPreferences.EnableMultiClient)
                        && !Environment.GetCommandLineArgs().Contains("--new-instance"))
                    {
                        instanceBroker = SingleInstanceBroker.CreateForCurrentUser();
                        if (ShouldForwardAdditionalLaunch(
                            startupPreferences.EnableMultiClient,
                            instanceBroker.IsPrimaryInstance))
                        {
                            if (!instanceBroker.ForwardLaunchRequest(TimeSpan.FromSeconds(5)))
                            {
                                DarkMessageBox.Show(
                                    new Form { TopMost = true, StartPosition = FormStartPosition.CenterScreen },
                                    "Grimoire Exodus is already running, but it did not answer the new-client request. Restore the existing window from the tray and try again.",
                                    "Grimoire Exodus is already open",
                                    MessageBoxIcon.Information);
                            }
                            return;
                        }
                    }

                    RunApplication(instanceBroker);
                }
                finally
                {
                    instanceBroker?.Dispose();
                }
                if (restartRequested)
                    Process.Start(new ProcessStartInfo(Application.ExecutablePath, Grimoire.Clients.GameRuntimeManager.RestartArguments())
                    { UseShellExecute = false, WorkingDirectory = AppPaths.ApplicationDirectory });
            }
            catch (Exception exception)
            {
                ReportUnhandledException(exception, "Main", true);
                try
                {
                    DarkMessageBox.Show(
                        new Form { TopMost = true, StartPosition = FormStartPosition.CenterScreen },
                        "Grimoire Exodus could not finish starting. A diagnostic report was saved to:\r\n\r\n"
                            + AppPaths.CrashReportsDirectory,
                        "Grimoire Exodus startup error",
                        MessageBoxIcon.Error);
                }
                catch
                {
                }
            }
        }

        internal static void RequestRestart()
        {
            restartRequested = true;
            try
            {
                var cancellation = new System.ComponentModel.CancelEventArgs();
                Application.Exit(cancellation);
                if (cancellation.Cancel) restartRequested = false;
            }
            catch { restartRequested = false; throw; }
        }

        internal static bool ShouldCreateSingleInstanceBroker(bool multiClientEnabled)
        {
            return multiClientEnabled;
        }

        internal static bool ShouldForwardAdditionalLaunch(
            bool multiClientEnabled,
            bool isPrimaryInstance)
        {
            return multiClientEnabled && !isPrimaryInstance;
        }

        private static void RunApplication(SingleInstanceBroker instanceBroker)
        {
            Grimoire.Clients.PerformanceCaptureController.Configure(Environment.GetCommandLineArgs());
            Grimoire.Clients.RuffleNotificationBatch.Configure(Environment.GetCommandLineArgs());
            Grimoire.Clients.RuffleAssetOptions.Configure(Environment.GetCommandLineArgs());
            StartupDiagnostics.StartSession();
            StartupDiagnostics.SetStage("Runtime");
            flashVersion = FlashVersion();
            GrimoireForm.InitializeNativeTitleBarTheming();
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (sender, args) => ReportUnhandledException(args.Exception, "Windows Forms", false);
            TaskScheduler.UnobservedTaskException += (sender, args) =>
            {
                ReportUnhandledException(args.Exception, "Background task", false);
                args.SetObserved();
            };
            AppDomain.CurrentDomain.UnhandledException += (sender, args) =>
                ReportUnhandledException(args.ExceptionObject as Exception, "Application domain", args.IsTerminating);

            StartupDiagnostics.SetStage("UI construction");
            Root root = new Root();
            if (root.Handle == IntPtr.Zero)
                throw new InvalidOperationException("The main window handle could not be created.");
            instanceBroker?.StartListening(root.HandleAdditionalLaunchRequest);
            Application.Run(root);
            Grimoire.Clients.GameRuntimeManager.CompleteShutdown();
            StartupDiagnostics.MarkCleanShutdown();
        }

        private static void ReportUnhandledException(Exception exception, string context, bool isTerminating)
        {
            if (exception == null)
                return;

            Debug.WriteLine(exception);
            StartupDiagnostics.RecordException(context, exception, isTerminating);
            try
            {
                if (!isTerminating)
                {
                    LogForm.Instance.AppendDebug($"[{DateTime.Now:hh:mm:ss}] Unhandled error: {exception.Message}\r\n");
                }
            }
            catch
            {
            }
        }

        public static string FlashVersion()
        {
            string bundledRuntime = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Flash.ocx");
            if (File.Exists(bundledRuntime))
            {
                try
                {
                    string version = FileVersionInfo.GetVersionInfo(bundledRuntime).FileVersion;
                    return string.IsNullOrWhiteSpace(version) ? "Bundled runtime" : $"Bundled {version.Replace(',', '.')}";
                }
                catch
                {
                    return "Bundled runtime";
                }
            }

            return string.Empty;
        }

        public static void CheckVersion()
        {
            // The legacy release feed is archived and no longer represents this
            // maintained fork. Update checks are intentionally
            // disabled until Grimoire Exodus has its own release feed.
        }

        public static bool CheckFlashVersion()
        {
            if (flashVersion == string.Empty)
            {
                DarkMessageBox.Show(new Form { TopMost = true, StartPosition = FormStartPosition.CenterScreen }, "The app-local Flash runtime is missing. Rebuild with '.\\exodus.ps1 build' or install Grimoire Exodus with the v1.4.0 installer. A separate Clean Flash installation is not required.", "Flash runtime missing", MessageBoxIcon.Error);
                return true;
            }
            return false;
        }
    }
}
