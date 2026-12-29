using Grimoire.Botting;
using Grimoire.Utils;
using Grimoire.UI.Modern;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Grimoire.UI
{
    public partial class Root
    {
        private readonly RepositoryAuthenticationService repositoryAuthentication = new RepositoryAuthenticationService();
        private readonly RepositoryLoginStore repositoryLogin = new RepositoryLoginStore(AppPaths.RepositoryLoginFile);
        private string repositoryUploadText;

        private JObject RepositoryLoginMetadata(JObject state)
        {
            var saved = repositoryLogin.Load();
            state["remembered"] = saved != null;
            state["rememberedEmail"] = saved?.Email ?? string.Empty;
            return state;
        }

        private JToken InvokeRepository(string method, JObject parameters)
        {
            switch (method)
            {
                case "repository.auth.state": return BeginWorkbenchOperation(async () => RepositoryLoginMetadata(await repositoryAuthentication.StateAsync()));
                case "repository.auth.forget":
                    return BeginWorkbenchOperation(async () =>
                    {
                        try { repositoryLogin.Forget(); }
                        catch { throw new ModernUiActionException("REPOSITORY_FORGET_FAILED", "The saved repository login could not be removed. Check application data access and try again."); }
                        return RepositoryLoginMetadata(await repositoryAuthentication.StateAsync());
                    });
                case "repository.auth.login": case "repository.auth.register":
                    string email = parameters.Value<string>("email"), password = parameters.Value<string>("password"), username = parameters.Value<string>("username");
                    parameters.Remove("password");
                    bool remember = parameters.Value<bool?>("remember") == true;
                    if (method == "repository.auth.login" && parameters.Value<bool?>("useRemembered") == true && string.IsNullOrEmpty(password))
                    {
                        var saved = repositoryLogin.Load();
                        if (saved == null || !string.Equals(saved.Email, email?.Trim(), StringComparison.OrdinalIgnoreCase))
                            throw new ModernUiActionException("REPOSITORY_LOGIN_REQUIRED", "Enter your repository password again.");
                        password = saved.Password;
                    }
                    return BeginWorkbenchOperation(async () =>
                    {
                        try
                        {
                            var result = method == "repository.auth.register" ? await repositoryAuthentication.RegisterAsync(email, password, username)
                                : await repositoryAuthentication.LoginAsync(email, password);
                            if (method == "repository.auth.login" && result.Value<bool?>("authenticated") == true)
                            {
                                try { if (remember) repositoryLogin.Save(email, password); else repositoryLogin.Forget(); }
                                catch { result["message"] = "Signed in, but Remember me could not be saved. Try again after checking application data access."; }
                            }
                            return RepositoryLoginMetadata(result);
                        }
                        finally { password = null; }
                    });
                case "repository.auth.logout":
                    repositoryUploadText = null;
                    return BeginWorkbenchOperation(async () => RepositoryLoginMetadata(await repositoryAuthentication.LogoutAsync()));
                case "repository.file.choose": return ChooseRepositoryFile();
                case "repository.catalog": return BeginWorkbenchOperation(async () => await repositoryAuthentication.RepositoryAsync("catalog", parameters));
                case "repository.mine": return BeginWorkbenchOperation(async () => await repositoryAuthentication.RepositoryAsync("mine", parameters));
                case "repository.contributor.profile": return BeginWorkbenchOperation(async () => await repositoryAuthentication.RepositoryAsync("profile", parameters));
                case "repository.bot.upvote": return BeginWorkbenchOperation(async () => await repositoryAuthentication.RepositoryAsync("upvote", parameters));
                case "repository.bot.unvote": return BeginWorkbenchOperation(async () => await repositoryAuthentication.RepositoryAsync("unvote", parameters));
                case "repository.review.queue": return BeginWorkbenchOperation(async () => await repositoryAuthentication.RepositoryAsync("reviews", parameters));
                case "repository.review.decide": return BeginWorkbenchOperation(async () => await repositoryAuthentication.RepositoryAsync("review", parameters));
                case "repository.bot.report": return BeginWorkbenchOperation(async () => await repositoryAuthentication.RepositoryAsync("report", parameters));
                case "repository.report.queue": return BeginWorkbenchOperation(async () => await repositoryAuthentication.RepositoryAsync("reports", parameters));
                case "repository.report.resolve": return BeginWorkbenchOperation(async () => await repositoryAuthentication.RepositoryAsync("resolveReport", parameters));
                case "repository.submission.create":
                    string content = repositoryUploadText;
                    return BeginWorkbenchOperation(async () =>
                    {
                        try { await Task.Run(() => ValidateRepositoryGbot(content)); }
                        catch (Exception) { return new JObject { ["success"] = false, ["message"] = "The selected GBot failed loading or serialization checks. Choose a compatible file." }; }
                        var result = await repositoryAuthentication.RepositoryAsync("create", parameters, content);
                        if (result.Value<bool>("success") && ReferenceEquals(repositoryUploadText, content)) repositoryUploadText = null;
                        return result;
                    });
                case "repository.submission.edit": return BeginWorkbenchOperation(async () => await repositoryAuthentication.RepositoryAsync("edit", parameters));
                case "repository.submission.validate": return BeginWorkbenchOperation(async () => await TestRepositorySubmission(parameters));
                case "repository.submission.submit": case "repository.submission.publish":
                    return BeginWorkbenchOperation(async () =>
                    {
                        var tested = await TestRepositorySubmission(parameters);
                        if (!tested.Value<bool>("success")) return tested;
                        return await repositoryAuthentication.RepositoryAsync(method.EndsWith(".publish", StringComparison.Ordinal) ? "publish" : "submit", parameters);
                    });
                case "repository.submission.withdraw": return BeginWorkbenchOperation(async () => await repositoryAuthentication.RepositoryAsync("withdraw", parameters));
                case "repository.submission.delete": return BeginWorkbenchOperation(async () => await repositoryAuthentication.RepositoryAsync("delete", parameters));
                case "repository.submission.preview": return BeginWorkbenchOperation(async () => await repositoryAuthentication.RepositoryAsync("preview", parameters));
                case "repository.bot.download": return SaveRepositoryBot(parameters);
                default: throw new ArgumentException("Unknown repository action.");
            }
        }

        private static Configuration ValidateRepositoryGbot(string text)
        {
            if (string.IsNullOrEmpty(text) || Encoding.UTF8.GetByteCount(text) > RepositoryAuthenticationService.MaximumGbotBytes) throw new InvalidOperationException("Choose a GBot file up to 4 MiB.");
            try
            {
                var configuration = JsonConvert.DeserializeObject<Configuration>(text, BotJson.CreateSettings(DefaultValueHandling.Include));
                if (configuration?.Commands == null || configuration.Commands.Count == 0 || configuration.Commands.Count > 10000)
                    throw new InvalidOperationException();
                string serialized = SerializeRepositoryGbot(configuration);
                var restored = JsonConvert.DeserializeObject<Configuration>(serialized, BotJson.CreateSettings(DefaultValueHandling.Include));
                if (restored?.Commands == null || !configuration.Commands.Select(command => command.GetType()).SequenceEqual(restored.Commands.Select(command => command.GetType()))
                    || !JToken.DeepEquals(ParseRepositoryJson(serialized), ParseRepositoryJson(SerializeRepositoryGbot(restored)))) throw new InvalidOperationException();
                return configuration;
            }
            catch (Exception) { throw new InvalidOperationException("The GBot could not be loaded and serialized with supported commands."); }
        }

        private sealed class RepositoryJsonWriter : StringWriter
        {
            private const int Maximum = RepositoryAuthenticationService.MaximumGbotBytes * 2;
            private void Check(int length) { if (GetStringBuilder().Length + length > Maximum) throw new InvalidOperationException("Serialized GBot exceeds the validation limit."); }
            public override void Write(char value) { Check(1); base.Write(value); }
            public override void Write(string value) { Check(value?.Length ?? 0); base.Write(value); }
            public override void Write(char[] buffer, int index, int count) { Check(count); base.Write(buffer, index, count); }
        }

        private static JToken ParseRepositoryJson(string text)
        {
            using (var reader = new JsonTextReader(new StringReader(text)) { MaxDepth = 128 }) return JToken.ReadFrom(reader);
        }

        private static string SerializeRepositoryGbot(Configuration configuration)
        {
            using (var writer = new RepositoryJsonWriter())
            using (var json = new JsonTextWriter(writer))
            {
                JsonSerializer.Create(BotJson.CreateSettings(DefaultValueHandling.Include)).Serialize(json, configuration);
                json.Flush(); return writer.ToString();
            }
        }

        private async Task<JObject> TestRepositorySubmission(JObject parameters)
        {
            var result = await repositoryAuthentication.RepositoryAsync("preview", parameters);
            if (!result.Value<bool>("success")) return result;
            try
            {
                string text = result["data"]?.Value<string>("content"), digest = result["data"]?.Value<string>("sha256");
                using (var hash = SHA256.Create())
                    if (BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "").ToLowerInvariant() != digest) throw new InvalidOperationException();
                var configuration = await Task.Run(() => ValidateRepositoryGbot(text));
                return new JObject { ["success"] = true, ["data"] = new JObject { ["valid"] = true, ["commands"] = configuration.Commands.Count,
                    ["checks"] = new JArray("File integrity", "Supported commands and safe loading", "Serialization round trip"), ["sha256"] = digest } };
            }
            catch (Exception) { return new JObject { ["success"] = false, ["message"] = "GBot validation failed. Check supported commands and serialization before submitting." }; }
        }

        private JToken ChooseRepositoryFile()
        {
            using (var picker = new OpenFileDialog { Filter = "Grimoire bot|*.gbot", CheckFileExists = true, Multiselect = false })
            {
                if (picker.ShowDialog(this) != DialogResult.OK) return new JObject { ["success"] = true, ["cancelled"] = true };
                string source = picker.FileName;
                return BeginWorkbenchOperation(async () => await Task.Run(() =>
                {
                try
                {
                    if (!string.Equals(Path.GetExtension(source), ".gbot", StringComparison.OrdinalIgnoreCase)
                        || new FileInfo(source).Length > RepositoryAuthenticationService.MaximumGbotBytes) throw new InvalidOperationException();
                    string text;
                    using (var reader = new StreamReader(source, new UTF8Encoding(false, true), true))
                    {
                        var bounded = new StringBuilder(); var buffer = new char[4096]; int read;
                        while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            if (bounded.Length + read > RepositoryAuthenticationService.MaximumGbotBytes) throw new InvalidOperationException();
                            bounded.Append(buffer, 0, read);
                        }
                        text = bounded.ToString();
                    }
                    var configuration = ValidateRepositoryGbot(text);
                    repositoryUploadText = text;
                    return new JObject { ["success"] = true, ["name"] = Path.GetFileName(source), ["commands"] = configuration.Commands.Count };
                }
                catch (Exception) { repositoryUploadText = null; return new JObject { ["success"] = false, ["message"] = "Choose a readable, compatible UTF-8 GBot up to 4 MiB." }; }
                }));
            }
        }

        private JToken SaveRepositoryBot(JObject parameters)
        {
            return BeginWorkbenchOperation(async () =>
            {
                var result = await repositoryAuthentication.RepositoryAsync("download", parameters);
                if (!result.Value<bool>("success")) return result;
                await Task.Run(() => WriteRepositoryBot(AppPaths.BotsDirectory, parameters.Value<string>("title"), parameters.Value<string>("id"),
                    result["data"]?.Value<string>("content"), result["data"]?.Value<string>("sha256")));
                if (!IsDisposed && IsHandleCreated) try { BeginInvoke((Action)RefreshQuickBots); } catch (InvalidOperationException) { }
                return new JObject { ["success"] = true, ["saved"] = true, ["message"] = "Saved to your local Bot folder. Open Quick Load to use it." };
            });
        }

        private static string WriteRepositoryBot(string directory, string title, string id, string text, string expected)
        {
            Guid identity;
            if (!Guid.TryParse(id, out identity)) throw new InvalidOperationException("Choose a valid repository bot.");
            ValidateRepositoryGbot(text);
            using (var hash = SHA256.Create())
                if (BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "").ToLowerInvariant() != expected)
                    throw new InvalidOperationException("The downloaded GBot failed its integrity check.");
            string name = new string((title ?? "bot").Where(ch => char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' || ch == ' ').Take(60).ToArray()).Trim();
            string stem = "Repository-" + (string.IsNullOrEmpty(name) ? "bot" : name) + "-" + identity.ToString("N").Substring(0, 8);
            string root = Path.GetFullPath(directory);
            string temporary = Path.Combine(root, ".repository-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                Directory.CreateDirectory(root);
                AtomicFile.WriteAllText(temporary, text);
                for (int attempt = 0; attempt < 100; attempt++)
                {
                    string destination = Path.Combine(root, stem + (attempt == 0 ? "" : "-" + attempt) + ".gbot");
                    try { File.Move(temporary, destination); return destination; }
                    catch (IOException) when (File.Exists(destination)) { } // Existing user files always win.
                }
                throw new IOException();
            }
            catch (Exception) { throw new InvalidOperationException("The GBot could not be saved to your local Bot folder."); }
            finally
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
