using System.Text.Json;

/// <summary>
/// Log levels in the numbering Northstar's log call uses.
/// </summary>
static class LogLevel
{
    public const int Info = 0;
    public const int Warning = 1;
    public const int Error = 2;
}

/// <summary>
/// Files and folders the receiver uses inside one Northstar profile.
/// </summary>
sealed record ProfilePaths(string Profile)
{
    /// <summary>
    /// Gets the folder Northstar loads Thunderstore packages from.
    /// </summary>
    public string Packages => Path.Combine(Profile, "packages");

    /// <summary>
    /// Gets the Safe I/O folder the UI and the receiver exchange files in.
    /// </summary>
    public string Save => Path.Combine(Profile, "save_data", "Tojioo.ModBrowser");

    /// <summary>
    /// Gets the file the UI writes a request into.
    /// </summary>
    public string Request => Path.Combine(Save, "request.json");

    /// <summary>
    /// Gets the name a request is renamed to while the receiver handles it.
    /// </summary>
    public string Processing => Path.Combine(Save, "request.processing");

    /// <summary>
    /// Gets the file the UI polls for the answer.
    /// </summary>
    public string Response => Path.Combine(Save, "response.json");

    /// <summary>
    /// Gets the file an answer is written to before it replaces the response file.
    /// </summary>
    public string ResponseTemp => Path.Combine(Save, "response.tmp");

    /// <summary>
    /// Gets the file a running receiver keeps open, so a second one on the same profile stops.
    /// </summary>
    public string Lock => Path.Combine(Profile, "Tojioo.ModBrowser.lock");

    /// <summary>
    /// Gets the folder downloads are extracted in before they move into packages.
    /// </summary>
    public string Staging => Path.Combine(Profile, "Tojioo.ModBrowser.staging");

    /// <summary>
    /// Gets the folder plugin DLLs are moved to when their package folder can't be deleted.
    /// </summary>
    public string Trash => Path.Combine(Profile, "Tojioo.ModBrowser.trash");

    /// <summary>
    /// Gets the file listing package folders that are removed at the next start.
    /// </summary>
    public string Pending => Path.Combine(Profile, "Tojioo.ModBrowser.pending");
}

/// <summary>
/// Answers the UI's file requests for one Northstar profile.
/// </summary>
/// <remarks>A host calls <see cref="Start"/> once and then runs <see cref="RunAsync"/> for the rest of the session.</remarks>
sealed class Receiver
{
    /// <summary>
    /// Version of the plugin, sent in every response so the UI can compare it with the mod's version.
    /// </summary>
    public const string Version = ModVersion.Value;

    const int ResponseAttempts = 20;
    static readonly TimeSpan ResponseRetryDelay = TimeSpan.FromMilliseconds(50);

    readonly Action<int, string> log;
    readonly bool debug;
    readonly Packages packages;
    FileStream? lockFile;
    bool responsePending;

    /// <summary>
    /// Creates a receiver for one profile without touching any file.
    /// </summary>
    /// <param name="profileFolder">The Northstar profile folder, e.g. the game's R2Northstar folder.</param>
    /// <param name="log">The log target, called with a <see cref="LogLevel"/> value and a line.</param>
    /// <param name="debug">Whether to log every step and full exceptions.</param>
    /// <param name="deleteFolder">The delete strategy for package folders.</param>
    public Receiver(string profileFolder, Action<int, string> log, bool debug, Action<string> deleteFolder)
    {
        Paths = new ProfilePaths(Path.GetFullPath(profileFolder));
        this.log = log;
        this.debug = debug;
        packages = new Packages(Paths, log, debug, deleteFolder);
    }

    public ProfilePaths Paths { get; }

    /// <summary>
    /// Takes the profile lock, clears what the last session left and logs the ready line.
    /// </summary>
    /// <returns>True when the receiver may run, false when another receiver holds the profile.</returns>
    /// <remarks>Deletes the request, response, staging and trash files of the last session for good. A file that can't be deleted is logged and skipped. A missing profile folder throws.</remarks>
    public bool Start()
    {
        try
        {
            // Held for the whole session, its share mode makes a second receiver's open fail
            lockFile = new FileStream(Paths.Lock, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
        }
        catch (IOException exception) when (exception is not DirectoryNotFoundException)
        {
            log(LogLevel.Warning, "ModBrowser receiver: profile already in use");
            return false;
        }

        CleanStart();
        packages.RemovePending();
        log(LogLevel.Info, $"ModBrowser receiver {Version} ready, profile {Paths.Profile}{(debug ? " (debug)" : "")}");
        return true;
    }

    /// <summary>
    /// Handles one request every 500 ms until cancelled.
    /// </summary>
    /// <param name="cancellationToken">The token that ends the loop.</param>
    /// <remarks>Logs every failure and keeps running. Only cancellation ends it, with an <see cref="OperationCanceledException"/>.</remarks>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            // One failed request must not stop the receiver for the rest of the session
            try
            {
                await TickAsync();
            }
            catch (Exception exception)
            {
                log(LogLevel.Error, $"Request failed: {Describe(exception)}");
            }
        }
    }

    void CleanStart()
    {
        string[] files = [Paths.Request, Paths.Processing, Paths.Response, Paths.ResponseTemp];
        foreach (var file in files)
        {
            if (File.Exists(file))
            {
                TryDelete(file, () => File.Delete(file));
            }
        }

        string[] folders = [Paths.Staging, Paths.Trash];
        foreach (var folder in folders)
        {
            if (Directory.Exists(folder))
            {
                TryDelete(folder, () => Directory.Delete(folder, recursive: true));
            }
        }
    }

    void TryDelete(string path, Action delete)
    {
        try
        {
            delete();
            if (debug)
            {
                log(LogLevel.Info, $"Deleted {path}");
            }
        }
        catch (Exception exception)
        {
            log(LogLevel.Warning, $"Could not delete {path}: {Describe(exception)}");
        }
    }

    async Task TickAsync()
    {
        if (responsePending)
        {
            // A new answer would overwrite the held one, so nothing is claimed until it is out
            if (File.Exists(Paths.ResponseTemp) && !await TryReplaceResponseAsync())
            {
                return;
            }

            responsePending = false;
            File.Delete(Paths.Processing);
        }

        if (!TryClaim())
        {
            return;
        }

        var response = await HandleAsync();
        await File.WriteAllTextAsync(Paths.ResponseTemp, JsonSerializer.Serialize(response, ReceiverJson.Default.Response));
        log(LogLevel.Info, $"{response.Id} {response.Status}: {response.Message}");

        if (await TryReplaceResponseAsync())
        {
            File.Delete(Paths.Processing);
        }
        else
        {
            responsePending = true;
        }
    }

    bool TryClaim()
    {
        if (!File.Exists(Paths.Request))
        {
            return false;
        }

        // Renamed before handling, so a request the UI writes meanwhile waits for the next tick
        try
        {
            File.Move(Paths.Request, Paths.Processing, overwrite: true);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The UI may still be writing the file, the next tick tries again
            return false;
        }
    }

    async Task<Response> HandleAsync()
    {
        var id = "";

        // Every claimed request gets an answer, a failure becomes a failed one
        try
        {
            var text = await File.ReadAllTextAsync(Paths.Processing);
            if (debug)
            {
                log(LogLevel.Info, $"Request {text}");
            }

            var request = JsonSerializer.Deserialize(text, ReceiverJson.Default.Request);
            id = request?.Id ?? "";
            var package = request?.Package?.Trim() ?? "";

            // The UI waits 120 s, so an install or update has to answer before that
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(110));
            var (status, message) = request?.Type switch
            {
                "status" => ("ok", "Receiver running."),
                "install" => await packages.InstallAsync(package, deadline.Token),
                "update" => await packages.UpdateAsync(package, deadline.Token),
                "uninstall" => packages.Uninstall(package),
                _ => ("rejected", $"Unknown request type '{request?.Type}'."),
            };

            return new Response(id, status, message, packages.InstalledPackages(), Version);
        }
        catch (Exception exception)
        {
            if (debug)
            {
                log(LogLevel.Error, exception.ToString());
            }

            return new Response(id, "failed", exception.Message, packages.InstalledPackages(), Version);
        }
    }

    // The UI's file read holds the response file without delete sharing while it polls, so a replace can fail for a moment
    async Task<bool> TryReplaceResponseAsync()
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(Paths.ResponseTemp, Paths.Response, overwrite: true);
                if (debug && attempt > 1)
                {
                    log(LogLevel.Info, $"Response written after {attempt} attempts");
                }

                return true;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (attempt == ResponseAttempts)
                {
                    if (debug)
                    {
                        log(LogLevel.Info, $"Response held until the next tick: {exception.Message}");
                    }

                    return false;
                }

                await Task.Delay(ResponseRetryDelay);
            }
        }
    }

    string Describe(Exception exception) => debug ? exception.ToString() : exception.Message;
}