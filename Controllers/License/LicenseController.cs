using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Uamazing.Utils.Web.ResponseModel;
using UzonMail.ProPlugin.Controllers.Base;
using UzonMail.ProPlugin.Controllers.License.DTOs;
using UzonMail.ProPlugin.Services.License;
using UzonMail.Utils.Web.ResponseModel;

namespace UzonMail.Pro.Controllers.License;

public sealed class LicenseController(LicenseManagerService licenseManager) : ControllerBasePro
{
    [Authorize(Roles = "Admin")]
    [HttpGet("device-id")]
    public ResponseResult<string> GetDeviceId() => licenseManager.GetDeviceId().ToSuccessResponse();

    [Authorize(Roles = "Admin")]
    [HttpPut]
    [RequestSizeLimit(4096)]
    public Task<ResponseResult<LicenseInfo>> UpdateLicense(
        [FromBody] ActivateLicenseRequest request,
        CancellationToken cancellationToken
    ) => licenseManager.Activate(request.LicenseCode, cancellationToken);

    [Authorize(Roles = "Admin")]
    [HttpDelete]
    public Task<ResponseResult<LicenseInfo>> RemoveLicense(CancellationToken cancellationToken) =>
        licenseManager.Deactivate(cancellationToken);

    [Authorize(Roles = "Admin")]
    [HttpPut("exist")]
    public Task<ResponseResult<LicenseInfo>> RefreshLicense(CancellationToken cancellationToken) =>
        licenseManager.Refresh(cancellationToken);

    [HttpGet]
    public ResponseResult<LicenseInfo> GetLicense() => licenseManager.Current.ToSuccessResponse();
}
