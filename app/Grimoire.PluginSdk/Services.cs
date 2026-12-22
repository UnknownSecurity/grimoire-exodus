using System;
using System.Threading;
using System.Threading.Tasks;

namespace Grimoire.PluginSdk
{
    /// <summary>Optional services supplied by SDK 1.1 hosts. The 1.0 interfaces remain unchanged.</summary>
    public interface IPluginServices
    {
        CancellationToken LifetimeToken { get; }
        IGameStateService Game { get; }
        IPluginStorage Storage { get; }
    }

    public interface IGameStateService
    {
        /// <summary>Reads cached client state, without making a game bridge call.</summary>
        Task<GameSnapshot> GetSnapshotAsync(CancellationToken cancellationToken);
    }

    public sealed class GameSnapshot
    {
        public Guid? SessionId { get; set; }
        public DateTimeOffset ObservedAtUtc { get; set; }
        public bool IsReady { get; set; }
        public bool IsLoggedIn { get; set; }
        public string Engine { get; set; }
        public int? PingMilliseconds { get; set; }
        public int MapId { get; set; }
    }

    /// <summary>Plugin-owned text files. Keys are leaf names; missing reads return null.</summary>
    public interface IPluginStorage
    {
        Task<string> ReadTextAsync(string key, CancellationToken cancellationToken);
        Task WriteTextAsync(string key, string value, CancellationToken cancellationToken);
        Task DeleteAsync(string key, CancellationToken cancellationToken);
    }

    public static class PluginStorageLimits
    {
        public const int MaximumBytes = 65536;
        public const int MaximumKeyCharacters = 64;
    }
}
