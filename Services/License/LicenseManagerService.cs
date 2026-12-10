using System.Security.Cryptography;
using System.Text.Json;
using Uamazing.Utils.Web.ResponseModel;
using UzonMail.CorePlugin.Services.Config;
using UzonMail.Utils.Web.ResponseModel;
using UzonMail.Utils.Web.Service;

namespace UzonMail.ProPlugin.Services.License;

/// <summary>Coordinates explicit licensing operations and offline startup.</summary>
public sealed class LicenseManagerService(
    LocalLicenseStore store,
    LicenseAccessService access,
    LicenseTokenVerifier verifier,
    UzonServerLicenseClient client,
    DebugConfig debugConfig,
    ILogger<LicenseManagerService> logger
) : IScopedService
{
    public string GetDeviceId() => store.GetDeviceId();

    public LicenseInfo Current => access.Current;

    public Task<ResponseResult<LicenseInfo>> Activate(
        string code,
        CancellationToken cancellationToken
    )
    {
        code = code.Trim();
        if (code.Length != 43 || !code.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            return Task.FromResult(Fail("请输入有效的新版激活码"));

        if (!verifier.HasTrustedKeys)
            return Task.FromResult(Fail("当前部署尚未配置授权验签公钥"));

        return WithUpdateLock(ct => ActivateCore(code, ct), cancellationToken);
    }

    public Task<ResponseResult<LicenseInfo>> Refresh(CancellationToken cancellationToken) =>
        WithUpdateLock(RefreshCore, cancellationToken);

    public Task<ResponseResult<LicenseInfo>> Deactivate(CancellationToken cancellationToken) =>
        debugConfig.IsDemo
            ? Task.FromResult(Fail("演示环境下无法删除授权"))
            : WithUpdateLock(DeactivateCore, cancellationToken);

    public async Task Load(CancellationToken cancellationToken)
    {
        await access.UpdateLock.WaitAsync(cancellationToken);
        try
        {
            LoadStoredLicense();
        }
        catch (Exception error) when (IsStorageError(error))
        {
            logger.LogWarning("Could not load offline license ({ErrorType})", error.GetType().Name);
        }
        finally
        {
            access.UpdateLock.Release();
        }
    }

    private async Task<ResponseResult<LicenseInfo>> ActivateCore(
        string code,
        CancellationToken cancellationToken
    )
    {
        var stored = store.Read();
        if (!await ReleasePrevious(stored, cancellationToken))
            return Fail("旧授权解绑尚未完成，请先重试解绑");
        var deviceId = store.GetDeviceId();
        if (
            stored?.Code == code
            && verifier.Verify(stored.Token, deviceId, DateTimeOffset.UtcNow) is { } current
        )
        {
            access.Publish(current);
            return Success();
        }

        var response = await client.Activate(code, deviceId, cancellationToken);
        if (response.Status != LicenseResponseStatus.Success)
            return ServerFailure(response.Status);

        var license = verifier.Verify(response.Token, deviceId, DateTimeOffset.UtcNow);
        if (license is null || response.Token is null)
            return Fail("授权服务器返回的许可证无法验证");

        var pending = stored?.Code != code ? stored?.Code : null;
        var replacement = new StoredLicense(code, response.Token, pending);
        store.Write(replacement);
        access.Publish(license);
        try
        {
            await ReleasePrevious(replacement, cancellationToken);
        }
        catch (Exception error) when (IsStorageError(error))
        {
            logger.LogWarning(
                "Could not save old license release result ({ErrorType})",
                error.GetType().Name
            );
        }
        return Success();
    }

    private async Task<ResponseResult<LicenseInfo>> RefreshCore(CancellationToken cancellationToken)
    {
        var stored = LoadStoredLicense();
        return await ReleasePrevious(stored, cancellationToken)
            ? Success()
            : Fail("旧授权解绑尚未完成，请稍后重试");
    }

    private async Task<ResponseResult<LicenseInfo>> DeactivateCore(
        CancellationToken cancellationToken
    )
    {
        var stored = store.Read();
        if (!await ReleasePrevious(stored, cancellationToken))
            return Fail("旧授权解绑尚未完成，请稍后重试");

        if (
            stored is not null
            && verifier.Verify(stored.Token, store.GetDeviceId(), DateTimeOffset.UtcNow) is not null
        )
        {
            var response = await client.Deactivate(
                stored.Code,
                store.GetDeviceId(),
                cancellationToken
            );
            if (!ReleaseConfirmed(response))
                return ServerFailure(response.Status);
        }

        store.Remove();
        access.Publish(null);
        return Success();
    }

    private async Task<bool> ReleasePrevious(
        StoredLicense? stored,
        CancellationToken cancellationToken
    )
    {
        if (stored?.PendingRelease is not { } pending)
            return true;

        var response = await client.Deactivate(pending, store.GetDeviceId(), cancellationToken);
        if (!ReleaseConfirmed(response))
        {
            logger.LogWarning("Old license release is pending ({Status})", response.Status);
            return false;
        }

        store.Write(stored with { PendingRelease = null });
        return true;
    }

    private StoredLicense? LoadStoredLicense()
    {
        var stored = store.Read();
        access.Publish(
            stored is null
                ? null
                : verifier.Verify(stored.Token, store.GetDeviceId(), DateTimeOffset.UtcNow)
        );
        return stored;
    }

    private async Task<ResponseResult<LicenseInfo>> WithUpdateLock(
        Func<CancellationToken, Task<ResponseResult<LicenseInfo>>> action,
        CancellationToken cancellationToken
    )
    {
        await access.UpdateLock.WaitAsync(cancellationToken);
        try
        {
            return await action(cancellationToken);
        }
        catch (Exception error) when (IsStorageError(error))
        {
            logger.LogWarning(
                "Offline license storage operation failed ({ErrorType})",
                error.GetType().Name
            );
            return Fail("无法读取或保存本机授权，请检查数据目录");
        }
        finally
        {
            access.UpdateLock.Release();
        }
    }

    private static bool IsStorageError(Exception error) =>
        error
            is IOException
                or UnauthorizedAccessException
                or CryptographicException
                or JsonException;

    private static bool ReleaseConfirmed(LicenseResponse response) =>
        response.Status is LicenseResponseStatus.Success or LicenseResponseStatus.InvalidActivation;

    private ResponseResult<LicenseInfo> Success() => Current.ToSuccessResponse();

    private static ResponseResult<LicenseInfo> Fail(string message) =>
        ResponseResult<LicenseInfo>.Fail(message);

    private static ResponseResult<LicenseInfo> ServerFailure(LicenseResponseStatus status) =>
        status switch
        {
            LicenseResponseStatus.InvalidActivation => Fail("激活码无效、已过期或已撤销"),
            LicenseResponseStatus.DeviceLimitReached => Fail("激活码已达到设备名额上限"),
            _ => Fail("授权服务器暂时不可用，请稍后重试")
        };
}
