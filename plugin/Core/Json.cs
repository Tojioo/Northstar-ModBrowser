using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Request the game writes into the mod's save folder.
/// </summary>
record Request(string? Id, string? Type, string? Package);

/// <summary>
/// Answer the receiver writes back, always carrying the installed list and the receiver version.
/// </summary>
record Response(string Id, string Status, string Message, List<InstalledPackage> Installed, string Version);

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
partial class ReceiverJson : JsonSerializerContext;