using Microsoft.EntityFrameworkCore;
using UzonMail.CorePlugin.Services.HostedServices;
using UzonMail.DB.SQL;
using UzonMail.DB.SQL.Core.Settings;
using UzonMail.ProPlugin.Services.License;

namespace UzonMail.ProPlugin.Services.HostedServices;

/// <summary>Loads the offline license before restoring Pro jobs and removes legacy credentials.</summary>
public sealed class LicenseUpdater(
    LicenseManagerService licenseManager,
    LocalLicenseStore store,
    SqlContext db
) : IScopedServiceAfterStarting
{
    public int Order => -100;

    public async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await db
            .AppSettings.IgnoreQueryFilters()
            .Where(setting =>
                setting.Key == "license"
                && setting.StringValue != null
                && (setting.Type == AppSettingType.System || setting.Type == AppSettingType.None)
            )
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(setting => setting.StringValue, (string?)null),
                stoppingToken
            );
        store.RemoveLegacyCode();
        await licenseManager.Load(stoppingToken);
    }
}
