namespace UzonMail.ProPlugin.Services.License;

/// <summary>Public license status. Contains no activation credentials.</summary>
public sealed record LicenseInfo(
    LicenseType LicenseType,
    DateTimeOffset ActiveDate,
    DateTimeOffset ExpireDate,
    DateTimeOffset LastUpdateDate
)
{
    internal static LicenseInfo Community { get; } =
        new(
            LicenseType.Community,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddYears(99),
            DateTimeOffset.UtcNow
        );
}
