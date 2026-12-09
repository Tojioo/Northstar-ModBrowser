#:property OutputType=Library
#:property NativeLib=Shared
#:property PublishAot=true
#:property AllowUnsafeBlocks=true
#:property RuntimeIdentifier=win-x64

using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Native entry points Northstar calls through the plugin interfaces.
/// </summary>
static unsafe class NorthstarPlugin
{
    static nint pluginId;
    static nint callbacks;
    static nint sys;
    static readonly nint name = Marshal.StringToHGlobalAnsi("ModBrowser");
    static readonly nint logName = Marshal.StringToHGlobalAnsi("MODBROWSR");
    static readonly nint dependencyName = Marshal.StringToHGlobalAnsi("MODBROWSER");

    // Bounded, so a console that stays blocked can't grow it without limit
    static readonly BlockingCollection<(int Level, string Message)> logQueue = new(boundedCapacity: 256);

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
        for (var i = 0; i < methods.Length; i++)
        {
            table[i] = methods[i];
        }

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
            callbacks = NewInstance(
                (nint)(delegate* unmanaged<nint, nint, nint, byte, void>)&Init,
                (nint)(delegate* unmanaged<nint, void>)&Finalize,
                (nint)(delegate* unmanaged<nint, byte>)&Unload,
                (nint)(delegate* unmanaged<nint, nint, void>)&OnSqvmCreated,
                (nint)(delegate* unmanaged<nint, nint, void>)&OnSqvmDestroying,
                (nint)(delegate* unmanaged<nint, nint, nint, void>)&OnLibraryLoaded,
                (nint)(delegate* unmanaged<nint, void>)&RunFrame);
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

    // 2 = client only, the receiver has nothing to do on a dedicated server
    [UnmanagedCallersOnly]
    static long GetField(nint self, int id) => id == 0 ? 2 : 0;

    [UnmanagedCallersOnly]
    static void Init(nint self, nint northstarModule, nint initData, byte reloaded)
    {
        try
        {
            var createInterface = (delegate* unmanaged<byte*, int*, nint>)NativeLibrary.GetExport(northstarModule, "CreateInterface");
            var sysName = "NSSys001\0"u8;
            fixed (byte* sysNamePointer = sysName)
            {
                sys = createInterface(sysNamePointer, null);
            }

            new Thread(WriteLogs) { IsBackground = true, Name = "ModBrowser log" }.Start();
            Task.Run(Receiver.RunAsync);
            Log(0, $"Loaded, watching {Receiver.SaveFolder}");
        }
        catch (Exception exception)
        {
            Log(2, $"Init failed: {exception.Message}");
        }
    }

    [UnmanagedCallersOnly]
    static void Finalize(nint self)
    {
    }

    // Refused, because Northstar would then call FreeLibrary while the runtime's own threads still run code in this DLL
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

    /// <summary>
    /// Queues a line for the Northstar log under the plugin's prefix.
    /// </summary>
    /// <param name="level">0 info, 1 warning, 2 error.</param>
    /// <param name="message">The text to log.</param>
    /// <remarks>Never blocks. A text selection in the NorthstarLauncher console blocks every console write, which would otherwise stop request handling. Lines beyond 256 waiting ones are dropped.</remarks>
    public static void Log(int level, string message) => logQueue.TryAdd((level, message));

    static void WriteLogs()
    {
        foreach (var (level, message) in logQueue.GetConsumingEnumerable())
        {
            // An exception escaping this thread would end the game process
            try
            {
                WriteLog(level, message);
            }
            catch
            {
            }
        }
    }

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
/// Handles install requests from the game, the same protocol as the standalone receiver.
/// </summary>
static class Receiver
{
    const string ModFolderName = "Tojioo.ModBrowser";
    const string PackageListUrl = "https://northstar.thunderstore.io/api/v1/package/";

    static readonly string[] BlockedPackages = ["northstar-Northstar", "northstar-NorthstarReleaseCandidate", "ebkr-r2modman"];
    static readonly HttpClient Http = CreateHttpClient();
    static readonly string Profile = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath) ?? Environment.CurrentDirectory, ProfileName());
    static readonly string PackagesFolder = Path.Combine(Profile, "packages");

    /// <summary>
    /// Gets the Safe I/O folder the game writes requests into.
    /// </summary>
    public static readonly string SaveFolder = Path.Combine(Profile, "save_data", ModFolderName);

    /// <summary>
    /// Polls the save folder for requests for the rest of the game session.
    /// </summary>
    public static async Task RunAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
        while (await timer.WaitForNextTickAsync())
        {
            // A failed tick must never end the loop or reach the game
            try
            {
                var claimed = ClaimRequest();
                if (claimed is null)
                {
                    continue;
                }

                var response = await HandleRequestAsync(claimed);
                File.Delete(claimed);
                WriteResponse(response);
                NorthstarPlugin.Log(0, $"{response.Id} {response.Status}: {response.Message}");
            }
            catch (Exception exception)
            {
                NorthstarPlugin.Log(2, $"Request failed: {exception.Message}");
            }
        }
    }

    static HttpClient CreateHttpClient()
    {
        var client = new HttpClient();
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Tojioo.ModBrowser/0.3");
        return client;
    }

    static string ProfileName()
    {
        var argument = Environment.GetCommandLineArgs().FirstOrDefault(argument => argument.StartsWith("-profile=", StringComparison.OrdinalIgnoreCase));
        return argument is null ? "R2Northstar" : argument["-profile=".Length..].Trim('"');
    }

    static string? ClaimRequest()
    {
        var request = Path.Combine(SaveFolder, "request.json");
        if (!File.Exists(request))
        {
            return null;
        }

        // Renamed before handling, so a request the game writes meanwhile waits for the next tick
        var claimed = Path.Combine(SaveFolder, "request.processing");
        try
        {
            File.Move(request, claimed, overwrite: true);
            return claimed;
        }
        catch (IOException)
        {
            // The game may still be writing the file, the next tick tries again
            return null;
        }
    }

    static async Task<Response> HandleRequestAsync(string requestFile)
    {
        var id = "";

        try
        {
            var request = JsonSerializer.Deserialize(await File.ReadAllTextAsync(requestFile), PluginJson.Default.Request);
            id = request?.Id ?? "";
            var package = request?.Package?.Trim() ?? "";

            var (status, message) = request?.Type switch
            {
                "status" => ("ok", "Receiver running."),
                "install" => await InstallAsync(package),
                "update" => await UpdateAsync(package),
                "uninstall" => Uninstall(package),
                _ => ("rejected", $"Unknown request type '{request?.Type}'."),
            };

            return new Response(id, status, message, InstalledPackages());
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or InvalidDataException or JsonException)
        {
            return new Response(id, "failed", exception.Message, InstalledPackages());
        }
    }

    static async Task<(string Status, string Message)> InstallAsync(string requested)
    {
        var catalog = await LoadCatalogAsync();
        var package = catalog.GetValueOrDefault(requested);

        var rejectReason = RejectReason(requested, package);
        if (rejectReason is not null)
        {
            return ("rejected", rejectReason);
        }

        if (IsInstalled(package!.FullName))
        {
            return ("rejected", $"{package.FullName} is already installed.");
        }

        var (status, message) = await InstallWithDependenciesAsync(package, catalog);
        return status == "ok" ? (status, $"{message} Reload mods to apply.") : (status, message);
    }

    static async Task<(string Status, string Message)> UpdateAsync(string requested)
    {
        var catalog = await LoadCatalogAsync();
        var package = catalog.GetValueOrDefault(requested);

        var rejectReason = RejectReason(requested, package);
        if (rejectReason is not null)
        {
            return ("rejected", rejectReason);
        }

        var oldFolders = InstalledFolders(package!.FullName);
        if (oldFolders.Count == 0)
        {
            return ("rejected", $"{package.FullName} is not installed.");
        }

        if (oldFolders.Contains(package.Versions[0].FullName))
        {
            return ("rejected", $"{package.FullName} is up to date.");
        }

        var (status, message) = await InstallWithDependenciesAsync(package, catalog);
        if (status != "ok")
        {
            return (status, message);
        }

        // Removed only after the new version is in place, so a failed download keeps the old one
        foreach (var folder in oldFolders)
        {
            RecycleBin.Remove(Path.Combine(PackagesFolder, folder));
        }

        return ("ok", $"{message} Removed {string.Join(", ", oldFolders)}. Reload mods to apply.");
    }

    static (string Status, string Message) Uninstall(string requested)
    {
        var folders = InstalledFolders(requested);
        if (folders.Count == 0)
        {
            return ("rejected", $"{requested} is not installed.");
        }

        foreach (var folder in folders)
        {
            RecycleBin.Remove(Path.Combine(PackagesFolder, folder));
        }

        return ("ok", $"Removed {string.Join(", ", folders)}. Reload mods to apply.");
    }

    static async Task<(string Status, string Message)> InstallWithDependenciesAsync(ThunderstorePackage package, Dictionary<string, ThunderstorePackage> catalog)
    {
        List<ThunderstorePackage> order = [];
        List<string> missing = [];
        CollectInstallOrder(package, catalog, order, missing, []);
        if (missing.Count > 0)
        {
            return ("failed", $"Dependencies not found on Thunderstore: {string.Join(", ", missing)}.");
        }

        List<string> installed = [];
        foreach (var item in order)
        {
            var error = await InstallLatestAsync(item);
            if (error is not null)
            {
                var before = installed.Count == 0 ? "" : $" Installed before the failure: {string.Join(", ", installed)}.";
                return ("failed", $"{item.FullName}: {error}{before}");
            }

            installed.Add(item.Versions[0].FullName);
        }

        return ("ok", $"Installed {string.Join(", ", installed)}.");
    }

    // Depth first, so every dependency comes before the package that needs it
    static void CollectInstallOrder(ThunderstorePackage package, Dictionary<string, ThunderstorePackage> catalog, List<ThunderstorePackage> order, List<string> missing, HashSet<string> seen)
    {
        if (!seen.Add(package.FullName))
        {
            return;
        }

        foreach (var dependency in package.Versions[0].Dependencies)
        {
            var name = PackageName(dependency);
            if (BlockedPackages.Contains(name) || IsInstalled(name))
            {
                continue;
            }

            if (catalog.TryGetValue(name, out var found) && found.Versions.Count > 0)
            {
                CollectInstallOrder(found, catalog, order, missing, seen);
            }
            else
            {
                missing.Add(dependency);
            }
        }

        order.Add(package);
    }

    static async Task<string?> InstallLatestAsync(ThunderstorePackage package)
    {
        var latest = package.Versions[0];
        var target = Path.Combine(PackagesFolder, latest.FullName);
        var zipPath = Path.GetTempFileName();

        try
        {
            await File.WriteAllBytesAsync(zipPath, await Http.GetByteArrayAsync(latest.DownloadUrl));
            ZipFile.ExtractToDirectory(zipPath, target, overwriteFiles: true);

            if (File.Exists(Path.Combine(target, "manifest.json")) && Directory.Exists(Path.Combine(target, "mods")))
            {
                return null;
            }

            Directory.Delete(target, recursive: true);
            return "archive has no manifest.json and mods folder";
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or InvalidDataException)
        {
            if (Directory.Exists(target))
            {
                Directory.Delete(target, recursive: true);
            }

            return exception.Message;
        }
        finally
        {
            File.Delete(zipPath);
        }
    }

    static async Task<Dictionary<string, ThunderstorePackage>> LoadCatalogAsync()
    {
        var packages = await Http.GetFromJsonAsync(PackageListUrl, PluginJson.Default.ListThunderstorePackage) ?? [];

        // Thunderstore has names that differ only in case, a case-insensitive key would collide
        return packages.ToDictionary(package => package.FullName, StringComparer.Ordinal);
    }

    static string? RejectReason(string requested, ThunderstorePackage? package)
    {
        if (package is null)
        {
            return $"{requested} not found on Thunderstore.";
        }

        if (BlockedPackages.Contains(package.FullName))
        {
            return $"{package.FullName} is Northstar or a mod manager, not a mod.";
        }

        if (package.IsDeprecated)
        {
            return $"{package.FullName} is deprecated.";
        }

        if (package.Versions.Count == 0)
        {
            return $"{package.FullName} has no released version.";
        }

        return null;
    }

    static bool IsInstalled(string package) => InstalledPackages().Any(installed => installed.Package == package);

    static List<string> InstalledFolders(string package) =>
        InstalledPackages()
            .Where(installed => installed.Package == package)
            .Select(installed => $"{installed.Package}-{installed.Version}")
            .ToList();

    // Dependency strings end with the version, as in Owner-Name-1.2.3
    static string PackageName(string dependency)
    {
        var dash = dependency.LastIndexOf('-');
        return dash < 0 ? dependency : dependency[..dash];
    }

    static List<InstalledPackage> InstalledPackages()
    {
        if (!Directory.Exists(PackagesFolder))
        {
            return [];
        }

        // Thunderstore owner and package names contain no dashes, so a folder name splits into owner, name and version
        return Directory.EnumerateDirectories(PackagesFolder)
            .Select(folder => Path.GetFileName(folder).Split('-'))
            .Where(parts => parts.Length == 3)
            .Select(parts => new InstalledPackage($"{parts[0]}-{parts[1]}", parts[2]))
            .OrderBy(installed => installed.Package, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    static void WriteResponse(Response response)
    {
        // Write then rename, so the game never reads a half-written file
        var temp = Path.Combine(SaveFolder, "response.tmp");
        File.WriteAllText(temp, JsonSerializer.Serialize(response, PluginJson.Default.Response));
        File.Move(temp, Path.Combine(SaveFolder, "response.json"), overwrite: true);
    }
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
    /// <param name="path">The folder to remove.</param>
    /// <exception cref="IOException">Thrown when the shell reports an error.</exception>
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

/// <summary>
/// Request the game writes into the mod's save folder.
/// </summary>
record Request(string? Id, string? Type, string? Package);

/// <summary>
/// Answer the plugin writes back, always carrying the current installed list.
/// </summary>
record Response(string Id, string Status, string Message, List<InstalledPackage> Installed);

/// <summary>
/// Package folder found in the profile's packages folder.
/// </summary>
record InstalledPackage(string Package, string Version);

/// <summary>
/// Package entry from the Thunderstore v1 package list.
/// </summary>
record ThunderstorePackage(string FullName, bool IsDeprecated, List<ThunderstoreVersion> Versions);

/// <summary>
/// One released version of a Thunderstore package.
/// </summary>
record ThunderstoreVersion(string FullName, string VersionNumber, string DownloadUrl, List<string> Dependencies);

/// <summary>
/// Compile-time JSON metadata, because Native AOT can't serialize through reflection.
/// </summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(Request))]
[JsonSerializable(typeof(Response))]
[JsonSerializable(typeof(List<ThunderstorePackage>))]
partial class PluginJson : JsonSerializerContext;