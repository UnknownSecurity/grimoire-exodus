using Grimoire.Utils;
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Newtonsoft.Json.Linq;
using System.Security.Cryptography;

internal static class UpdateServiceSmoke
{
    private const string Digest = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    private static int Main()
    {
        try
        {
            Version parsed;
            if (!UpdateService.TryParseReleaseVersion("v1.2.3-beta.1", out parsed)
                || parsed != new Version(1, 2, 3, 0))
            {
                return Fail("Prerelease version parsing failed.");
            }

            string releases = "["
                + Release("v9.0.0", "../Grimoire-Exodus-Portable-9.0.0.zip", "Grimoire-Exodus-Portable-9.0.0.zip", Digest, false)
                + "," + Release("v8.0.0", "Grimoire-Exodus-Portable-8.0.0.zip", "Grimoire-Exodus-Portable-8.0.0.zip", null, false)
                + "," + Release("v2.0.0", "Grimoire-Exodus-Portable-2.0.0.zip", "Grimoire-Exodus-Portable-2.0.0.zip", Digest, true)
                + "," + Release("v1.2.0-beta.1", "Grimoire-Exodus-Portable-1.2.0.zip", "Grimoire-Exodus-Portable-1.2.0.zip", Digest, false)
                + "," + Release("v1.1.0", "Grimoire-Exodus-Portable-1.1.0.zip", "Grimoire-Exodus-Portable-1.1.0.zip", Digest, false)
                + "]";

            UpdateRelease update = UpdateService.SelectUpdate(releases, new Version(1, 1, 0, 0));
            if (update != null)
                return Fail("A prerelease was offered to the stable update channel.");

            update = UpdateService.SelectUpdate(releases, new Version(1, 1, 0, 0), true);
            if (update == null || update.Version != new Version(1, 2, 0, 0))
                return Fail("The newest valid prerelease was not selected for the prerelease channel.");
            if (!update.IsPrerelease || update.PortableAsset == null)
                return Fail("The prerelease or portable asset metadata was not retained.");

            UpdateRelease equalVersion = UpdateService.SelectUpdate(
                "[" + Release("v1.1.0", "Grimoire-Exodus-Portable-1.1.0.zip", "Grimoire-Exodus-Portable-1.1.0.zip", Digest, false) + "]",
                new Version(1, 1, 0, 0));
            if (equalVersion != null)
                return Fail("An equal release version was incorrectly offered as an update.");

            UpdateRelease patchUpgrade = UpdateService.SelectUpdate(
                "[" + Release("v1.10.1", "Grimoire-Exodus-Portable-1.10.1.zip", "Grimoire-Exodus-Portable-1.10.1.zip", Digest, false) + "]",
                new Version(1, 10, 0, 0), false);
            if (patchUpgrade == null || patchUpgrade.Version != new Version(1, 10, 1, 0)
                || patchUpgrade.IsPrerelease || patchUpgrade.IsRefresh)
                return Fail("Existing v1.10.0 clients were not offered the stable v1.10.1 upgrade.");

            IList<UpdateRelease> stableReleases = UpdateService.ParseAvailableReleases(releases, false);
            if (stableReleases.Count != 1 || stableReleases[0].Version != new Version(1, 1, 0, 0))
                return Fail("The stable version list did not retain the verified older release.");

            IList<UpdateRelease> allReleases = UpdateService.ParseAvailableReleases(releases, true);
            if (allReleases.Count != 2
                || allReleases[0].Version != new Version(1, 2, 0, 0)
                || allReleases[1].Version != new Version(1, 1, 0, 0))
            {
                return Fail("Verified releases were not returned in descending version order.");
            }

            VerifyVersionAwarePayloadValidation();
            VerifyReleaseRefresh(true);
            VerifyReleaseRefresh(false);
            VerifyLinuxPackageUpdateBoundary();

            Console.WriteLine("GitHub release selection and validation passed.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    private static void VerifyLinuxPackageUpdateBoundary()
    {
        string previous = Environment.GetEnvironmentVariable("GRIMOIRE_LINUX_PACKAGE");
        try
        {
            Environment.SetEnvironmentVariable("GRIMOIRE_LINUX_PACKAGE", "1");
            bool prepareBlocked = false;
            bool launchBlocked = false;
            try
            {
                UpdateService.PrepareUpdateAsync(new UpdateRelease(), null,
                    System.Threading.CancellationToken.None).GetAwaiter().GetResult();
            }
            catch (InvalidOperationException exception)
            {
                prepareBlocked = exception.Message.Contains("Linux");
            }
            try { UpdateService.LaunchUpdater(new PreparedUpdate(), 0); }
            catch (InvalidOperationException exception)
            {
                launchBlocked = exception.Message.Contains("Linux");
            }
            if (!prepareBlocked || !launchBlocked)
                throw new InvalidOperationException("Linux packages must not prepare or launch Windows updates.");
        }
        finally { Environment.SetEnvironmentVariable("GRIMOIRE_LINUX_PACKAGE", previous); }
    }

    private static void VerifyVersionAwarePayloadValidation()
    {
        MethodInfo validate = typeof(UpdateService).GetMethod(
            "ValidatePayload",
            BindingFlags.Static | BindingFlags.NonPublic);
        if (validate == null)
            throw new InvalidOperationException("The portable payload validator was not found.");

        string directory = Path.Combine(Path.GetTempPath(), "grimoire-version-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            foreach (string file in new[]
            {
                "Grimoire Exodus.exe",
                "Grimoire.Updater.exe",
                "Flash.ocx",
                "grimoire-exodus.swf"
            })
            {
                File.WriteAllText(Path.Combine(directory, file), string.Empty);
            }

            bool legacyValid = (bool)validate.Invoke(null, new object[] { directory, new Version(1, 4, 0, 0) });
            bool currentValid = (bool)validate.Invoke(null, new object[] { directory, new Version(1, 5, 0, 0) });
            if (!legacyValid || currentValid)
                throw new InvalidOperationException("Version-aware portable payload validation is not enforced.");
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    private static void VerifyReleaseRefresh(bool prerelease)
    {
        string directory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "refresh-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(directory, "Resources", "Shell"));
        try
        {
            string version = UpdateService.CurrentDisplayVersion;
            JObject releaseJson = JObject.Parse(Release("v" + version, "Grimoire-Exodus-Portable-" + version + ".zip",
                "Grimoire-Exodus-Portable-" + version + ".zip", Digest, false));
            releaseJson["prerelease"] = prerelease;
            var assets = (JArray)releaseJson["assets"];
            foreach (string name in new[] { "Grimoire-Exodus-Setup-" + version + ".msi", "Grimoire-Exodus-Build-" + version + ".json" })
            {
                JObject asset = (JObject)assets[0].DeepClone();
                asset["name"] = name;
                asset["browser_download_url"] = "https://github.com/UnknownSecurity/grimoire-exodus/releases/download/v" + version + "/" + name;
                assets.Add(asset);
            }
            string json = new JArray(releaseJson).ToString();
            var release = UpdateService.ParseAvailableReleases(json, true)[0];
            if (release.BuildManifestAsset == null || !UpdateService.IsInstalledRelease(release)
                || UpdateService.ParseAvailableReleases(json, false).Count != (prerelease ? 0 : 1))
                throw new Exception("An unverified equal-version release bypassed installation or channel gating.");
            var files = new JObject();
            foreach (string name in new[] { "Grimoire Exodus.exe", "grimoire-exodus.swf", "Grimoire.PluginSdk.dll", "Resources/Shell/index.html" })
            {
                string path = Path.Combine(directory, name.Replace('/', Path.DirectorySeparatorChar));
                File.WriteAllText(path, "synthetic-build");
                using (var hash = SHA256.Create()) files[name] = BitConverter.ToString(hash.ComputeHash(File.ReadAllBytes(path))).Replace("-", "").ToLowerInvariant();
            }
            var manifest = JObject.FromObject(new { schemaVersion = 1, version = version,
                portableSha256 = Digest, installerSha256 = Digest, files = files });
            files = (JObject)manifest["files"];
            MethodInfo apply = typeof(UpdateService).GetMethod("ApplyBuildManifest", BindingFlags.Static | BindingFlags.NonPublic);
            Action verify = () => apply.Invoke(null, new object[] { release, manifest.ToString(), directory });
            verify();
            if (release.IsRefresh || !UpdateService.IsInstalledRelease(release)) throw new Exception("Matching build caused a refresh loop.");
            foreach (var file in files.Properties())
            {
                string path = Path.Combine(directory, file.Name.Replace('/', Path.DirectorySeparatorChar));
                File.WriteAllText(path, "synthetic-refreshed-build"); verify();
                if (!release.IsRefresh || UpdateService.IsInstalledRelease(release)) throw new Exception("Changed application content remained blocked as installed.");
                File.WriteAllText(path, "synthetic-build"); verify();
                if (release.IsRefresh) throw new Exception("Refresh remained offered after installing matching content.");
            }
            Action reject = () =>
            {
                try { verify(); }
                catch (TargetInvocationException exception) { if (exception.InnerException is InvalidDataException && !release.IsRefresh) return; throw; }
                throw new Exception("Invalid build metadata authorized a refresh.");
            };
            string mainPath = Path.Combine(directory, "Grimoire Exodus.exe");
            File.WriteAllText(mainPath, "synthetic-refreshed-build"); verify();
            if (!release.IsRefresh) throw new Exception("The stale metadata fixture did not start as a valid refresh.");
            manifest["portableSha256"] = new string('b', 64); reject(); manifest["portableSha256"] = Digest;
            File.WriteAllText(mainPath, "synthetic-build");
            manifest["installerSha256"] = new string('b', 64); reject(); manifest["installerSha256"] = Digest;
            manifest["version"] = "9.9.9"; reject(); manifest["version"] = version;
            manifest["schemaVersion"] = 99; reject(); manifest["schemaVersion"] = 1;
            files["../private.json"] = Digest; reject(); files.Remove("../private.json");
            string saved = (string)files["Grimoire Exodus.exe"];
            files["Grimoire Exodus.exe"] = "invalid"; reject(); files["Grimoire Exodus.exe"] = saved;
            File.Delete(Path.Combine(directory, "grimoire-exodus.swf")); verify();
            if (!release.IsRefresh) throw new Exception("Missing application file was not refreshable.");
        }
        finally { Directory.Delete(directory, true); }
    }

    private static string Release(
        string tag,
        string assetName,
        string downloadName,
        string digest,
        bool draft)
    {
        string digestJson = digest == null ? "null" : "\"sha256:" + digest + "\"";
        return "{\"tag_name\":\"" + tag
            + "\",\"name\":\"" + tag
            + "\",\"draft\":" + draft.ToString().ToLowerInvariant()
            + ",\"prerelease\":" + tag.Contains("-").ToString().ToLowerInvariant()
            + ",\"html_url\":\"https://github.com/UnknownSecurity/grimoire-exodus/releases/tag/" + tag
            + "\",\"assets\":[{\"name\":\"" + assetName
            + "\",\"browser_download_url\":\"https://github.com/UnknownSecurity/grimoire-exodus/releases/download/"
            + tag + "/" + downloadName
            + "\",\"digest\":" + digestJson
            + ",\"size\":1024}]}";
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 2;
    }
}
