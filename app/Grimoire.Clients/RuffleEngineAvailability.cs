using Grimoire.Utils;
using Microsoft.Web.WebView2.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace Grimoire.Clients
{
    internal static class RuffleEngineAvailability
    {
        internal static bool IsRequiredRuntimeFile(string name)
        {
            return !string.IsNullOrWhiteSpace(name)
                && name.IndexOf('/') < 0
                && name.IndexOf('\\') < 0
                && !name.Contains("..")
                && RuffleRuntimeCatalog.Selected.Files.ContainsKey(name);
        }

        public static bool TryGetFailure(out string message)
        {
            string runtimeDirectory = Path.Combine(AppPaths.ApplicationDirectory, "Ruffle");
            RuffleRuntimePackage package;
            try { package = RuffleRuntimeCatalog.Selected; }
            catch (Exception exception) when (exception is TypeInitializationException || exception is InvalidOperationException)
            {
                message = "The requested Ruffle runtime is not an approved pinned package.";
                return true;
            }
            foreach (KeyValuePair<string, string> file in package.Files)
            {
                string path = Path.Combine(runtimeDirectory, file.Key);
                if (!File.Exists(path) || !HasExpectedHash(path, file.Value))
                {
                    message = "The verified Ruffle runtime is missing or invalid in this installation.";
                    return true;
                }
            }

            try
            {
                string version = CoreWebView2Environment.GetAvailableBrowserVersionString();
                if (string.IsNullOrWhiteSpace(version))
                {
                    message = "Microsoft Edge WebView2 Runtime is not installed.";
                    return true;
                }
            }
            catch
            {
                message = "Microsoft Edge WebView2 Runtime is not installed or is unavailable.";
                return true;
            }

            message = null;
            return false;
        }

        private static bool HasExpectedHash(string path, string expected)
        {
            try
            {
                using (FileStream stream = File.OpenRead(path))
                using (SHA256 algorithm = SHA256.Create())
                    return string.Equals(BitConverter.ToString(algorithm.ComputeHash(stream)).Replace("-", string.Empty), expected, StringComparison.OrdinalIgnoreCase);
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}
