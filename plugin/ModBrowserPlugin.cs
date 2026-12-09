#!/usr/bin/env dotnet
#:property OutputType=Library
#:property NativeLib=Shared
#:property PublishAot=true
#:property AllowUnsafeBlocks=true
#:property RuntimeIdentifier=win-x64
#:include Core/Json.cs
#:include Core/Packages.cs
#:include Core/Receiver.cs

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

/// <summary>
/// Native entry points Northstar calls through the plugin interfaces.
/// </summary>
/// <remarks>An exception that escapes into Northstar ends the game, so every entry point with real work catches everything.</remarks>
static unsafe class NorthstarPlugin
{
    static readonly nint name = Marshal.StringToHGlobalAnsi("ModBrowser");
    static readonly nint logName = Marshal.StringToHGlobalAnsi("MODBROWSR");
    static readonly nint dependencyName = Marshal.StringToHGlobalAnsi("MODBROWSER");
    static nint pluginId;
    static nint callbacks;
    static nint sys;

    // Rooted here, so the receiver and its lock file live for the whole session
    static Receiver? receiver;

    [UnmanagedCallersOnly(EntryPoint = "CreateInterface")]
    static nint CreateInterface(byte* interfaceName, int* status)
    {
        try
        {
            var result = Marshal.PtrToStringAnsi((nint)interfaceName) switch
            {
                "PluginId001" => PluginId(),
                "PluginCallbacks001" => Callbacks(),
                _ => 0,
            };

            if (status != null)
            {
                *status = result == 0 ? 1 : 0;
            }

            return result;
        }
        catch
        {
            if (status != null)
            {
                *status = 1;
            }

            return 0;
        }
    }

    // Interface instances are C++ objects, a pointer to a table of function pointers in declaration order
    static nint NewInstance(params nint[] methods)
    {
        var table = (nint*)NativeMemory.Alloc((nuint)(methods.Length * sizeof(nint)));
        methods.CopyTo(new Span<nint>(table, methods.Length));

        var instance = (nint*)NativeMemory.Alloc((nuint)sizeof(nint));
        *instance = (nint)table;
        return (nint)instance;
    }

    static nint PluginId()
    {
        if (pluginId == 0)
        {
            pluginId = NewInstance(
                (nint)(delegate* unmanaged<nint, int, nint>)&GetString,
                (nint)(delegate* unmanaged<nint, int, long>)&GetField);
        }

        return pluginId;
    }

    static nint Callbacks()
    {
        if (callbacks == 0)
        {
            var stubs = NativeStubs.Create();
            if (stubs is null)
            {
                LogQueue.Add(LogLevel.Warning, "Native stubs unavailable, empty callbacks run managed code");
            }

            // Unload answers false, because Northstar would otherwise call FreeLibrary while the runtime's own threads still run code in this DLL
            callbacks = NewInstance(
                (nint)(delegate* unmanaged<nint, nint, nint, byte, void>)&Init,
                (nint)(delegate* unmanaged<nint, void>)&Finalize,
                stubs?.ReturnFalse ?? (nint)(delegate* unmanaged<nint, byte>)&Unload,
                stubs?.Return ?? (nint)(delegate* unmanaged<nint, nint, void>)&OnSqvmCreated,
                stubs?.Return ?? (nint)(delegate* unmanaged<nint, nint, void>)&OnSqvmDestroying,
                stubs?.Return ?? (nint)(delegate* unmanaged<nint, nint, nint, void>)&OnLibraryLoaded,
                stubs?.Return ?? (nint)(delegate* unmanaged<nint, void>)&RunFrame);
        }

        return callbacks;
    }

    [UnmanagedCallersOnly]
    static nint GetString(nint self, int id) => id switch
    {
        0 => name,
        1 => logName,
        2 => dependencyName,
        _ => 0,
    };

    // 3 = client and dedicated, because Northstar unloads a client-only plugin on a dedicated server with FreeLibrary after CreateInterface already started the Native AOT runtime
    [UnmanagedCallersOnly]
    static long GetField(nint self, int id) => id == 0 ? 3 : 0;

    [UnmanagedCallersOnly]
    static void Init(nint self, nint northstarModule, nint initData, byte reloaded)
    {
        var debug = false;
        try
        {
            var createInterface = (delegate* unmanaged<byte*, int*, nint>)NativeLibrary.GetExport(northstarModule, "CreateInterface");
            fixed (byte* sysName = "NSSys001\0"u8)
            {
                sys = createInterface(sysName, null);
            }

            LogQueue.Start(WriteLog);

            if (HasFlag("-dedicated"))
            {
                LogQueue.Add(LogLevel.Info, "ModBrowser receiver not started on a dedicated server");
                return;
            }

            debug = HasFlag("-modbrowser-debug");
            var started = new Receiver(ProfileFolder(), LogQueue.Add, debug, RecycleBin.Remove);
            receiver = started;

            // The Windows shell must not run on the game's main thread before the game has set up COM
            var ready = false;
            Exception? failure = null;
            var startup = new Thread(() =>
            {
                try
                {
                    // Runs before Northstar loads mods, so pending removals meet no open files
                    ready = started.Start();
                }
                catch (Exception exception)
                {
                    failure = exception;
                }
            }) { Name = "ModBrowser startup" };
            startup.Start();
            startup.Join();

            if (failure is not null)
            {
                throw failure;
            }

            if (ready)
            {
                _ = Task.Run(() => started.RunAsync(CancellationToken.None));
            }
        }
        catch (Exception exception)
        {
            LogQueue.Add(LogLevel.Error, $"ModBrowser receiver failed to start: {(debug ? exception.ToString() : exception.Message)}");
        }
    }

    // Northstar calls this once every plugin is loaded, so its plugin list no longer grows while the log thread reads it
    [UnmanagedCallersOnly]
    static void Finalize(nint self)
    {
        try
        {
            LogQueue.Release();
        }
        catch
        {
        }
    }

    [UnmanagedCallersOnly]
    static byte Unload(nint self) => 0;

    [UnmanagedCallersOnly]
    static void OnSqvmCreated(nint self, nint sqvm)
    {
    }

    [UnmanagedCallersOnly]
    static void OnSqvmDestroying(nint self, nint sqvm)
    {
    }

    [UnmanagedCallersOnly]
    static void OnLibraryLoaded(nint self, nint module, nint moduleName)
    {
    }

    [UnmanagedCallersOnly]
    static void RunFrame(nint self)
    {
    }

    // Northstar loads plugins from <profile>\plugins and <profile>\packages\<package>\plugins, so the DLL's own path names the profile Northstar really uses
    static string ProfileFolder()
    {
        const uint FromAddress = 0x4;
        const uint UnchangedRefCount = 0x2;
        if (!GetModuleHandleExW(FromAddress | UnchangedRefCount, (nint)(delegate* unmanaged<nint, void>)&RunFrame, out var module))
        {
            throw new IOException("Could not find the plugin's own module.");
        }

        var buffer = new char[32768];
        uint length;
        fixed (char* pointer = buffer)
        {
            length = GetModuleFileNameW(module, pointer, (uint)buffer.Length);
        }

        if (length == 0)
        {
            throw new IOException("Could not read the plugin's own path.");
        }

        var pluginsFolder = Path.GetDirectoryName(new string(buffer, 0, (int)length))!;
        var parent = Path.GetDirectoryName(pluginsFolder)!;
        var grandParent = Path.GetDirectoryName(parent);
        return string.Equals(Path.GetFileName(grandParent), "packages", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(grandParent)! : parent;
    }

    // Northstar appends ns_startup_args.txt only to its hooked GetCommandLineA, which the .NET argument list never sees
    static bool HasFlag(string flag) =>
        (Marshal.PtrToStringAnsi(GetCommandLineA()) ?? "")
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Contains(flag, StringComparer.OrdinalIgnoreCase);

    [DllImport("kernel32.dll")]
    static extern bool GetModuleHandleExW(uint flags, nint address, out nint module);

    [DllImport("kernel32.dll")]
    static extern uint GetModuleFileNameW(nint module, char* fileName, uint size);

    [DllImport("kernel32.dll")]
    static extern nint GetCommandLineA();

    // Northstar finds the plugin by the caller's return address, so this must stay a direct call from this module
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void WriteLog(int level, string message)
    {
        if (sys == 0)
        {
            return;
        }

        var log = (delegate* unmanaged<nint, long, int, byte*, void>)(*(nint**)sys)[0];
        var text = Marshal.StringToHGlobalAnsi(message);
        try
        {
            log(sys, 0, level, (byte*)text);
        }
        finally
        {
            Marshal.FreeHGlobal(text);
        }
    }
}

/// <summary>
/// Hands log lines to a thread of their own, so logging never blocks the caller.
/// </summary>
/// <remarks>A text selection in the NorthstarLauncher console blocks every console write until it ends. The thread writes nothing before <see cref="Release"/>.</remarks>
static class LogQueue
{
    static readonly BlockingCollection<(int Level, string Message)> lines = new(boundedCapacity: 256);
    static readonly ManualResetEventSlim released = new();

    /// <summary>
    /// Starts the thread that writes the queued lines once they are released.
    /// </summary>
    /// <param name="write">The call that writes one line to the log.</param>
    public static void Start(Action<int, string> write) =>
        new Thread(() => Run(write)) { IsBackground = true, Name = "ModBrowser log" }.Start();

    /// <summary>
    /// Queues a line without waiting.
    /// </summary>
    /// <param name="level">The <see cref="LogLevel"/> value.</param>
    /// <param name="message">The text to log.</param>
    /// <remarks>Drops the line when 256 lines are already waiting.</remarks>
    public static void Add(int level, string message) => lines.TryAdd((level, message));

    /// <summary>
    /// Lets the thread write the queued lines and every later one.
    /// </summary>
    public static void Release() => released.Set();

    static void Run(Action<int, string> write)
    {
        released.Wait();
        foreach (var (level, message) in lines.GetConsumingEnumerable())
        {
            // An exception escaping this thread would end the game
            try
            {
                write(level, message);
            }
            catch
            {
            }
        }
    }
}

/// <summary>
/// Machine code for the callbacks that do nothing, so the game's threads never enter the .NET runtime for them.
/// </summary>
/// <remarks>RunFrame runs every frame on the game's main thread. As managed code it would wait for every garbage collection.</remarks>
static unsafe class NativeStubs
{
    const uint MemCommit = 0x1000;
    const uint MemReserve = 0x2000;
    const uint MemRelease = 0x8000;
    const uint PageReadWrite = 0x04;
    const uint PageExecuteRead = 0x20;

    /// <summary>
    /// Writes a stub that returns and one that returns false into an executable page.
    /// </summary>
    /// <returns>The addresses of both stubs, or null when the page can't be set up.</returns>
    public static (nint Return, nint ReturnFalse)? Create()
    {
        // ret, then xor eax, eax and ret
        ReadOnlySpan<byte> code = [0xC3, 0x31, 0xC0, 0xC3];
        var page = VirtualAlloc(0, (nuint)code.Length, MemCommit | MemReserve, PageReadWrite);
        if (page == 0)
        {
            return null;
        }

        code.CopyTo(new Span<byte>((void*)page, code.Length));
        if (!VirtualProtect(page, (nuint)code.Length, PageExecuteRead, out _))
        {
            VirtualFree(page, 0, MemRelease);
            return null;
        }

        FlushInstructionCache(GetCurrentProcess(), page, (nuint)code.Length);
        return (page, page + 1);
    }

    [DllImport("kernel32.dll")]
    static extern nint VirtualAlloc(nint address, nuint size, uint allocationType, uint protect);

    [DllImport("kernel32.dll")]
    static extern bool VirtualProtect(nint address, nuint size, uint newProtect, out uint oldProtect);

    [DllImport("kernel32.dll")]
    static extern bool VirtualFree(nint address, nuint size, uint freeType);

    [DllImport("kernel32.dll")]
    static extern bool FlushInstructionCache(nint process, nint address, nuint size);

    [DllImport("kernel32.dll")]
    static extern nint GetCurrentProcess();
}

/// <summary>
/// Moves folders to the Recycle Bin through the Windows shell.
/// </summary>
static class RecycleBin
{
    const uint DeleteOperation = 3;
    const ushort AllowUndo = 0x40;
    const ushort NoConfirmation = 0x10;
    const ushort Silent = 0x4;
    const ushort NoErrorUi = 0x400;

    /// <summary>
    /// Moves a folder to the Recycle Bin without any dialog.
    /// </summary>
    /// <param name="path">The full path of the folder to remove.</param>
    /// <exception cref="IOException">Thrown when the shell reports an error or the folder is still there afterwards.</exception>
    public static void Remove(string path)
    {
        var operation = new FileOperation
        {
            Function = DeleteOperation,
            // The shell expects a list of paths ending with an empty one
            From = path + "\0\0",
            Flags = (ushort)(AllowUndo | NoConfirmation | Silent | NoErrorUi),
        };

        var result = SHFileOperationW(ref operation);
        if (result != 0)
        {
            throw new IOException($"Moving {path} to the Recycle Bin failed with code {result}.");
        }

        // The receiver treats a return as removed, a folder the shell only emptied must count as a failure
        if (Directory.Exists(path))
        {
            throw new IOException($"{path} is still there after moving it to the Recycle Bin.");
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHFileOperationW(ref FileOperation operation);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct FileOperation
    {
        public nint Window;
        public uint Function;
        public string From;
        public string? To;
        public ushort Flags;
        public int AnyOperationsAborted;
        public nint NameMappings;
        public string? ProgressTitle;
    }
}