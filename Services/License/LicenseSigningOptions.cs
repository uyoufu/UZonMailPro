using UzonMail.Utils.Web.Configs;

namespace UzonMail.ProPlugin.Services.License;

/// <summary>Trusted ES256 public keys supplied by the deployment, indexed by key ID.</summary>
public sealed class LicenseSigningOptions : IAppOptions
{
    public Dictionary<string, string> PublicKeys { get; set; } = [];
}
