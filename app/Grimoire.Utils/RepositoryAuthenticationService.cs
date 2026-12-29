using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Mail;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Grimoire.Utils
{
    // Isolated native cookies: never share this session with Flash, Ruffle, or the WebView.
    // This transport does not persist credentials, cookies or tokens. Opt-in login
    // storage is handled separately by RepositoryLoginStore; secrets never enter UI results.
    public sealed class RepositoryAuthenticationService : IDisposable
    {
        public const string BackendUrl = "https://br-long-math-bik52dqu-api.compute.c-5.ap-southeast-1.aws.neon.tech/";
        public const string AuthUrl = "https://ep-frosty-dream-bi045wcp.neonauth.c-5.ap-southeast-1.aws.neon.tech/neondb/auth/";
        public const int MaximumGbotBytes = 4 * 1024 * 1024;
        private const int MaximumResponseBytes = 2 * 1024 * 1024;
        private readonly SemaphoreSlim gate = new SemaphoreSlim(1, 1);
        private HttpClient client;
        private bool authenticated, disposed, canSelfPublish;
        private string displayName = "", role = "";
        private string apiJwt;

        public RepositoryAuthenticationService() { ResetSession(); }

        public Task<JObject> StateAsync() => RunAsync(async token =>
            authenticated ? await ReadSessionAsync(token).ConfigureAwait(false) : Result(true));

        public Task<JObject> LoginAsync(string email, string password) => AuthenticateAsync(email, password, null, false);
        public Task<JObject> RegisterAsync(string email, string password, string username) => AuthenticateAsync(email, password, username, true);

        private Task<JObject> AuthenticateAsync(string email, string password, string username, bool register)
        {
            email = (email ?? "").Trim();
            username = (username ?? "").Trim();
            if (!ValidEmail(email) || string.IsNullOrEmpty(password) || password.Length > 128
                || (register && (password.Length < 12 || !Regex.IsMatch(username, @"^[A-Za-z0-9_]{3,32}$"))))
                return Task.FromResult(Failure("INVALID_INPUT", register
                    ? "Enter a valid email, a 3–32 character username (letters, numbers or underscores), and a password of at least 12 characters."
                    : "Enter your repository email and password."));
            return RunAsync(async token =>
            {
                ResetSession();
                var body = new JObject { ["email"] = email, ["password"] = password };
                if (register) { body["name"] = username; body["callbackURL"] = BackendUrl.TrimEnd('/'); }
                var response = await SendAsync(new Uri(new Uri(AuthUrl), register ? "sign-up/email" : "sign-in/email"), body, null, token).ConfigureAwait(false);
                body.Remove("password");
                if (!response.Success)
                    return Failure(response.Status == 429 ? "RATE_LIMITED" : "AUTH_FAILED", response.Status == 429
                        ? "Too many attempts. Please wait before trying again."
                        : register ? "Registration was not completed. Try signing in or use a different email."
                        : response.Status == 403 ? "Verify your email before signing in." : "Email or password is incorrect.");
                var state = await ReadSessionAsync(token).ConfigureAwait(false);
                if (register && !state.Value<bool>("authenticated") && state.Value<string>("code") == "SIGNED_OUT")
                    return Result(true, "Check your email to verify your account, then sign in.", "VERIFY_EMAIL");
                if (!register && state.Value<string>("code") == "SIGNED_OUT")
                    return Failure("SESSION_INVALID", "Sign-in did not establish a session. Please try again.");
                return state;
            });
        }

        public Task<JObject> LogoutAsync() => RunAsync(async token =>
        {
            bool revoked = false;
            try { revoked = (await SendAsync(new Uri(new Uri(AuthUrl), "sign-out"), new JObject(), null, token).ConfigureAwait(false)).Success; }
            catch (Exception) { /* Local sign-out must still clear isolated cookies. */ }
            finally { ResetSession(); }
            return Result(true, revoked ? "Signed out." : "Signed out on this device. The server could not confirm sign-out.");
        });

        private async Task<JObject> ReadSessionAsync(CancellationToken token)
        {
            var session = await SendAsync(new Uri(new Uri(AuthUrl), "get-session"), null, null, token).ConfigureAwait(false);
            var user = session.Body?["user"] as JObject;
            if (!session.Success || user == null)
            {
                ResetSession();
                return Result(true, "", "SIGNED_OUT");
            }
            // The opaque session.token is not a JWT. Only use the provider's JWT header/token endpoint.
            string jwt = session.Jwt;
            if (string.IsNullOrEmpty(jwt))
            {
                var issued = await SendAsync(new Uri(new Uri(AuthUrl), "token"), null, null, token).ConfigureAwait(false);
                jwt = issued.Success ? issued.Body?.Value<string>("token") : null;
            }
            if (string.IsNullOrEmpty(jwt) || jwt.Length > 16384) return Failure("SESSION_INVALID", "Please sign in again.");
            var identity = await SendAsync(new Uri(new Uri(BackendUrl), "v1/me"), null, jwt, token).ConfigureAwait(false);
            if (!identity.Success)
            {
                ResetSession();
                return Failure("SESSION_INVALID", identity.Status == 403 ? "Your repository account is restricted." : "Your session could not be verified. Please sign in again.");
            }
            role = identity.Body?.Value<string>("role");
            if (role != "contributor" && role != "moderator" && role != "administrator")
            { ResetSession(); return Failure("SESSION_INVALID", "Your session could not be verified."); }
            displayName = user.Value<string>("name") ?? "Repository member";
            if (displayName.Length > 128) displayName = displayName.Substring(0, 128);
            authenticated = true;
            canSelfPublish = role == "administrator" && identity.Body?.Value<bool?>("canSelfPublish") == true;
            apiJwt = jwt;
            return Result(true);
        }

        public Task<JObject> RepositoryAsync(string action, JObject parameters, string content = null) => RunAsync(async token =>
        {
            var state = await ReadSessionAsync(token).ConfigureAwait(false);
            if (!state.Value<bool>("authenticated")) return Failure("SIGNED_OUT", "Please sign in again.");
            string route; JObject body = null; HttpMethod method = HttpMethod.Get;
            string identifier = parameters.Value<string>("id");
            Guid parsed;
            if (action != "catalog" && action != "mine" && action != "reviews" && action != "reports" && action != "create" && !(action == "profile" && string.IsNullOrEmpty(identifier))
                && !Guid.TryParse(identifier, out parsed)) return Failure("INVALID_INPUT", "Choose a valid repository item.");
            switch (action)
            {
                case "catalog":
                case "mine":
                case "reviews":
                    int page = parameters.Value<int?>("page") ?? 0;
                    string query = parameters.Value<string>("query") ?? "", category = parameters.Value<string>("category") ?? "";
                    string cursor = parameters.Value<string>("cursor") ?? "", status = parameters.Value<string>("status") ?? "", sort = parameters.Value<string>("sort") ?? "newest";
                    int limit = parameters.Value<int?>("limit") ?? 24;
                    if (page < 0 || page > 500 || query.Length > 100 || category.Length > 32 || cursor.Length > 256 || status.Length > 16 || (sort != "newest" && sort != "oldest") || limit < 1 || limit > 48) return Failure("INVALID_INPUT", "Invalid repository search.");
                    route = (action == "catalog" ? "catalog" : action == "mine" ? "mine" : "reviews") + "?page=" + page
                        + "&q=" + Uri.EscapeDataString(query) + "&category=" + Uri.EscapeDataString(category)
                        + "&cursor=" + Uri.EscapeDataString(cursor) + "&status=" + Uri.EscapeDataString(status) + "&sort=" + sort + "&limit=" + limit;
                    break;
                case "create":
                case "edit":
                    body = new JObject { ["title"] = parameters.Value<string>("title"), ["description"] = parameters.Value<string>("description"),
                        ["category"] = parameters.Value<string>("category") };
                    if (!string.IsNullOrWhiteSpace(parameters.Value<string>("license"))) body["license"] = parameters.Value<string>("license");
                    if (action == "create")
                    {
                        if (string.IsNullOrEmpty(content) || Encoding.UTF8.GetByteCount(content) > MaximumGbotBytes) return Failure("INVALID_INPUT", "Choose a GBot file up to 4 MiB.");
                        body["content"] = content; body["rightsConfirmed"] = parameters.Value<bool?>("rightsConfirmed") == true;
                        string botId = parameters.Value<string>("botId");
                        if (!string.IsNullOrEmpty(botId)) { if (!Guid.TryParse(botId, out parsed)) return Failure("INVALID_INPUT", "Invalid bot."); body["botId"] = botId; }
                        route = "submissions"; method = HttpMethod.Post;
                    }
                    else { route = "submissions/" + identifier; method = new HttpMethod("PATCH"); }
                    break;
                case "submit": case "withdraw": case "publish":
                    route = "submissions/" + identifier + "/" + action; body = new JObject(); method = HttpMethod.Post; break;
                case "delete": route = "submissions/" + identifier; method = HttpMethod.Delete; break;
                case "preview": route = "submissions/" + identifier + "/content"; break;
                case "download": route = "bots/" + identifier + "/download"; break;
                case "profile": route = "contributors/" + (string.IsNullOrEmpty(identifier) ? "me" : identifier); break;
                case "upvote": case "unvote":
                    route = "bots/" + identifier + "/upvote"; method = action == "upvote" ? HttpMethod.Put : HttpMethod.Delete; break;
                case "review":
                    route = "reviews/" + identifier; method = HttpMethod.Post;
                    body = new JObject { ["decision"] = parameters.Value<string>("decision"), ["note"] = parameters.Value<string>("note"), ["sha256"] = parameters.Value<string>("sha256") }; break;
                case "report":
                    string submission = parameters.Value<string>("submissionId"), reason = parameters.Value<string>("reason"), details = parameters.Value<string>("details") ?? "";
                    if (!Guid.TryParse(submission, out parsed) || (reason != "broken" && reason != "unsafe" && reason != "other") || details.Trim().Length < 10 || details.Length > 2000) return Failure("INVALID_INPUT", "Choose a reason and describe the issue in 10 to 2000 characters.");
                    route = "bots/" + identifier + "/reports"; method = HttpMethod.Post;
                    body = new JObject { ["submissionId"] = submission, ["reason"] = reason, ["details"] = details.Trim() }; break;
                case "reports":
                    string reportCursor = parameters.Value<string>("cursor") ?? "", reportStatus = parameters.Value<string>("status") ?? "open", reportReason = parameters.Value<string>("reason") ?? "", reportQuery = parameters.Value<string>("query") ?? "";
                    int reportLimit = parameters.Value<int?>("limit") ?? 24;
                    if (reportCursor.Length > 256 || reportQuery.Length > 100 || reportLimit < 1 || reportLimit > 48 || (reportStatus != "" && reportStatus != "open" && reportStatus != "resolved" && reportStatus != "dismissed") || (reportReason != "" && reportReason != "broken" && reportReason != "unsafe" && reportReason != "other")) return Failure("INVALID_INPUT", "Invalid report filters.");
                    route = "reports?cursor=" + Uri.EscapeDataString(reportCursor) + "&status=" + reportStatus + "&reason=" + reportReason + "&q=" + Uri.EscapeDataString(reportQuery) + "&limit=" + reportLimit; break;
                case "resolveReport":
                    string resolution = parameters.Value<string>("status"), resolutionNote = parameters.Value<string>("note") ?? "";
                    if ((resolution != "resolved" && resolution != "dismissed") || resolutionNote.Trim().Length < 3 || resolutionNote.Length > 1000) return Failure("INVALID_INPUT", "Choose an outcome and provide a resolution note.");
                    route = "reports/" + identifier + "/resolve"; method = HttpMethod.Post;
                    body = new JObject { ["status"] = resolution, ["note"] = resolutionNote.Trim() }; break;
                default: return Failure("INVALID_INPUT", "Unknown repository action.");
            }
            var response = await SendAsync(new Uri(new Uri(BackendUrl), "v1/repository/" + route), body, apiJwt, token, method).ConfigureAwait(false);
            if (!response.Success)
            {
                if (response.Status == 401) { ResetSession(); return Failure("SIGNED_OUT", "Your session expired. Sign in again."); }
                string message = response.Body?.Value<string>("error");
                if (string.IsNullOrWhiteSpace(message) || message.Length > 300 || message.Any(char.IsControl)) message = "The repository request could not be completed. Please try again.";
                return Failure("REPOSITORY_ERROR", message);
            }
            return new JObject { ["success"] = true, ["data"] = response.Body ?? new JObject() };
        });

        private async Task<JObject> RunAsync(Func<CancellationToken, Task<JObject>> action)
        {
            if (disposed) return Failure("UNAVAILABLE", "Repository access is unavailable.");
            if (!await gate.WaitAsync(0).ConfigureAwait(false)) return Failure("BUSY", "Another repository request is still in progress.");
            try
            {
                using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20)))
                    return await action(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { return Failure("TIMEOUT", "The repository did not respond in time. Please try again."); }
            catch (Exception) { return Failure("UNAVAILABLE", "Could not connect to the repository. Check your connection and try again."); }
            finally { gate.Release(); }
        }

        private sealed class Reply
        {
            public bool Success;
            public int Status;
            public JObject Body;
            public string Jwt;
        }

        private async Task<Reply> SendAsync(Uri uri, JObject body, string jwt, CancellationToken token, HttpMethod method = null)
        {
            if (uri.Scheme != "https" || !uri.IsDefaultPort || (uri.GetLeftPart(UriPartial.Authority) != new Uri(AuthUrl).GetLeftPart(UriPartial.Authority)
                && uri.GetLeftPart(UriPartial.Authority) != new Uri(BackendUrl).GetLeftPart(UriPartial.Authority)))
                throw new InvalidOperationException("Untrusted repository endpoint.");
            using (var request = new HttpRequestMessage(method ?? (body == null ? HttpMethod.Get : HttpMethod.Post), uri))
            {
                request.Headers.Add("Origin", BackendUrl.TrimEnd('/'));
                request.Headers.Accept.ParseAdd("application/json");
                if (jwt != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
                if (body != null) request.Content = new StringContent(body.ToString(Formatting.None), Encoding.UTF8, "application/json");
                using (var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
                {
                    var reply = new Reply { Success = response.IsSuccessStatusCode, Status = (int)response.StatusCode };
                    bool gbotResponse = uri.AbsolutePath.StartsWith("/v1/repository/", StringComparison.Ordinal)
                        && (uri.AbsolutePath.EndsWith("/content", StringComparison.Ordinal) || uri.AbsolutePath.EndsWith("/download", StringComparison.Ordinal));
                    int responseLimit = gbotResponse ? MaximumGbotBytes * 6 + 64 * 1024 : MaximumResponseBytes;
                    // Never surface provider error bodies; they can contain private identity data.
                    if (!reply.Success && (!uri.AbsolutePath.StartsWith("/v1/repository/", StringComparison.Ordinal) || (int)response.StatusCode >= 500)) return reply;
                    if (response.Headers.TryGetValues("set-auth-jwt", out var values)) reply.Jwt = values.FirstOrDefault();
                    if (response.Content.Headers.ContentLength > responseLimit) throw new InvalidOperationException("Response limit exceeded.");
                    using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var output = new MemoryStream())
                    {
                        var buffer = new byte[4096]; int read;
                        while ((read = await input.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) > 0)
                        {
                            if (output.Length + read > responseLimit) throw new InvalidOperationException("Response limit exceeded.");
                            output.Write(buffer, 0, read);
                        }
                        var json = Encoding.UTF8.GetString(output.ToArray());
                        if (!string.IsNullOrWhiteSpace(json) && json.Trim() != "null")
                            using (var reader = new JsonTextReader(new StringReader(json)) { MaxDepth = 32 }) reply.Body = JObject.Load(reader);
                    }
                    return reply;
                }
            }
        }

        private JObject Result(bool success, string message = "", string code = "") => new JObject
        {
            ["success"] = success, ["authenticated"] = authenticated, ["displayName"] = authenticated ? displayName : "",
            ["role"] = authenticated ? role : "", ["canSelfPublish"] = authenticated && canSelfPublish, ["message"] = message, ["code"] = code
        };
        private static JObject Failure(string code, string message) => new JObject
        { ["success"] = false, ["authenticated"] = false, ["displayName"] = "", ["role"] = "", ["message"] = message, ["code"] = code };

        private static bool ValidEmail(string email)
        {
            if (email.Length == 0 || email.Length > 254) return false;
            try { return new MailAddress(email).Address == email; } catch (FormatException) { return false; }
        }

        private void ResetSession()
        {
            client?.Dispose();
            authenticated = false; canSelfPublish = false; displayName = role = ""; apiJwt = null;
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = true, CookieContainer = new CookieContainer() })
            { Timeout = Timeout.InfiniteTimeSpan };
        }
        public void Dispose() { disposed = true; authenticated = false; canSelfPublish = false; displayName = role = ""; apiJwt = null; client?.Dispose(); }
    }
}
