using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Grimoire.SkuaScripting;
using Grimoire.Utils;
using Skua.Core.Backends;
using Skua.Core.Interfaces;
using Skua.Core.Models;
using Skua.Core.Options;
using Skua.Core.Scripts;

namespace Grimoire.SkuaIntegration
{
    /// <summary>
    /// Grimoire icindeki Skua betik yasam dongusu:
    /// 1) <see cref="Prepare"/>: betigi CALISTIRMADAN meta + Option alanlarini okur ve Bot.Config'e yukler.
    /// 2) Host kendi secenek arayuzunu gosterir, <see cref="SetOptionValue"/> + <see cref="SaveOptions"/> ile kaydeder.
    /// 3) <see cref="RunAsync"/>: betigi Roslyn ile bellek icinde derler ve ScriptMain(bot) cagirir.
    /// 4) <see cref="Stop"/>: isbirlikci durdurma (Bot.Stop -> ShouldExit); log akisi LogReceived olayina gider.
    /// </summary>
    public sealed class SkuaScriptHost
    {
        private sealed class HostScriptInterface : ScriptInterface
        {
            public HostScriptInterface(ISkuaBackend backend)
                : base(backend)
            {
                // Her calistirma temiz ShouldExit ile baslar ve scriptlerin gordugu
                // IScriptInterface.Instance guncel oturumu gosterir.
                Instance = this;
            }
        }

        private readonly SkuaScriptRunner _runner = new SkuaScriptRunner();
        private CancellationTokenSource _runCancellation;

        public SkuaScriptHost(string scriptsRoot = null, string dataRoot = null)
        {
            Backend = new GrimoireSkuaBackend();
            ClientFileSources.RootDirectory = string.IsNullOrWhiteSpace(dataRoot)
                ? Path.Combine(AppPaths.DataDirectory, "Skua")
                : Path.GetFullPath(dataRoot);
            ScriptsRoot = string.IsNullOrWhiteSpace(scriptsRoot)
                ? ClientFileSources.SkuaScriptsDIR
                : Path.GetFullPath(scriptsRoot);

            CreateBot();
            Backend.RestartHandler = RestartAsync;
            IScriptInterface.LogSink = OnLog;
        }

        public GrimoireSkuaBackend Backend { get; private set; }

        public ScriptInterface Bot { get; private set; }

        public ScriptOptionContainer Config { get; private set; }

        public ScriptMetadata Metadata { get; private set; }

        public List<ScriptOptionDefinition> Definitions { get; private set; }

        public List<ScriptOptionDefinition> Unsupported { get; private set; }

        public string ScriptPath { get; private set; }

        public string ScriptsRoot { get; set; }

        public bool IsRunning { get; private set; }

        public string LastError { get; private set; }

        /// <summary>Betikten gelen her Bot.Log satiri (UI thread'ine host tasir).</summary>
        public event Action<string> LogReceived;

        /// <summary>Calisma durumu degistiginde tetiklenir (parametre: calisiyor mu).</summary>
        public event Action<bool> RunningChanged;

        /// <summary>Betigi calistirmadan meta + option bilgisini okur ve Bot.Config'e uygular.</summary>
        public ScriptLoadResult Prepare(string scriptPath)
        {
            if (IsRunning)
                throw new InvalidOperationException("Betik calisirken yeni betik yuklenemez; once durdurun.");

            if (string.IsNullOrWhiteSpace(scriptPath))
                throw new ArgumentException("Betik yolu bos olamaz.", nameof(scriptPath));

            string fullPath = Path.GetFullPath(scriptPath);
            if (!File.Exists(fullPath))
                throw new FileNotFoundException("Betik dosyasi bulunamadi.", fullPath);

            CreateBot();
            ScriptPath = fullPath;
            Config.Storage = Path.Combine(ClientFileSources.SkuaOptionsDIR, SafeFileName(Path.GetFileNameWithoutExtension(fullPath)) + ".json");

            ScriptLoadResult result = ScriptLoader.LoadFile(ScriptPath, Config, true);
            Metadata = result.Metadata;
            Definitions = result.Definitions ?? new List<ScriptOptionDefinition>();
            Unsupported = result.Unsupported ?? new List<ScriptOptionDefinition>();
            Backend.LoadedScript = Path.GetFileName(ScriptPath);
            Backend.CompiledScript = string.Empty;
            LastError = null;
            return result;
        }

        public object GetOptionValue(IOption option)
        {
            if (option == null)
                return null;

            IOptionValue value = option as IOptionValue;
            return value != null ? value.GetOptionValue() : option.DefaultValue;
        }

        public void SetOptionValue(IOption option, object value)
        {
            if (option == null)
                return;

            IOptionValue target = option as IOptionValue;
            if (target != null)
                target.SetOptionValue(value);
        }

        public void SaveOptions()
        {
            if (Config != null)
                Config.Save();
        }

        /// <summary>Betigi derler (calistirmadan); tanilamalari dondurur.</summary>
        public SkuaScriptBuildResult Compile()
        {
            if (string.IsNullOrEmpty(ScriptPath))
                throw new InvalidOperationException("Once bir betik secin.");

            SkuaScriptBuildResult build = _runner.Compile(ScriptPath, ScriptsRoot);
            Backend.CompiledScript = build.Success ? Path.GetFileName(ScriptPath) : string.Empty;
            return build;
        }

        /// <summary>Betigi derler ve arka plan gorevinde calistirir. Hata LastError'a yazilir.</summary>
        public async Task<bool> RunAsync()
        {
            if (IsRunning)
                return false;
            if (string.IsNullOrEmpty(ScriptPath))
                throw new InvalidOperationException("Once bir betik secin.");

            if (Bot.ShouldExit)
            {
                // Onceki calistirma durdurulmus; temiz oturum ve kayitli seceneklerle yeniden hazirla.
                Prepare(ScriptPath);
            }

            LastError = null;
            IsRunning = true;
            _runCancellation = new CancellationTokenSource();
            CancellationToken token = _runCancellation.Token;
            RaiseRunningChanged(true);

            try
            {
                await Task.Run(() => _runner.Run(ScriptPath, ScriptsRoot, Bot, token), token).ConfigureAwait(false);
                return true;
            }
            catch (OperationCanceledException)
            {
                LastError = "Betik iptal edildi.";
                return false;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return false;
            }
            finally
            {
                IsRunning = false;
                CancellationTokenSource cancellation = _runCancellation;
                _runCancellation = null;
                if (cancellation != null)
                    cancellation.Dispose();
                RaiseRunningChanged(false);
            }
        }

        /// <summary>Calisan betigi isbirlikci olarak durdurur (Bot.Stop -> ShouldExit).</summary>
        public void Stop()
        {
            ScriptInterface bot = Bot;
            if (bot != null)
                bot.Stop();

            CancellationTokenSource cancellation = _runCancellation;
            if (cancellation != null && IsRunning)
            {
                try
                {
                    cancellation.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }

        /// <summary>Durdurup yeniden calistirir (IScriptStatus.RestartScriptAsync karsiligi).</summary>
        public async Task RestartAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (IsRunning)
            {
                Stop();
                int waited = 0;
                while (IsRunning && waited < 10000)
                {
                    await Task.Delay(100, token).ConfigureAwait(false);
                    waited += 100;
                }
            }

            token.ThrowIfCancellationRequested();
            if (!string.IsNullOrEmpty(ScriptPath))
                await RunAsync().ConfigureAwait(false);
        }

        private void CreateBot()
        {
            Bot = new HostScriptInterface(Backend);
            Config = (ScriptOptionContainer)Bot.Config;
            Metadata = new ScriptMetadata();
            Definitions = new List<ScriptOptionDefinition>();
            Unsupported = new List<ScriptOptionDefinition>();
            IScriptInterface.LogSink = OnLog;
        }

        private void OnLog(string line)
        {
            Action<string> handler = LogReceived;
            if (handler != null)
                handler(line);
        }

        private void RaiseRunningChanged(bool running)
        {
            Action<bool> handler = RunningChanged;
            if (handler != null)
                handler(running);
        }

        private static string SafeFileName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return "script";

            char[] invalid = Path.GetInvalidFileNameChars();
            return new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        }
    }
}
