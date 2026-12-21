using Grimoire.Utils;
using Newtonsoft.Json.Linq;
using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;

internal static class RepositoryAuthenticationSmoke
{
    private static int Main(string[] args)
    {
        try { RunAsync(args.Length > 0 && args[0] == "--live").GetAwaiter().GetResult(); return 0; }
        catch { Console.Error.WriteLine("FAIL: repository authentication smoke test. No credentials or provider responses were logged."); return 1; }
    }

    private static async Task RunAsync(bool live)
    {
        TestNativeFileValidation();
        using (var service = new RepositoryAuthenticationService())
        {
            Assert(!(await service.StateAsync()).Value<bool>("authenticated"));
            Assert(!(await service.LoginAsync("invalid", "secret")).Value<bool>("success"));
            Assert(!(await service.RegisterAsync("invalid", "short", "bad handle")).Value<bool>("success"));
            Console.WriteLine("PASS: native signed-out state and input validation");
            if (!live) return;
            // Synthetic credentials arrive on stdin, never command arguments or diagnostics.
            var fixture = JObject.Parse(Console.ReadLine());
            string email = fixture.Value<string>("email"), password = fixture.Value<string>("password");
            var registered = await service.RegisterAsync(email, password, "SyntheticNativeFixture");
            Assert(registered.Value<bool>("success") && registered.Value<bool>("authenticated"));
            CheckSafeState(registered);
            var state = await service.StateAsync();
            Assert(state.Value<bool>("authenticated") && state.Value<string>("role") == "contributor");
            CheckSafeState(state);
            Console.WriteLine("PASS: native registration and backend-verified contributor session");
            var profile = await service.RepositoryAsync("profile", new JObject());
            Assert(profile.Value<bool>("success") && profile["data"].Value<int>("points") == 0 && profile["data"].Value<bool>("own"));
            Guid publicProfileId;
            Assert(Guid.TryParse(profile["data"].Value<string>("id"), out publicProfileId));
            foreach (var field in ((JObject)profile["data"]).Properties())
                Assert(field.Name != "email" && field.Name != "user_id" && field.Name != "password" && field.Name != "token");
            Assert((await service.RepositoryAsync("catalog", new JObject())).Value<bool>("success"));
            Assert((await service.RepositoryAsync("mine", new JObject())).Value<bool>("success"));
            Assert(!(await service.RepositoryAsync("reviews", new JObject())).Value<bool>("success"));
            string content = "{\"Commands\":[{\"$type\":\"Grimoire.Botting.Commands.Misc.CmdDelay, Grimoire\",\"Delay\":321}]}\r\n";
            var metadata = new JObject { { "title", "Synthetic native repository fixture" }, { "description", "Synthetic fixture for native integration verification." },
                { "category", "utility" }, { "license", "CC0-1.0" }, { "rightsConfirmed", true } };
            var created = await service.RepositoryAsync("create", metadata, content);
            Assert(created.Value<bool>("success"));
            var ownVote = await service.RepositoryAsync("upvote", new JObject { { "id", created["data"].Value<string>("bot_id") } });
            Assert(!ownVote.Value<bool>("success") && ownVote.Value<string>("message").Contains("own bot"));
            Console.WriteLine("PASS: native contributor profile and backend self-upvote denial");
            var item = new JObject { { "id", created["data"].Value<string>("id") } };
            var preview = await service.RepositoryAsync("preview", item);
            Assert(preview.Value<bool>("success") && preview["data"].Value<string>("content") == content);
            Assert((await service.RepositoryAsync("submit", item)).Value<bool>("success"));
            Assert(!(await service.RepositoryAsync("publish", item)).Value<bool>("success"));
            Assert((await service.RepositoryAsync("withdraw", item)).Value<bool>("success"));
            var filter = new JObject { { "status", "withdrawn" }, { "query", "Synthetic native repository fixture" }, { "limit", 12 }, { "sort", "oldest" } };
            var listing = await service.RepositoryAsync("mine", filter);
            Assert(listing.Value<bool>("success") && ((JArray)listing["data"]["submissions"]).Count == 1);
            var deleted = await service.RepositoryAsync("delete", item);
            Assert(deleted.Value<bool>("success") && deleted["data"].Value<bool>("deleted") && !deleted["data"].Value<bool>("storagePending"));
            listing = await service.RepositoryAsync("mine", filter);
            Assert(listing.Value<bool>("success") && ((JArray)listing["data"]["submissions"]).Count == 0);
            Assert(!(await service.RepositoryAsync("preview", item)).Value<bool>("success"));
            Console.WriteLine("PASS: native catalog, filters, private upload/preview/submit/withdraw/delete and privileged publication denial against deployed Neon");
            Assert(!(await service.LogoutAsync()).Value<bool>("authenticated"));
            Assert(!(await service.StateAsync()).Value<bool>("authenticated"));
            var wrong = await service.LoginAsync(email, "wrong-password-for-test");
            Assert(!wrong.Value<bool>("success") && !wrong.Value<bool>("authenticated"));
            CheckSafeState(wrong);
            Console.WriteLine("PASS: native sign-out and invalid password denial");
            var login = await service.LoginAsync(email, password);
            Assert(login.Value<bool>("authenticated")); CheckSafeState(login);
            Assert((await service.StateAsync()).Value<bool>("authenticated"));
            Assert(!(await service.LogoutAsync()).Value<bool>("authenticated"));
            Console.WriteLine("PASS: native login, session restoration, sign-out, and secret-free UI response contract");
        }
    }
    private static void TestNativeFileValidation()
    {
        var assembly = typeof(RepositoryAuthenticationService).Assembly;
        var validate = assembly.GetType("Grimoire.UI.Root").GetMethod("ValidateRepositoryGbot", BindingFlags.NonPublic | BindingFlags.Static);
        string text = "{\"Commands\":[{\"$type\":\"Grimoire.Botting.Commands.Misc.CmdDelay, Grimoire\",\"Delay\":321}]}\r\n";
        Assert(validate.Invoke(null, new object[] { text }) != null);
        foreach (string invalid in new[] {
            "{\"Commands\":[{\"$type\":\"System.Diagnostics.Process, System\"}]}",
            "{\"Commands\":[{\"$type\":\"Grimoire.Botting.Commands.Misc.CmdDelay, Grimoire\",\"Delay\":\"not-an-integer\"}]}" })
        {
            bool rejected = false;
            try { validate.Invoke(null, new object[] { invalid }); }
            catch (TargetInvocationException) { rejected = true; }
            Assert(rejected);
        }
        string destination = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "repository-atomic-" + Guid.NewGuid().ToString("N") + ".tmp");
        var write = assembly.GetType("Grimoire.Utils.AtomicFile").GetMethod("WriteAllText", BindingFlags.Public | BindingFlags.Static);
        try
        {
            write.Invoke(null, new object[] { destination, "old" });
            write.Invoke(null, new object[] { destination, text });
            Assert(Convert.ToBase64String(File.ReadAllBytes(destination)) == Convert.ToBase64String(new UTF8Encoding(false).GetBytes(text)));
        }
        finally { if (File.Exists(destination)) File.Delete(destination); }
        Console.WriteLine("PASS: native safe GBot binder and exact-byte atomic replacement");
    }
    private static void CheckSafeState(JObject state)
    {
        foreach (var property in state.Properties())
            Assert(property.Name == "success" || property.Name == "authenticated" || property.Name == "displayName"
                || property.Name == "role" || property.Name == "canSelfPublish" || property.Name == "message" || property.Name == "code");
    }
    private static void Assert(bool condition) { if (!condition) throw new InvalidOperationException("Assertion failed."); }
}
