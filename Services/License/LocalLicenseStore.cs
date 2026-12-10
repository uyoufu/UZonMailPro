using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using UzonMail.Utils.Web.Service;

namespace UzonMail.ProPlugin.Services.License;

internal sealed record StoredLicense(string Code, string Token, string? PendingRelease = null);

public sealed class LocalLicenseStore(IHostEnvironment environment) : ISingletonService
{
    private readonly string _directory = Path.Combine(
        environment.ContentRootPath,
        "data",
        "license"
    );
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private IDataProtector CreateProtector()
    {
        var keys = Path.Combine(_directory, "keys");
        if (OperatingSystem.IsWindows())
            Directory.CreateDirectory(keys);
        else
            Directory.CreateDirectory(keys, OwnerOnly | UnixFileMode.UserExecute);

        return DataProtectionProvider
            .Create(
                new DirectoryInfo(keys),
                builder =>
                {
                    builder.SetApplicationName("UzonMail.OfflineLicense");
                    if (OperatingSystem.IsWindows())
                        builder.ProtectKeysWithDpapi();
                }
            )
            .CreateProtector("DeviceLicense.v1");
    }

    internal string GetDeviceId()
    {
        var path = Path.Combine(_directory, "device-id");
        if (!File.Exists(path))
        {
            var identifier = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
            try
            {
                WriteAtomic(path, identifier, overwrite: false);
            }
            catch (IOException) when (File.Exists(path))
            {
                // A concurrent call created the installation ID first.
            }
        }
        var deviceId = ReadBounded(path, 43);
        if (
            deviceId.Length != 43
            || !deviceId.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
        )
            throw new IOException("本机授权设备标识无效");
        return deviceId;
    }

    internal StoredLicense? Read()
    {
        var path = Path.Combine(_directory, "offline-license");
        if (!File.Exists(path))
            return null;

        return JsonSerializer.Deserialize<StoredLicense>(
            CreateProtector().Unprotect(ReadBounded(path, 16384))
        );
    }

    internal void Write(StoredLicense license) =>
        WriteAtomic(
            Path.Combine(_directory, "offline-license"),
            CreateProtector().Protect(JsonSerializer.Serialize(license)),
            overwrite: true
        );

    internal void Remove() => RemoveIfPresent("offline-license");

    internal void RemoveLegacyCode() => RemoveIfPresent("license-code.txt");

    private void RemoveIfPresent(string filename)
    {
        try
        {
            File.Delete(Path.Combine(_directory, filename));
        }
        catch (DirectoryNotFoundException)
        {
            // A fresh installation has no license directory.
        }
    }

    private static string ReadBounded(string path, int maximumLength)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > maximumLength)
            throw new IOException("本机授权文件大小无效");
        using var reader = new StreamReader(stream);
        var buffer = new char[maximumLength + 1];
        var length = reader.ReadBlock(buffer);
        if (length > maximumLength)
            throw new IOException("本机授权文件大小无效");
        return new string(buffer, 0, length);
    }

    private void WriteAtomic(string path, string value, bool overwrite)
    {
        Directory.CreateDirectory(_directory);
        var staging = Path.Combine(_directory, Path.GetRandomFileName());
        try
        {
            var options = new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write
            };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = OwnerOnly;
            using (var stream = new FileStream(staging, options))
            {
                stream.Write(Encoding.UTF8.GetBytes(value));
                stream.Flush(flushToDisk: true);
            }
            File.Move(staging, path, overwrite);
        }
        finally
        {
            File.Delete(staging);
        }
    }
}
