#:property PublishAot=false

using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

const string ModFolderName = "Tojioo.ModBrowser";
const string TitanfallSteamAppId = "1237970";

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

        var (status, message) = request?.Type switch
        {
            "status" => ("ok", "Receiver running."),
            _ => ("rejected", $"Unknown request type '{request?.Type}'."),
        };

        return new Response(id, status, message, InstalledPackages());
    }
    catch (Exception exception) when (exception is HttpRequestException or IOException or InvalidDataException or JsonException)
    {
        return new Response(id, "failed", exception.Message, InstalledPackages());
    }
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