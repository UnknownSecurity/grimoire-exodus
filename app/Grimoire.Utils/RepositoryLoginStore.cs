using Newtonsoft.Json.Linq;
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Grimoire.Utils
{
    // Opt-in credentials only. Repository cookies and JWTs are never persisted.
    internal sealed class RepositoryLoginStore
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Grimoire Exodus repository login v1");
        private readonly string path;
        internal RepositoryLoginStore(string path) { this.path = path; }
        internal sealed class Login { internal string Email, Password; }

        internal Login Load()
        {
            try
            {
                if (!File.Exists(path) || new FileInfo(path).Length > 16384) return null;
                var json = JObject.Parse(File.ReadAllText(path));
                if (json.Value<int?>("version") != 1) return null;
                byte[] clear = ProtectedData.Unprotect(Convert.FromBase64String(json.Value<string>("protectedLogin")), Entropy, DataProtectionScope.CurrentUser);
                try
                {
                    var value = JObject.Parse(Encoding.UTF8.GetString(clear));
                    string email = value.Value<string>("email"), password = value.Value<string>("password");
                    if (string.IsNullOrWhiteSpace(email) || email.Length > 254 || string.IsNullOrEmpty(password) || password.Length > 128) return null;
                    return new Login { Email = email, Password = password };
                }
                finally { Array.Clear(clear, 0, clear.Length); }
            }
            catch { return null; } // Missing, damaged or different-Windows-user data requires a fresh login.
        }

        internal void Save(string email, string password)
        {
            email = (email ?? string.Empty).Trim();
            if (email.Length == 0 || email.Length > 254 || string.IsNullOrEmpty(password) || password.Length > 128)
                throw new ArgumentException("Enter a valid repository login.");
            byte[] clear = Encoding.UTF8.GetBytes(new JObject { ["email"] = email, ["password"] = password }.ToString());
            try
            {
                string blob = Convert.ToBase64String(ProtectedData.Protect(clear, Entropy, DataProtectionScope.CurrentUser));
                AtomicFile.WriteAllText(path, new JObject { ["version"] = 1, ["protectedLogin"] = blob }.ToString());
            }
            finally { Array.Clear(clear, 0, clear.Length); }
        }

        internal void Forget() { if (File.Exists(path)) File.Delete(path); }
    }
}
