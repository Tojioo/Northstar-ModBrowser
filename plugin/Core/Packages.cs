/// <summary>
/// Installs, updates and removes Thunderstore packages in the profile's packages folder.
/// </summary>
/// <remarks>Install, update, uninstall and pending removal are stubs until the package handling moves here.</remarks>
sealed class Packages
{
    static readonly (string Status, string Message) NotImplemented = ("failed", "Not implemented yet.");

    readonly ProfilePaths paths;
    readonly Action<int, string> log;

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
    }

    /// <summary>
    /// Installs the latest version of a package and its missing dependencies.
    /// </summary>
    /// <param name="requested">The package name as Owner-Name.</param>
    /// <param name="cancellationToken">The request's deadline.</param>
    /// <returns>The answer's status and message.</returns>
    public Task<(string Status, string Message)> InstallAsync(string requested, CancellationToken cancellationToken) => Task.FromResult(NotImplemented);

    /// <summary>
    /// Replaces the installed versions of a package with the latest one.
    /// </summary>
    /// <param name="requested">The package name as Owner-Name.</param>
    /// <param name="cancellationToken">The request's deadline.</param>
    /// <returns>The answer's status and message.</returns>
    public Task<(string Status, string Message)> UpdateAsync(string requested, CancellationToken cancellationToken) => Task.FromResult(NotImplemented);

    /// <summary>
    /// Removes every installed version of a package.
    /// </summary>
    /// <param name="requested">The package name as Owner-Name.</param>
    /// <returns>The answer's status and message.</returns>
    public (string Status, string Message) Uninstall(string requested) => NotImplemented;

    /// <summary>
    /// Lists the package folders in the profile's packages folder.
    /// </summary>
    /// <returns>The installed packages sorted by name, or an empty list when the folder can't be read.</returns>
    public List<InstalledPackage> InstalledPackages()
    {
        try
        {
            if (!Directory.Exists(paths.Packages))
            {
                return [];
            }

            return Directory.EnumerateDirectories(paths.Packages)
                .Select(folder => ParseFolderName(Path.GetFileName(folder)))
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
    public void RemovePending()
    {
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
}