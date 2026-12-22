using System;
using System.Threading;
using System.Threading.Tasks;

namespace Grimoire.PluginSdk
{
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class PluginEntryAttribute : Attribute { }

    public interface IPlugin : IDisposable
    {
        string Name { get; }
        string Author { get; }
        string Description { get; }
        void Initialize(IPluginContext context);
        Task RunAsync(CancellationToken cancellationToken);
        Task TestAsync(CancellationToken cancellationToken);
    }

    public abstract class PluginBase : IPlugin
    {
        protected IPluginContext Context { get; private set; }
        public abstract string Name { get; }
        public virtual string Author => "Community";
        public virtual string Description => Name;
        public virtual void Initialize(IPluginContext context)
        {
            Context = context ?? throw new ArgumentNullException(nameof(context));
        }
        public abstract Task RunAsync(CancellationToken cancellationToken);
        public virtual Task TestAsync(CancellationToken cancellationToken)
        {
            throw new NotSupportedException("Override TestAsync to add a plugin self-test. No test was run.");
        }
        public virtual void Dispose() { }
    }

    public interface IPluginContext
    {
        string ApiVersion { get; }
        bool IsTestMode { get; }
        Guid? SessionId { get; }
        string DataDirectory { get; }
        IBotService Bot { get; }
        void Log(string message);
        Task DelayAsync(int milliseconds, CancellationToken cancellationToken);
    }

    public interface IBotService
    {
        Task<BotSnapshot> GetSnapshotAsync();
        Task LoadAsync(string path);
        Task StartAsync();
        Task StopAsync();
        Task PauseAsync();
        Task ResumeAsync();
    }

    public sealed class BotSnapshot
    {
        public DateTimeOffset ObservedAtUtc { get; set; }
        public bool IsReady { get; set; }
        public Guid? SessionId { get; set; }
        public string Name { get; set; }
        public bool IsRunning { get; set; }
        public int CommandIndex { get; set; }
        public int CommandCount { get; set; }
        public bool IsLoggedIn { get; set; }
    }
}
