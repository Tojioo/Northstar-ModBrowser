using System.Buffers;
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;

/// <summary>
/// Installs, updates and removes Thunderstore packages in the profile's packages folder.
/// </summary>
sealed class Packages
{
    const string PackageListUrl = "https://northstar.thunderstore.io/api/v1/package/";
    const string TimedOut = "Timed out.";
    const int MoveAttempts = 20;
    static readonly TimeSpan MoveRetryDelay = TimeSpan.FromMilliseconds(100);
    static readonly TimeSpan CatalogLifetime = TimeSpan.FromMinutes(5);
    static readonly SearchValues<char> InvalidNameChars = SearchValues.Create(Path.GetInvalidFileNameChars());

    // Northstar itself and a mod manager break the install when they land in the packages folder
    static readonly string[] BlockedPackages = ["northstar-Northstar", "northstar-NorthstarReleaseCandidate", "ebkr-r2modman"];

    // Its own plugin is loaded while the game runs, so ModBrowser can't replace itself
    const string OwnPackage = "Tojioo-ModBrowser";

    readonly ProfilePaths paths;
    readonly Action<int, string> log;
    readonly bool debug;
    readonly Action<string> deleteFolder;
    readonly HttpClient http;
    Dictionary<string, ThunderstorePackage>? cachedCatalog;
    long catalogLoadedAt;

    /// <summary>
    /// Creates the package handling for one profile.
    /// </summary>
    /// <param name="paths">The profile's files and folders.</param>
    /// <param name="log">The log target, called with a <see cref="LogLevel"/> value and a line.</param>
    /// <param name="debug">Whether to log every step and full exceptions.</param>
    /// <param name="deleteFolder">The delete strategy for package folders.</param>
    public Packages(ProfilePaths paths, Action<int, string> log, bool debug, Action<string> deleteFolder)
    {
        this.paths = paths;
        this.log = log;
        this.debug = debug;
        this.deleteFolder = deleteFolder;

        // The request's deadline is the only time limit, the default timeout would cut a long download short
        http = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Brotli })
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"Tojioo.ModBrowser/{Receiver.Version}");
    }

    /// <summary>
    /// Installs the latest version of a package and its missing dependencies.
    /// </summary>
    /// <param name="requested">The package name as Owner-Name.</param>
    /// <param name="cancellationToken">The request's deadline.</param>
    /// <returns>The answer's status and message.</returns>
    /// <remarks>A package that fails to install leaves no folder behind. Dependencies installed before it stay and are named in the message.</remarks>
    /// <exception cref="TimeoutException">Thrown when the deadline ends while the package list loads.</exception>
    public async Task<(string Status, string Message)> InstallAsync(string requested, CancellationToken cancellationToken)
    {
        var catalog = await LoadCatalogAsync(cancellationToken);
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

        var (status, message) = await InstallWithDependenciesAsync(package, catalog, cancellationToken);
        return status == "ok" ? (status, $"{message} Reload mods to apply.") : (status, message);
    }

    /// <summary>
    /// Replaces the installed versions of a package with the latest one.
    /// </summary>
    /// <param name="requested">The package name as Owner-Name.</param>
    /// <param name="cancellationToken">The request's deadline.</param>
    /// <returns>The answer's status and message.</returns>
    /// <remarks>The old versions are removed only after the new one is in place.</remarks>
    /// <exception cref="TimeoutException">Thrown when the deadline ends while the package list loads.</exception>
    public async Task<(string Status, string Message)> UpdateAsync(string requested, CancellationToken cancellationToken)
    {
        var catalog = await LoadCatalogAsync(cancellationToken);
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

        var (status, message) = await InstallWithDependenciesAsync(package, catalog, cancellationToken);
        if (status != "ok")
        {
            return (status, message);
        }

        var (removeStatus, removeMessage) = RemoveFolders(oldFolders);
        return (removeStatus, $"{message} {removeMessage}");
    }

    /// <summary>
    /// Removes every installed version of a package.
    /// </summary>
    /// <param name="requested">The package name as Owner-Name.</param>
    /// <returns>The answer's status and message.</returns>
    /// <remarks>A folder that can't be deleted, even with its plugin DLLs moved to the trash, goes on the pending list and still counts as removed.</remarks>
    public (string Status, string Message) Uninstall(string requested)
    {
        var folders = InstalledFolders(requested);
        if (folders.Count == 0)
        {
            return ("rejected", $"{requested} is not installed.");
        }

        return RemoveFolders(folders);
    }

    /// <summary>
    /// Lists the package folders in the profile's packages folder.
    /// </summary>
    /// <returns>The installed packages sorted by name, or an empty list when the folder can't be read.</returns>
    /// <remarks>Leaves out folders on the pending list, because they go at the next start.</remarks>
    public List<InstalledPackage> InstalledPackages()
    {
        try
        {
            if (!Directory.Exists(paths.Packages))
            {
                return [];
            }

            var pending = PendingFolders();
            return Directory.EnumerateDirectories(paths.Packages)
                .Select(Path.GetFileName)
                .Where(name => !pending.Contains(name!))
                .Select(name => ParseFolderName(name!))
                .OfType<InstalledPackage>()
                .OrderBy(installed => installed.Package, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception exception)
        {
            log(LogLevel.Warning, $"Listing packages failed: {exception.Message}");
            return [];
        }
    }

    /// <summary>
    /// Removes the package folders a former session couldn't delete.
    /// </summary>
    /// <remarks>Meant to run before Northstar loads mods, while nothing holds their files. A folder that still can't be removed leaves the list too and counts as installed again. Never throws.</remarks>
    public void RemovePending()
    {
        try
        {
            if (!File.Exists(paths.Pending))
            {
                return;
            }

            var folders = PendingFolders();
            File.Delete(paths.Pending);
            foreach (var folder in folders)
            {
                var path = Path.Combine(paths.Packages, folder);
                if (!Directory.Exists(path))
                {
                    continue;
                }

                var error = TryDeleteFolder(path);
                if (error is not null)
                {
                    log(LogLevel.Warning, $"Could not remove {folder} at start, it stays installed: {error}");
                }
            }
        }
        catch (Exception exception)
        {
            log(LogLevel.Warning, $"Pending removals failed: {Describe(exception)}");
        }
    }

    async Task<(string Status, string Message)> InstallWithDependenciesAsync(ThunderstorePackage package, Dictionary<string, ThunderstorePackage> catalog, CancellationToken cancellationToken)
    {
        List<ThunderstorePackage> order = [];
        List<string> missing = [];
        CollectInstallOrder(package, catalog, order, missing, []);
        if (missing.Count > 0)
        {
            return ("failed", $"Dependencies not found on Thunderstore: {string.Join(", ", missing)}.");
        }

        // NTFS ignores case, so this also catches a folder whose name differs from the package only in case
        var existing = order
            .Select(item => item.Versions[0].FullName)
            .FirstOrDefault(folder => Directory.Exists(Path.Combine(paths.Packages, folder)));
        if (existing is not null)
        {
            return ("rejected", $"{existing} already exists in packages.");
        }

        List<string> installed = [];
        foreach (var item in order)
        {
            var error = await InstallLatestAsync(item, cancellationToken);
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
    void CollectInstallOrder(ThunderstorePackage package, Dictionary<string, ThunderstorePackage> catalog, List<ThunderstorePackage> order, List<string> missing, HashSet<string> seen)
    {
        if (!seen.Add(package.FullName))
        {
            return;
        }

        foreach (var dependency in package.Versions[0].Dependencies)
        {
            var name = PackageName(dependency);
            if (BlockedPackages.Contains(name) || name == OwnPackage || IsInstalled(name))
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

    // Returns the error instead of throwing, so the caller can still name the packages installed before it
    async Task<string?> InstallLatestAsync(ThunderstorePackage package, CancellationToken cancellationToken)
    {
        var latest = package.Versions[0];
        var staged = Path.Combine(paths.Staging, Guid.NewGuid().ToString("N"));
        var zip = staged + ".zip";

        try
        {
            Directory.CreateDirectory(paths.Staging);
            await DownloadAsync(latest.DownloadUrl, zip, cancellationToken);
            await ZipFile.ExtractToDirectoryAsync(zip, staged, cancellationToken);

            if (!File.Exists(Path.Combine(staged, "manifest.json")) || !Directory.Exists(Path.Combine(staged, "mods")))
            {
                return "archive has no manifest.json and mods folder";
            }

            await MoveIntoPackagesAsync(staged, Path.Combine(paths.Packages, latest.FullName), cancellationToken);
            return null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return TimedOut;
        }
        catch (Exception exception)
        {
            if (debug)
            {
                log(LogLevel.Error, exception.ToString());
            }

            return exception.Message;
        }
        finally
        {
            DeleteStaged(zip, staged);
        }
    }

    async Task DownloadAsync(string url, string zip, CancellationToken cancellationToken)
    {
        if (debug)
        {
            log(LogLevel.Info, $"Downloading {url}");
        }

        // Streamed to disk, so a large package never sits in memory as a whole
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        await using (var file = File.Create(zip))
        {
            await response.Content.CopyToAsync(file, cancellationToken);
        }

        if (debug)
        {
            log(LogLevel.Info, $"Downloaded {new FileInfo(zip).Length} bytes to {zip}");
        }
    }

    // Defender or the indexer may still hold the freshly extracted files open
    async Task MoveIntoPackagesAsync(string staged, string target, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(paths.Packages);
        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                Directory.Move(staged, target);
                if (debug)
                {
                    log(LogLevel.Info, $"Moved {staged} to {target} on attempt {attempt}");
                }

                return;
            }
            catch (Exception exception) when (attempt < MoveAttempts && exception is IOException or UnauthorizedAccessException)
            {
                if (debug)
                {
                    log(LogLevel.Info, $"Move attempt {attempt} failed: {exception.Message}");
                }

                await Task.Delay(MoveRetryDelay, cancellationToken);
            }
        }
    }

    void DeleteStaged(string zip, string staged)
    {
        try
        {
            if (File.Exists(zip))
            {
                File.Delete(zip);
            }

            if (Directory.Exists(staged))
            {
                Directory.Delete(staged, recursive: true);
            }
        }
        catch (Exception exception)
        {
            log(LogLevel.Warning, $"Could not delete {staged}: {Describe(exception)}");
        }
    }

    async Task<Dictionary<string, ThunderstorePackage>> LoadCatalogAsync(CancellationToken cancellationToken)
    {
        if (cachedCatalog is not null && Stopwatch.GetElapsedTime(catalogLoadedAt) < CatalogLifetime)
        {
            if (debug)
            {
                log(LogLevel.Info, $"Catalog cached, {cachedCatalog.Count} packages");
            }

            return cachedCatalog;
        }

        List<ThunderstorePackage> packages;
        try
        {
            packages = await http.GetFromJsonAsync(PackageListUrl, ReceiverJson.Default.ListThunderstorePackage, cancellationToken) ?? [];
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("Timed out loading the package list.");
        }

        // Thunderstore has names that differ only in case, a case-insensitive key would collide
        cachedCatalog = packages.ToDictionary(package => package.FullName, StringComparer.Ordinal);
        catalogLoadedAt = Stopwatch.GetTimestamp();
        if (debug)
        {
            log(LogLevel.Info, $"Catalog fetched, {cachedCatalog.Count} packages");
        }

        return cachedCatalog;
    }

    // Tries every folder, so one that can't be removed doesn't keep the others
    (string Status, string Message) RemoveFolders(List<string> folders)
    {
        List<string> removed = [];
        List<string> pending = [];
        List<string> failed = [];
        foreach (var folder in folders)
        {
            var path = Path.Combine(paths.Packages, folder);
            var error = TryDeleteFolder(path);
            if (error is not null)
            {
                // Windows renames a loaded plugin DLL but won't delete it, so the folder may go once its DLLs are out
                MovePluginsToTrash(path);
                error = TryDeleteFolder(path);
            }

            if (error is null)
            {
                removed.Add(folder);
            }
            else if (TryAddPending(folder))
            {
                pending.Add(folder);
            }
            else
            {
                failed.Add($"Could not remove {folder}: {error}");
            }
        }

        List<string> sentences = [];
        if (removed.Count > 0)
        {
            sentences.Add($"Removed {string.Join(", ", removed)}.");
        }

        sentences.AddRange(pending.Select(folder => $"{folder} is removed at the next game start."));
        sentences.AddRange(failed);
        if (failed.Count > 0)
        {
            return ("failed", string.Join(" ", sentences));
        }

        // Northstar loads a pending folder again on a mod reload, only a restart removes it before mods load
        sentences.Add(pending.Count == 0 ? "Reload mods to apply." : "Restart the game to apply.");
        return ("ok", string.Join(" ", sentences));
    }

    void MovePluginsToTrash(string folder)
    {
        var plugins = Path.Combine(folder, "plugins");
        if (!Directory.Exists(plugins))
        {
            return;
        }

        try
        {
            var dlls = Directory.GetFiles(plugins, "*.dll", SearchOption.AllDirectories);
            if (dlls.Length > 0)
            {
                Directory.CreateDirectory(paths.Trash);
            }

            foreach (var dll in dlls)
            {
                var target = Path.Combine(paths.Trash, $"{Guid.NewGuid():N}.dll.old");
                File.Move(dll, target);
                if (debug)
                {
                    log(LogLevel.Info, $"Moved {dll} to {target}");
                }
            }
        }
        catch (Exception exception)
        {
            log(LogLevel.Warning, $"Could not move the plugins of {folder} to the trash: {Describe(exception)}");
        }
    }

    bool TryAddPending(string folder)
    {
        try
        {
            File.AppendAllLines(paths.Pending, [folder]);
            if (debug)
            {
                log(LogLevel.Info, $"Added {folder} to the pending removals");
            }

            return true;
        }
        catch (Exception exception)
        {
            log(LogLevel.Warning, $"Could not add {folder} to the pending removals: {Describe(exception)}");
            return false;
        }
    }

    // Only plain folder names count, so an edited list can't send a path outside packages to the delete strategy
    HashSet<string> PendingFolders()
    {
        if (!File.Exists(paths.Pending))
        {
            return [];
        }

        return File.ReadAllLines(paths.Pending)
            .Select(line => line.Trim())
            .Where(line => ParseFolderName(line) is not null && !line.AsSpan().ContainsAny(InvalidNameChars))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    // Returns null once the folder is gone, else the reason it stays
    string? TryDeleteFolder(string folder)
    {
        try
        {
            deleteFolder(folder);
            if (debug)
            {
                log(LogLevel.Info, $"Deleted {folder}");
            }

            return null;
        }
        catch (Exception exception)
        {
            if (debug)
            {
                log(LogLevel.Info, $"Deleting {folder} failed: {exception}");
            }

            return exception.Message;
        }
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

        if (package.FullName == OwnPackage)
        {
            return $"{OwnPackage} can't change itself. Use a mod manager or the release zip.";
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

    List<string> InstalledFolders(string package) =>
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

    // Thunderstore owner and package names contain no dashes, so a folder name splits into owner, name and version
    static InstalledPackage? ParseFolderName(string name)
    {
        if (name.AsSpan().Count('-') != 2)
        {
            return null;
        }

        var dash = name.LastIndexOf('-');
        return new InstalledPackage(name[..dash], name[(dash + 1)..]);
    }

    string Describe(Exception exception) => debug ? exception.ToString() : exception.Message;
}