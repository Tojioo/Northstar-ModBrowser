#!/usr/bin/env dotnet
#:include Core/Json.cs
#:include Core/Packages.cs
#:include Core/Receiver.cs

var profile = args.FirstOrDefault(argument => !argument.StartsWith("--", StringComparison.Ordinal));
if (profile is null)
{
    Console.Error.WriteLine("Usage: dotnet run plugin/ReceiverHost.cs -- <profileFolder> [--debug]");
    return 1;
}

var receiver = new Receiver(profile, Log, args.Contains("--debug"), path => Directory.Delete(path, recursive: true));
if (!receiver.Start())
{
    return 1;
}

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    // Lets the loop end through cancellation instead of the runtime ending the process
    eventArgs.Cancel = true;
    stop.Cancel();
};

try
{
    await receiver.RunAsync(stop.Token);
}
catch (OperationCanceledException)
{
}

return 0;

static void Log(int level, string message)
{
    var prefix = level switch
    {
        LogLevel.Warning => "warn",
        LogLevel.Error => "error",
        _ => "info",
    };

    Console.WriteLine($"{prefix} {message}");
}