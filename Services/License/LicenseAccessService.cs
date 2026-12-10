using UzonMail.Utils.Web.Service;

namespace UzonMail.ProPlugin.Services.License;

/// <summary>Grants features from a verified, unexpired local license.</summary>
public sealed class LicenseAccessService : ISingletonService
{
    private LicenseInfo? _verified;

    public LicenseInfo Current
    {
        get
        {
            var verified = Volatile.Read(ref _verified);
            return verified is not null && verified.ExpireDate > DateTimeOffset.UtcNow
                ? verified
                : LicenseInfo.Community;
        }
    }

    internal SemaphoreSlim UpdateLock { get; } = new(1);

    internal void Publish(LicenseInfo? verified) => Volatile.Write(ref _verified, verified);

    public bool HasProfessionalAccess =>
        Current.LicenseType is LicenseType.Professional or LicenseType.Enterprise;

    public bool HasEnterpriseAccess => Current.LicenseType == LicenseType.Enterprise;

    public Task<bool> HasProLicense() => Task.FromResult(HasProfessionalAccess);

    public Task<bool> HasEnterpriseLicense() => Task.FromResult(HasEnterpriseAccess);

    public Task<bool> HasEmailTrackingAccess() => HasEnterpriseLicense();

    public Task<bool> HasUnsubscribeAccess() => HasEnterpriseLicense();

    public Task<bool> HasTiktokEmailCrawlerAccess() => HasEnterpriseLicense();

    public Task<bool> HasDynamicProxyAccess() => HasProLicense();

    public Task<bool> HasJsVariableAccess() => HasProLicense();
}
