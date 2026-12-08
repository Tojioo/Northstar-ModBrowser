#:property PublishAot=false

using System.IO.Compression;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

const string PackageListUrl = "https://northstar.thunderstore.io/api/v1/package/";
const string ModFolderName = "Tojioo.ModBrowser";
const string TitanfallSteamAppId = "1237970";

var gameFolder = args.Length > 0 ? args[0] : FindSteamGameFolder();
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

// Northstar itself and a mod manager break the install when they land in the packages folder
string[] blockedPackages = ["northstar-Northstar", "northstar-NorthstarReleaseCandidate", "ebkr-r2modman"];

var json = new JsonSerializerOptions(JsonSerializerDefaults.Web) { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
using var http = new HttpClient();
http.DefaultRequestHeaders.UserAgent.ParseAdd("Tojioo.ModBrowser/0.1");

Console.WriteLine($"Profile: {profile}");
Console.WriteLine("Waiting for install requests. Ctrl+C stops.");

using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
while (await timer.WaitForNextTickAsync())
{
    foreach (var folder in saveFolders)
    {
        var queueFile = Path.Combine(folder, "install-queue.json");
        if (!File.Exists(queueFile))
        {
            continue;
        }

        var result = await HandleRequestAsync(queueFile);
        File.Delete(queueFile);
        WriteResult(folder, result);
        Console.WriteLine($"{result.Package}: {result.Status}. {result.Message}");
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

async Task<InstallResult> HandleRequestAsync(string queueFile)
{
    var requested = "";

    try
    {
        var request = JsonSerializer.Deserialize<InstallRequest>(await File.ReadAllTextAsync(queueFile), json);
        requested = request?.Package?.Trim() ?? "";

        var packages = await http.GetFromJsonAsync<List<ThunderstorePackage>>(PackageListUrl, json) ?? [];
        var package = packages.FirstOrDefault(p => string.Equals(p.FullName, requested, StringComparison.OrdinalIgnoreCase));

        var rejectReason = RejectReason(requested, package);
        if (rejectReason is not null)
        {
            return new InstallResult(requested, "rejected", rejectReason);
        }

        var latest = package!.Versions[0];
        var target = Path.Combine(packagesFolder, latest.FullName);
        if (Directory.Exists(target))
        {
            return new InstallResult(requested, "skipped", $"{latest.FullName} is already installed");
        }

        var zipPath = Path.GetTempFileName();
        try
        {
            await File.WriteAllBytesAsync(zipPath, await http.GetByteArrayAsync(latest.DownloadUrl));
            ZipFile.ExtractToDirectory(zipPath, target);
        }
        finally
        {
            File.Delete(zipPath);
        }

        if (!File.Exists(Path.Combine(target, "manifest.json")) || !Directory.Exists(Path.Combine(target, "mods")))
        {
            Directory.Delete(target, recursive: true);
            return new InstallResult(requested, "failed", "archive has no manifest.json and mods folder");
        }

        var dependencies = latest.Dependencies.Where(d => !d.StartsWith("northstar-Northstar-", StringComparison.OrdinalIgnoreCase)).ToList();
        var note = dependencies.Count == 0 ? "" : $" Not installed dependencies: {string.Join(", ", dependencies)}.";
        return new InstallResult(requested, "installed", $"{latest.FullName}. Press Reload Mods in the Mods menu.{note}");
    }
    catch (Exception exception) when (exception is HttpRequestException or IOException or InvalidDataException or JsonException)
    {
        return new InstallResult(requested, "failed", exception.Message);
    }
}

string? RejectReason(string requested, ThunderstorePackage? package)
{
    if (package is null)
    {
        return $"{requested} not found on Thunderstore";
    }

    if (blockedPackages.Contains(package.FullName))
    {
        return $"{package.FullName} is Northstar or a mod manager, not a mod";
    }

    if (package.IsDeprecated)
    {
        return $"{package.FullName} is deprecated";
    }

    if (package.Versions.Count == 0)
    {
        return $"{package.FullName} has no released version";
    }

    return null;
}

void WriteResult(string folder, InstallResult result)
{
    // Write then rename, so the game never reads a half-written file
    var temp = Path.Combine(folder, "install-result.tmp");
    File.WriteAllText(temp, JsonSerializer.Serialize(result, json));
    File.Move(temp, Path.Combine(folder, "install-result.json"), overwrite: true);
}

/// <summary>
/// Request the game writes into the mod's save folder.
/// </summary>
record InstallRequest(string? Package);

/// <summary>
/// Answer the receiver writes back for the game to print.
/// </summary>
record InstallResult(string Package, string Status, string Message);

/// <summary>
/// Package entry from the Thunderstore v1 package list.
/// </summary>
record ThunderstorePackage(string FullName, bool IsDeprecated, bool HasNsfwContent, List<string> Categories, List<ThunderstoreVersion> Versions);

/// <summary>
/// One released version of a Thunderstore package.
/// </summary>
record ThunderstoreVersion(string FullName, string VersionNumber, string DownloadUrl, List<string> Dependencies, long FileSize);