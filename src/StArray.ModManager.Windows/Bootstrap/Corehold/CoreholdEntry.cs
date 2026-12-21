using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using StArray.ModManager.Hosting;
using StArray.ModManager.Backend.Common.Hooks;

namespace StArray.ModManager.Windows.Bootstrap;

/// <summary>Corehold coreclr_create_delegate target. All native entry points use one cdecl convention.</summary>
public static unsafe class CoreholdEntry
{
    private static readonly CoreholdController Controller = new(options => new CoreholdSession(options));
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    public static ModManagerHost? Host => Controller.Host;
    public static CoreholdState State => Controller.State;
    public static string LastError => Controller.LastError;

    /// <summary>Configure the native host's cdecl patch exclusion callbacks before Entry installs hooks.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    public static int ConfigurePatching(nint enterPatch, nint leavePatch, nint state)
    {
        try
        {
            SeamPatching.Configure(new UnmanagedSeamPatchCoordinator(enterPatch, leavePatch, state));
            return (int)CoreholdResult.Success;
        }
        catch (Exception error)
        {
            PersistEntryFailure(error);
            return Controller.Reject(CoreholdResult.InvalidArguments, error.ToString());
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    public static int Entry(int argc, nint argv)
    {
        try
        {
            if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
                return Controller.Reject(CoreholdResult.UnsupportedPlatform, "This Corehold integration requires a Windows x64 process.");
            var arguments = CopyArguments(argc, argv);
            var options = CoreholdOptions.Parse(arguments, ResolveBaseDirectory());
            var result = Controller.Start(options);
            if (result != (int)CoreholdResult.Success && Controller.LastError.Length != 0)
                PersistEntryFailure(new InvalidOperationException(Controller.LastError));
            return result;
        }
        catch (Exception error)
        {
            PersistEntryFailure(error);
            return Controller.Reject(CoreholdResult.InvalidArguments, error.ToString());
        }
    }

    /// <summary>Stops Mods and releases frontend resources; retains CoreCLR and native dispatch infrastructure.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    public static int Shutdown()
    {
        try { return Controller.Shutdown(); }
        catch (Exception error) { return Controller.Reject(CoreholdResult.ShutdownFailed, error.ToString()); }
    }

    /// <summary>Starts a fresh Host with the same deployment options; does not reinitialize CoreCLR.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    public static int Resume()
    {
        try
        {
            var result = Controller.Resume();
            if (result != (int)CoreholdResult.Success && Controller.LastError.Length != 0)
                PersistEntryFailure(new InvalidOperationException(Controller.LastError));
            return result;
        }
        catch (Exception error) { PersistEntryFailure(error); return Controller.Reject(CoreholdResult.StartupFailed, error.ToString()); }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    public static int GetState() => (int)Controller.State;

    /// <summary>Returns required UTF-8 bytes including NUL. capacity=0 queries size. Caller owns a valid buffer.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    public static int GetLastError(nint buffer, int capacity)
    {
        try
        {
            var bytes = Encoding.UTF8.GetBytes(Controller.LastError);
            int required = checked(bytes.Length + 1);
            if (capacity < 0 || (capacity != 0 && buffer == 0)) return -1;
            if (capacity >= required)
            {
                bytes.CopyTo(new Span<byte>((void*)buffer, bytes.Length));
                ((byte*)buffer)[bytes.Length] = 0;
            }
            return required;
        }
        catch { return -1; }
    }

    internal static string ResolveBaseDirectory()
    {
        var configured = Environment.GetEnvironmentVariable("COREHOLD_TARGET_DIR");
        if (!string.IsNullOrWhiteSpace(configured)) return Path.GetFullPath(configured);
        var location = typeof(CoreholdEntry).Assembly.Location;
        return string.IsNullOrEmpty(location) ? AppContext.BaseDirectory : Path.GetDirectoryName(location)!;
    }

    private static void PersistEntryFailure(Exception error)
    {
        try
        {
            var root = ResolveBaseDirectory();
            var log = Path.Combine(root, "..", "logs", "modmanager.log");
            Directory.CreateDirectory(Path.GetDirectoryName(log)!);
            File.AppendAllText(log,
                $"[{DateTimeOffset.UtcNow:O}] Corehold Entry failed{Environment.NewLine}{error}{Environment.NewLine}");
        }
        catch { }
    }

    internal static string[] CopyArguments(int argc, nint argv)
    {
        if (argc < 0 || argc > 256) throw new ArgumentOutOfRangeException(nameof(argc), "Expected 0..256 arguments.");
        if (argc != 0 && argv == 0) throw new ArgumentNullException(nameof(argv));
        var result = new string[argc];
        for (int i = 0; i < argc; i++)
        {
            var text = (byte*)Marshal.ReadIntPtr(argv, checked(i * IntPtr.Size));
            if (text == null) throw new ArgumentException($"Argument {i} is null.");
            int length = 0;
            while (length < 65_536 && text[length] != 0) length++;
            if (length == 65_536) throw new ArgumentException($"Argument {i} exceeds 64 KiB.");
            result[i] = StrictUtf8.GetString(new ReadOnlySpan<byte>(text, length));
        }
        return result; // Corehold frees its argv array immediately after Entry returns.
    }
}
