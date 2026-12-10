using System.ComponentModel.DataAnnotations;

namespace UzonMail.ProPlugin.Controllers.License.DTOs;

public sealed record ActivateLicenseRequest([Required, MaxLength(128)] string LicenseCode);
