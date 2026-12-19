using Grimoire.Clients;
using Grimoire.Tools;
using Grimoire.Utils;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Grimoire.UI
{
    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.AutoDispatch)]
    public sealed class GrimoireHomeBridge
    {
        private readonly Root root;
        private readonly IssueReportService issueReports;
        private readonly CompatibilityCheckService compatibilityChecks;

        public GrimoireHomeBridge(Root root)
        {
            this.root = root ?? throw new ArgumentNullException(nameof(root));
            issueReports = new IssueReportService();
            compatibilityChecks = new CompatibilityCheckService();
        }

        public string GetState()
        {
            try
            {
                return CreateResponse(true, null);
            }
            catch (Exception ex)
            {
                return CreateError(ex.Message);
            }
        }

        internal string InvokeNavigationRequest(string requestJson)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(requestJson) || requestJson.Length > 65536)
                    return CreateError("The Home request was empty or too large.");

                JObject request = JObject.Parse(requestJson);
                string method = request.Value<string>("method") ?? string.Empty;
                JArray arguments = request["arguments"] as JArray ?? new JArray();
                Func<int, string> text = index => index < arguments.Count
                    ? arguments[index]?.Value<string>() ?? string.Empty
                    : string.Empty;

                switch (method)
                {
                    case "GetState":
                        return GetState();
                    case "SaveAccount":
                        return SaveAccount(text(0), text(1), text(2));
                    case "RemoveAccount":
                        return RemoveAccount(text(0));
                    case "OpenAccount":
                        return OpenAccount(text(0));
                    case "OpenGame":
                        return OpenGame();
                    case "OpenRunningClient":
                        return OpenRunningClient();
                    case "OpenClient":
                        return OpenClient(text(0));
                    case "AddClient":
                        return AddClient();
                    case "OpenBotFolder":
                        return OpenBotFolder();
                    case "OpenWebsite":
                        return OpenWebsite(text(0));
                    case "BeginIssueReport":
                        return BeginIssueReport(
                            text(0),
                            text(1),
                            text(2),
                            text(3),
                            text(4),
                            arguments.Count > 5 && arguments[5].Value<bool>(),
                            arguments.Count > 6 ? arguments[6].Value<double>() : 0d);
                    case "GetIssueReportStatus":
                        return GetIssueReportStatus(text(0));
                    case "BeginCompatibilityCheck":
                        return BeginCompatibilityCheck();
                    case "GetCompatibilityCheckStatus":
                        return GetCompatibilityCheckStatus(text(0));
                    case "CopyCompatibilityCheckResults":
                        return CopyCompatibilityCheckResults(text(0));
                    default:
                        return CreateError("Unknown Grimoire Home action.");
                }
            }
            catch
            {
                return CreateError("The Home request could not be read.");
            }
        }

        public string SaveAccount(string label, string username, string password)
        {
            try
            {
                AccountVault.SaveAccount(label, username, password);
                return CreateResponse(true, "Account saved to the encrypted locker.");
            }
            catch (Exception ex)
            {
                return CreateError(ex.Message);
            }
        }

        public string RemoveAccount(string id)
        {
            try
            {
                bool removed = AccountVault.RemoveAccount(id);
                return CreateResponse(
                    removed,
                    removed ? "Account removed from the locker." : "Account was not found.");
            }
            catch (Exception ex)
            {
                return CreateError(ex.Message);
            }
        }

        public string OpenAccount(string id)
        {
            try
            {
                AccountCredentials credentials = AccountVault.GetCredentials(id);
                bool opened = root.TryOpenAccountInNewClient(credentials, out string message);
                return CreateResponse(opened, message);
            }
            catch (Exception ex)
            {
                return CreateError(ex.Message);
            }
        }

        public string OpenGame()
        {
            try
            {
                root.RequestGameOpen(null);
                return CreateResponse(
                    true,
                    root.IsGameReady
                        ? "Opening AQW."
                        : "AQW is still loading. It will open automatically when ready.");
            }
            catch (Exception ex)
            {
                return CreateError(ex.Message);
            }
        }

        public string OpenRunningClient()
        {
            try
            {
                bool opened = root.ShowRunningClient();
                return CreateResponse(
                    opened,
                    opened ? "Opening the selected AQW client." : "No AQW client is currently ready to open.");
            }
            catch (Exception ex)
            {
                return CreateError(ex.Message);
            }
        }

        public string OpenClient(string id)
        {
            try
            {
                bool opened = root.ShowClientById(id);
                return CreateResponse(
                    opened,
                    opened ? null : "That AQW client is no longer available.");
            }
            catch (Exception ex)
            {
                return CreateError(ex.Message);
            }
        }

        public string AddClient()
        {
            try
            {
                bool added = root.TryAddClient(false);
                return CreateResponse(
                    added,
                    added
                        ? "Creating another AQW client."
                        : root.IsMultiClientEnabled
                            ? "The six-client safety limit has been reached."
                            : "Enable experimental multi-client mode in Settings > General first.");
            }
            catch (Exception ex)
            {
                return CreateError(ex.Message);
            }
        }

        public string OpenBotFolder()
        {
            try
            {
                string botFolder = AppPaths.ExternalBotsDirectory;
                Directory.CreateDirectory(botFolder);
                Process.Start(new ProcessStartInfo(botFolder) { UseShellExecute = true });
                return CreateResponse(true, null);
            }
            catch (Exception ex)
            {
                return CreateError(ex.Message);
            }
        }

        public string OpenWebsite(string address)
        {
            try
            {
                if (!Uri.TryCreate(address, UriKind.Absolute, out Uri uri)
                    || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                {
                    throw new ArgumentException("Only HTTP and HTTPS links can be opened.", nameof(address));
                }

                Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
                return CreateResponse(true, null);
            }
            catch (Exception ex)
            {
                return CreateError(ex.Message);
            }
        }

        public string BeginIssueReport(
            string category,
            string subject,
            string version,
            string details,
            string steps,
            bool includeGbot,
            double startedAt)
        {
            try
            {
                long startedAtMilliseconds = double.IsNaN(startedAt) || double.IsInfinity(startedAt)
                    ? 0L
                    : Convert.ToInt64(Math.Floor(startedAt));
                IssueReportOperation operation = issueReports.Begin(new IssueReportRequest
                {
                    Category = category,
                    Subject = subject,
                    Version = version,
                    Details = details,
                    Steps = steps,
                    IncludeGbot = includeGbot,
                    StartedAtUnixMilliseconds = startedAtMilliseconds
                });

                if (operation.Success && operation.External)
                {
                    Process.Start(new ProcessStartInfo(operation.IssueUrl) { UseShellExecute = true });
                    operation.IssueUrl = null;
                }
                return CreateIssueResponse(operation);
            }
            catch (Exception)
            {
                return CreateIssueError("The report could not be created. Try again later.");
            }
        }

        public string GetIssueReportStatus(string requestId)
        {
            try
            {
                return CreateIssueResponse(issueReports.GetStatus(requestId));
            }
            catch (Exception)
            {
                return CreateIssueError("The report status could not be read. Try again.");
            }
        }

        public string BeginCompatibilityCheck()
        {
            try
            {
                AppPreferenceSnapshot preferences = AppPreferences.Load();
                long workingSetBytes = 0L;
                try
                {
                    using (Process process = Process.GetCurrentProcess())
                        workingSetBytes = process.WorkingSet64;
                }
                catch
                {
                    // Resource headroom remains useful even if this metric is unavailable.
                }

                string gameEngineAvailabilityError = null;
                if (preferences.GameEngine == GameEngineKind.Ruffle
                    && RuffleEngineAvailability.TryGetFailure(out string engineFailure))
                {
                    gameEngineAvailabilityError = engineFailure;
                }

                CompatibilityCheckOperation operation = compatibilityChecks.Begin(
                    new CompatibilityCheckContext
                    {
                        ApplicationDirectory = AppPaths.ApplicationDirectory,
                        DataDirectory = AppPaths.DataDirectory,
                        LogsDirectory = AppPaths.LogsDirectory,
                        UpdatesDirectory = AppPaths.UpdatesDirectory,
                        ApplicationVersion = root.AppVersion,
                        ClientState = root.ActiveClientState,
                        GameReady = root.IsGameReady,
                        GameLoadProgress = root.GameLoadProgress,
                        OpenClientCount = root.OpenClientCount,
                        MultiClientEnabled = preferences.EnableMultiClient,
                        GameEngine = preferences.GameEngine.ToString(),
                        GameEngineAvailabilityError = gameEngineAvailabilityError,
                        RenderingProfile = preferences.RenderingProfile.ToString(),
                        WorkingSetBytes = workingSetBytes
                    });
                return CreateCompatibilityResponse(operation);
            }
            catch
            {
                return CreateCompatibilityError("The compatibility check could not start. Try again.");
            }
        }

        public string GetCompatibilityCheckStatus(string requestId)
        {
            try
            {
                return CreateCompatibilityResponse(compatibilityChecks.GetStatus(requestId));
            }
            catch
            {
                return CreateCompatibilityError("The compatibility check status could not be read. Try again.");
            }
        }

        public string CopyCompatibilityCheckResults(string requestId)
        {
            try
            {
                CompatibilityCheckOperation operation = compatibilityChecks.GetStatus(requestId);
                if (!operation.Success || !operation.Completed || string.IsNullOrWhiteSpace(operation.Report))
                {
                    return JsonConvert.SerializeObject(new
                    {
                        success = false,
                        message = operation.Message ?? "Run the checkup before copying its results."
                    });
                }

                Clipboard.SetText(operation.Report);
                return JsonConvert.SerializeObject(new
                {
                    success = true,
                    message = "Privacy-safe checkup results copied to the clipboard."
                });
            }
            catch
            {
                return JsonConvert.SerializeObject(new
                {
                    success = false,
                    message = "The checkup results could not be copied. Try again."
                });
            }
        }

        private string CreateResponse(bool success, string message)
        {
            return JsonConvert.SerializeObject(new
            {
                success,
                message,
                gameReady = root.IsGameReady,
                gameLoadProgress = root.GameLoadProgress,
                clientRunning = root.IsClientRunning,
                multiClientEnabled = root.IsMultiClientEnabled,
                clients = root.HomeClientSnapshots,
                canAddClient = root.CanAddClient,
                quickBots = root.QuickBotNames,
                quickBotsLoading = root.IsQuickBotIndexing,
                version = root.AppVersion,
                accounts = root.HomeAccountSnapshots
            });
        }

        private string CreateError(string message)
        {
            return JsonConvert.SerializeObject(new
            {
                success = false,
                message = string.IsNullOrWhiteSpace(message) ? "The request could not be completed." : message,
                gameReady = false,
                clientRunning = root.IsClientRunning,
                multiClientEnabled = root.IsMultiClientEnabled,
                clients = root.HomeClientSnapshots,
                canAddClient = root.CanAddClient,
                quickBots = new object[0],
                quickBotsLoading = false,
                version = root.AppVersion,
                accounts = new object[0]
            });
        }

        private static string CreateIssueResponse(IssueReportOperation operation)
        {
            return JsonConvert.SerializeObject(new
            {
                success = operation.Success,
                completed = operation.Completed,
                external = operation.External,
                requestId = operation.RequestId,
                issueUrl = operation.IssueUrl,
                message = operation.Message
            });
        }

        private static string CreateIssueError(string message)
        {
            return JsonConvert.SerializeObject(new
            {
                success = false,
                completed = true,
                external = false,
                requestId = (string)null,
                issueUrl = (string)null,
                message = string.IsNullOrWhiteSpace(message)
                    ? "The report could not be created."
                    : message
            });
        }

        private static string CreateCompatibilityResponse(CompatibilityCheckOperation operation)
        {
            return JsonConvert.SerializeObject(new
            {
                success = operation.Success,
                completed = operation.Completed,
                requestId = operation.RequestId,
                message = operation.Message,
                summary = new
                {
                    passed = operation.Passed,
                    warnings = operation.Warnings,
                    failed = operation.Failed
                },
                checks = (operation.Checks ?? new System.Collections.Generic.List<CompatibilityCheckResult>())
                    .Select(check => new
                    {
                        id = check.Id,
                        title = check.Title,
                        status = check.Status,
                        message = check.Message
                    })
                    .ToArray()
            });
        }

        private static string CreateCompatibilityError(string message)
        {
            return JsonConvert.SerializeObject(new
            {
                success = false,
                completed = true,
                requestId = (string)null,
                message = string.IsNullOrWhiteSpace(message)
                    ? "The compatibility check could not run."
                    : message,
                summary = new { passed = 0, warnings = 0, failed = 0 },
                checks = new object[0]
            });
        }
    }
}
