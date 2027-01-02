using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using Grimoire.Utils;

namespace Grimoire.Clients
{
    public static class GameRuntimeManager
    {
        private static GameEngineKind? selected;
        private static readonly List<Task> shutdowns = new List<Task>();
        public static bool Is64BitOperatingSystem => Environment.Is64BitOperatingSystem;
        public static bool Is64BitProcess => Environment.Is64BitProcess;
        // Freeze the process's engine. Saving preferences takes effect after a full restart.
        public static GameEngineKind SelectedEngine => selected ?? (selected = Is64BitProcess ? AppPreferences.Load().GameEngine : GameEngineKind.FlashActiveX).Value;
        public static bool NativeRuffleAvailable => !TryGetNativeFailure(out string ignored);
        internal static void Initialize(GameEngineKind preference)
        {
            if (!selected.HasValue) selected = Is64BitProcess ? preference : GameEngineKind.FlashActiveX;
        }
        internal static void RegisterShutdown(Task task) { lock (shutdowns) { shutdowns.RemoveAll(t => t.IsCompleted); shutdowns.Add(task); } }
        internal static void CompleteShutdown()
        {
            Task[] pending;
            lock (shutdowns) pending = shutdowns.ToArray();
            Task.WhenAll(pending).GetAwaiter().GetResult();
        }

        public static bool TryGetNativeFailure(out string message)
        {
            if (!Is64BitProcess) { message = "This 32-bit process supports Flash only."; return true; }
            try { NativeRuffleLibrary.Get(); message = null; return false; }
            catch (Exception exception) when (exception is IOException || exception is InvalidDataException || exception is FormatException || exception is InvalidCastException || exception is UnauthorizedAccessException || exception is System.ComponentModel.Win32Exception || exception is BadImageFormatException || exception is EntryPointNotFoundException || exception is Newtonsoft.Json.JsonException)
            { message = exception.Message; return true; }
        }

        public static void ValidateSelection(GameEngineKind engine)
        {
            if (!Enum.IsDefined(typeof(GameEngineKind), engine)) throw new ArgumentException("Choose an available game runtime.");
            if (engine == GameEngineKind.Ruffle && TryGetNativeFailure(out string message)) throw new InvalidOperationException(message);
        }

        internal static bool LaunchArchitecturePeer()
        {
            if (Is64BitProcess || !Is64BitOperatingSystem || Environment.GetCommandLineArgs().Contains("--legacy-x86")) return false;
            string peer = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "x64", "Grimoire Exodus.exe");
            if (!File.Exists(peer)) return false;
            string arguments = string.Join(" ", Environment.GetCommandLineArgs().Skip(1).Select(Quote));
            Process.Start(new ProcessStartInfo(peer, arguments) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(peer) });
            return true;
        }

        internal static string RestartArguments()
        {
            return string.Join(" ", Environment.GetCommandLineArgs().Skip(1)
                .Where(value => value != "--native-ruffle" && value != "--flash").Select(Quote));
        }

        private static string Quote(string value)
        {
            var result = new System.Text.StringBuilder("\"");
            int slashes = 0;
            foreach (char character in value)
            {
                if (character == '\\') { slashes++; continue; }
                result.Append('\\', character == '"' ? slashes * 2 + 1 : slashes);
                result.Append(character); slashes = 0;
            }
            return result.Append('\\', slashes * 2).Append('"').ToString();
        }

    }
}
