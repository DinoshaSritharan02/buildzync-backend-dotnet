using System.Security.Cryptography;

namespace BuildZync.Application.Identity.GoogleOidc;

public sealed class GoogleOidcOptions
{
    public const string SectionName = "BuildZync:GoogleOidc";

    public List<string> AllowedIssuers { get; set; } =
    [
        "https://accounts.google.com",
        "accounts.google.com"
    ];

    public List<string> AllowedAudiences { get; set; } = [];

    public string? OwnerFlutterAudience { get; set; }

    public string? ContractorAngularAudience { get; set; }

    public int AttemptLifetimeSeconds { get; set; } = 300;

    public bool EnableTestSigningKeys { get; set; } = false;

    public bool UseInMemoryAttemptStore { get; set; } = false;

    public List<RSA> SigningKeys { get; set; } = [];

    public string ResolveAudience(string clientPlatform) => clientPlatform switch
    {
        "FlutterOwner" => OwnerFlutterAudience ?? AllowedAudiences.FirstOrDefault() ?? "buildzync-owner-audience",
        "AngularContractor" => ContractorAngularAudience ?? AllowedAudiences.FirstOrDefault() ?? "buildzync-contractor-audience",
        _ => AllowedAudiences.FirstOrDefault() ?? ""
    };
}
