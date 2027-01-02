using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Grimoire.Utils;
using Newtonsoft.Json.Linq;

namespace Grimoire.Clients
{
    // The ABI is implemented by native-runtime/exodus-runtime.patch, not stock Ruffle.
    // Keep the module loaded until process exit: Rust owns process-wide GPU/allocator state.
    internal sealed class NativeRuffleLibrary
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void Ready(UIntPtr context, ulong window);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate IntPtr ExternalCall(UIntPtr context, IntPtr name, IntPtr arguments, byte needsReturn);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate uint AbiVersion();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate IntPtr StartEngine(ulong parent, IntPtr data, IntPtr swf, IntPtr baseUrl, IntPtr spoofUrl, uint width, uint height, Ready ready, ExternalCall callback, UIntPtr context);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate IntPtr CallEngine(IntPtr engine, IntPtr function, IntPtr arguments, uint timeout, out uint status);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate uint EngineState(IntPtr engine);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int ResizeEngine(IntPtr engine, uint width, uint height);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int SetQualityEngine(IntPtr engine, IntPtr quality);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int SetFlagEngine(IntPtr engine, byte value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void ShutdownEngine(IntPtr engine);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate IntPtr AllocateString(IntPtr bytes, UIntPtr length);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void FreeString(IntPtr value);

        private static readonly object Sync = new object();
        private static NativeRuffleLibrary instance;
        private readonly IntPtr module;
        internal readonly StartEngine Start;
        internal readonly CallEngine Call;
        internal readonly EngineState State;
        internal readonly ResizeEngine Resize;
        internal readonly SetQualityEngine SetQuality;
        internal readonly SetFlagEngine SetMinimized;
        internal readonly SetFlagEngine FreeMemory;
        internal readonly SetFlagEngine SetTheme;
        internal readonly ShutdownEngine Shutdown;
        internal readonly AllocateString Allocate;
        internal readonly FreeString Free;

        private NativeRuffleLibrary(string path)
        {
            module = LoadLibraryEx(path, IntPtr.Zero, 0x100 | 0x1000);
            if (module == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "The native Ruffle DLL or a required Windows dependency could not be loaded.");
            try
            {
                if (Export<AbiVersion>("exodus_engine_abi_version")() != 2) throw new InvalidDataException("Unsupported native Ruffle ABI.");
                Start = Export<StartEngine>("exodus_engine_start");
                Call = Export<CallEngine>("exodus_engine_call");
                State = Export<EngineState>("exodus_engine_state");
                Resize = Export<ResizeEngine>("grim_engine_resize");
                SetQuality = Export<SetQualityEngine>("grim_engine_set_quality");
                SetMinimized = Export<SetFlagEngine>("grim_engine_set_minimized");
                FreeMemory = Export<SetFlagEngine>("grim_engine_free_memory");
                // Additive ABI 2 capability; older compatible engines can still load.
                IntPtr theme = GetProcAddress(module, "exodus_engine_set_theme");
                if (theme != IntPtr.Zero) SetTheme = Marshal.GetDelegateForFunctionPointer(theme, typeof(SetFlagEngine)) as SetFlagEngine;
                Shutdown = Export<ShutdownEngine>("grim_engine_shutdown");
                Allocate = Export<AllocateString>("grim_engine_alloc_string");
                Free = Export<FreeString>("grim_engine_free_string");
            }
            catch { FreeLibrary(module); throw; }
        }

        internal static NativeRuffleLibrary Get()
        {
            lock (Sync)
            {
                if (instance != null) return instance;
                if (!Environment.Is64BitProcess) throw new PlatformNotSupportedException("Native Ruffle requires a 64-bit application process.");
                string directory = Path.Combine(AppPaths.ApplicationDirectory, "RuffleNative");
                string path = Path.Combine(directory, "exodus_ruffle.dll");
                if (!File.Exists(path)) throw new FileNotFoundException("The native Ruffle runtime is missing. Repair this installation.");
                JObject catalog = JObject.Parse(File.ReadAllText(Path.Combine(directory, "runtime.json")));
                if ((int?)catalog["abi"] != 2 || (string)catalog["architecture"] != "x64") throw new InvalidDataException("Invalid native Ruffle runtime catalog.");
                using (FileStream stream = File.OpenRead(path))
                using (SHA256 hash = SHA256.Create())
                {
                    string actual = BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "");
                    if (!string.Equals(actual, (string)catalog["sha256"], StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Native Ruffle runtime verification failed.");
                }
                ValidateX64Image(path);
                return instance = new NativeRuffleLibrary(path);
            }
        }

        internal static void ValidateX64Image(string path)
        {
            using (var reader = new BinaryReader(File.OpenRead(path)))
            {
                if (reader.ReadUInt16() != 0x5a4d || reader.BaseStream.Length < 64) throw new InvalidDataException("Invalid native runtime image.");
                reader.BaseStream.Position = 0x3c;
                int offset = reader.ReadInt32();
                if (offset < 64 || offset > reader.BaseStream.Length - 24) throw new InvalidDataException("Invalid native runtime image.");
                reader.BaseStream.Position = offset;
                if (reader.ReadUInt32() != 0x4550 || reader.ReadUInt16() != 0x8664) throw new InvalidDataException("The native Ruffle runtime must be an x64 Windows DLL.");
            }
        }

        private T Export<T>(string name) where T : class
        {
            IntPtr address = GetProcAddress(module, name);
            if (address == IntPtr.Zero) throw new EntryPointNotFoundException("The native Ruffle runtime does not implement the required ABI: " + name);
            return Marshal.GetDelegateForFunctionPointer(address, typeof(T)) as T;
        }

        internal static string ReadUtf8(IntPtr pointer)
        {
            if (pointer == IntPtr.Zero) return null;
            int length = 0;
            const int maximum = 4 * 1024 * 1024;
            while (length < maximum && Marshal.ReadByte(pointer, length) != 0) length++;
            if (length == maximum) throw new InvalidDataException("Native bridge response exceeded its limit.");
            byte[] bytes = new byte[length];
            Marshal.Copy(pointer, bytes, 0, length);
            return Encoding.UTF8.GetString(bytes);
        }

        internal sealed class Utf8 : IDisposable
        {
            internal IntPtr Pointer { get; private set; }
            internal int Length { get; }
            internal Utf8(string value)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(value ?? string.Empty);
                Length = bytes.Length;
                Pointer = Marshal.AllocHGlobal(bytes.Length + 1);
                Marshal.Copy(bytes, 0, Pointer, bytes.Length);
                Marshal.WriteByte(Pointer, bytes.Length, 0);
            }
            public void Dispose() { if (Pointer == IntPtr.Zero) return; Marshal.FreeHGlobal(Pointer); Pointer = IntPtr.Zero; }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)] private static extern IntPtr GetProcAddress(IntPtr module, string name);
        [DllImport("kernel32.dll")] private static extern bool FreeLibrary(IntPtr module);
    }
}
