using System.Collections.Generic;

namespace Skua.Core.Interfaces
{
    public class ManagedAccount
    {
        public ManagedAccount(string username, string password, string displayName, List<string> tags)
        {
            Username = username;
            Password = password;
            DisplayName = displayName;
            Tags = tags;
        }

        public string Username { get; }
        public string Password { get; }
        public string DisplayName { get; }
        public List<string> Tags { get; }
    }
}
