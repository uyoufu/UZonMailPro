using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using UzonMail.Utils.Web.Service;

namespace UzonMail.ProPlugin.Services.License;

/// <summary>Verifies signed UzonMail licenses against the deployment's trusted keys.</summary>
public sealed class LicenseTokenVerifier(IOptions<LicenseSigningOptions> options)
    : ISingletonService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal bool HasTrustedKeys => options.Value.PublicKeys.Count > 0;

    /// <summary>Returns claims only if their signature, product, device, and dates are valid.</summary>
    public LicenseInfo? Verify(string? token, string deviceId, DateTimeOffset now)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 4096)
            return null;

        try
        {
            var sections = token.Split('.');
            if (sections.Length != 3)
                return null;

            var header = JsonSerializer.Deserialize<Header>(
                Base64Url.DecodeFromChars(sections[0]),
                Json
            );
            if (
                header is not { Alg: "ES256", Typ: "uzon-license+jws", Kid.Length: > 0 }
                || !options.Value.PublicKeys.TryGetValue(header.Kid, out var publicKey)
            )
                return null;

            if (!HasValidSignature(sections, publicKey))
                return null;

            var claims = JsonSerializer.Deserialize<Claims>(
                Base64Url.DecodeFromChars(sections[1]),
                Json
            );
            return ReadLicense(claims, deviceId, now);
        }
        catch (Exception error)
            when (error
                    is FormatException
                        or JsonException
                        or CryptographicException
                        or ArgumentException
            )
        {
            return null;
        }
    }

    private static bool HasValidSignature(string[] sections, string publicKey)
    {
        using var verifier = ECDsa.Create();
        var keyBytes = Convert.FromBase64String(publicKey);
        verifier.ImportSubjectPublicKeyInfo(keyBytes, out var consumed);
        if (
            consumed != keyBytes.Length
            || verifier.ExportParameters(false).Curve.Oid.Value
                != ECCurve.NamedCurves.nistP256.Oid.Value
        )
            return false;

        var signature = Base64Url.DecodeFromChars(sections[2]);
        return signature.Length == 64
            && verifier.VerifyData(
                Encoding.ASCII.GetBytes($"{sections[0]}.{sections[1]}"),
                signature,
                HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation
            );
    }

    private static LicenseInfo? ReadLicense(Claims? claims, string deviceId, DateTimeOffset now)
    {
        if (
            claims is not { Version: 1, Product: "uzonmail" }
            || claims.DeviceId != deviceId
            || claims.ActivatedAt is not { } activatedAt
            || activatedAt > now
            || claims.ExpiresAt is not { } expiresAt
            || expiresAt <= now
            || expiresAt <= activatedAt
        )
            return null;

        var level = claims.LicenseLevel switch
        {
            "professional" => LicenseType.Professional,
            "enterprise" => LicenseType.Enterprise,
            _ => LicenseType.None
        };
        return level == LicenseType.None
            ? null
            : new LicenseInfo(level, activatedAt, expiresAt, activatedAt);
    }

    private sealed record Header(string? Alg, string? Typ, string? Kid);

    private sealed record Claims(
        int Version,
        string? Product,
        string? LicenseLevel,
        string? DeviceId,
        DateTimeOffset? ActivatedAt,
        DateTimeOffset? ExpiresAt
    );
}
