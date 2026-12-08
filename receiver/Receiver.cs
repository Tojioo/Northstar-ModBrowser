#:property PublishAot=false

using System.IO.Compression;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.VisualBasic.FileIO;
using Microsoft.Win32;

const string ModFolderName = "Tojioo.ModBrowser";
const string TitanfallSteamAppId = "1237970";
const string PackageListUrl = "https://northstar.thunderstore.io/api/v1/package/";

var permanentDelete = args.Contains("--permanent-delete");
var gameFolder = args.FirstOrDefault(argument => !argument.StartsWith("--", StringComparison.Ordinal)) ?? FindSteamGameFolder();
if (gameFolder is null || !File.Exists(Path.Combine(gameFolder, "NorthstarLauncher.exe")))
{
    Console.WriteLine("Northstar not found. Pass the Titanfall 2 folder as first argument.");
    Environment.ExitCode = 1;
    return;
}

var profile = Path.Combine(gameFolder, "R2Northstar");
var packagesFolder = Path.Combine(profile, "packages");

// The docs name "saves", the 1.31 launcher writes "save_data"
string[] saveFolders = [Path.Combine(profile, "save_data", ModFolderName), Path.Combine(profile, "saves", ModFolderName)];

var json = new JsonSerializerOptions(JsonSerializerDefaults.Web) { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

// Northstar itself and a mod manager break the install when they land in the packages folder
string[] blockedPackages = ["northstar-Northstar", "northstar-NorthstarReleaseCandidate", "ebkr-r2modman"];

using var http = new HttpClient();
http.DefaultRequestHeaders.UserAgent.ParseAdd("Tojioo.ModBrowser/0.2");

Console.WriteLine($"Profile: {profile}");
Console.WriteLine("Waiting for requests. Ctrl+C stops.");

using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
while (await timer.WaitForNextTickAsync())
{
    foreach (var folder in saveFolders)
    {
        var claimed = ClaimRequest(folder);
        if (claimed is null)
        {
            continue;
        }

        var response = await HandleRequestAsync(claimed);
        File.Delete(claimed);
        WriteResponse(folder, response);
        Console.WriteLine($"{response.Id} {response.Status}: {response.Message}");
    }
}

string? FindSteamGameFolder()
{
    if (!OperatingSystem.IsWindows())
    {
        return null;
    }

    if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is not string steamPath)
    {
        return null;
    }

    var libraryFile = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
    if (!File.Exists(libraryFile))
    {
        return null;
    }

    // Steam lists every library folder, the game sits in the one holding its app manifest
    foreach (Match library in Regex.Matches(File.ReadAllText(libraryFile), "\"path\"\\s+\"([^\"]+)\""))
    {
        var libraryPath = library.Groups[1].Value.Replace(@"\\", @"\");
        var manifest = Path.Combine(libraryPath, "steamapps", $"appmanifest_{TitanfallSteamAppId}.acf");
        if (!File.Exists(manifest))
        {
            continue;
        }

        var installDir = Regex.Match(File.ReadAllText(manifest), "\"installdir\"\\s+\"([^\"]+)\"").Groups[1].Value;
        return Path.Combine(libraryPath, "steamapps", "common", installDir);
    }

    return null;
}

string? ClaimRequest(string folder)
{
    var request = Path.Combine(folder, "request.json");
    if (!File.Exists(request))
    {
        return null;
    }

    // Renamed before handling, so a request the game writes meanwhile waits for the next tick
    var claimed = Path.Combine(folder, "request.processing");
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

async Task<Response> HandleRequestAsync(string requestFile)
{
    var id = "";

    try
    {
        var request = JsonSerializer.Deserialize<Request>(await File.ReadAllTextAsync(requestFile), json);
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

async Task<(string Status, string Message)> InstallAsync(string requested)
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

async Task<(string Status, string Message)> InstallWithDependenciesAsync(ThunderstorePackage package, Dictionary<string, ThunderstorePackage> catalog)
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

async Task<(string Status, string Message)> UpdateAsync(string requested)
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
        RemoveFolder(Path.Combine(packagesFolder, folder));
    }

    return ("ok", $"{message} Removed {string.Join(", ", oldFolders)}. Reload mods to apply.");
}

(string Status, string Message) Uninstall(string requested)
{
    var folders = InstalledFolders(requested);
    if (folders.Count == 0)
    {
        return ("rejected", $"{requested} is not installed.");
    }

    foreach (var folder in folders)
    {
        RemoveFolder(Path.Combine(packagesFolder, folder));
    }

    return ("ok", $"Removed {string.Join(", ", folders)}. Reload mods to apply.");
}

List<string> InstalledFolders(string package) =>
    InstalledPackages()
        .Where(installed => installed.Package == package)
        .Select(installed => $"{installed.Package}-{installed.Version}")
        .ToList();

void RemoveFolder(string path)
{
    // Tests pass --permanent-delete, so test runs don't fill the Recycle Bin
    if (permanentDelete || !OperatingSystem.IsWindows())
    {
        Directory.Delete(path, recursive: true);
        return;
    }

    FileSystem.DeleteDirectory(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
}

// Depth first, so every dependency comes before the package that needs it
void CollectInstallOrder(ThunderstorePackage package, Dictionary<string, ThunderstorePackage> catalog, List<ThunderstorePackage> order, List<string> missing, HashSet<string> seen)
{
    if (!seen.Add(package.FullName))
    {
        return;
    }

    foreach (var dependency in package.Versions[0].Dependencies)
    {
        var name = PackageName(dependency);
        if (blockedPackages.Contains(name) || IsInstalled(name))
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

async Task<string?> InstallLatestAsync(ThunderstorePackage package)
{
    var latest = package.Versions[0];
    var target = Path.Combine(packagesFolder, latest.FullName);
    var zipPath = Path.GetTempFileName();

    try
    {
        await File.WriteAllBytesAsync(zipPath, await http.GetByteArrayAsync(latest.DownloadUrl));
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

async Task<Dictionary<string, ThunderstorePackage>> LoadCatalogAsync()
{
    var packages = await http.GetFromJsonAsync<List<ThunderstorePackage>>(PackageListUrl, json) ?? [];
    // Thunderstore has names that differ only in case, a case-insensitive key would collide
    return packages.ToDictionary(package => package.FullName, StringComparer.Ordinal);
}

string? RejectReason(string requested, ThunderstorePackage? package)
{
    if (package is null)
    {
        return $"{requested} not found on Thunderstore.";
    }

    if (blockedPackages.Contains(package.FullName))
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

bool IsInstalled(string package) => InstalledPackages().Any(installed => installed.Package == package);

// Dependency strings end with the version, as in Owner-Name-1.2.3
string PackageName(string dependency)
{
    var dash = dependency.LastIndexOf('-');
    return dash < 0 ? dependency : dependency[..dash];
}

List<InstalledPackage> InstalledPackages()
{
    if (!Directory.Exists(packagesFolder))
    {
        return [];
    }

    // Thunderstore owner and package names contain no dashes, so a folder name splits into owner, name and version
    return Directory.EnumerateDirectories(packagesFolder)
        .Select(folder => Path.GetFileName(folder).Split('-'))
        .Where(parts => parts.Length == 3)
        .Select(parts => new InstalledPackage($"{parts[0]}-{parts[1]}", parts[2]))
        .OrderBy(installed => installed.Package, StringComparer.OrdinalIgnoreCase)
        .ToList();
}

void WriteResponse(string folder, Response response)
{
    // Write then rename, so the game never reads a half-written file
    var temp = Path.Combine(folder, "response.tmp");
    File.WriteAllText(temp, JsonSerializer.Serialize(response, json));
    File.Move(temp, Path.Combine(folder, "response.json"), overwrite: true);
}

/// <summary>
/// Request the game writes into the mod's save folder.
/// </summary>
record Request(string? Id, string? Type, string? Package);

/// <summary>
/// Answer the receiver writes back, always carrying the current installed list.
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