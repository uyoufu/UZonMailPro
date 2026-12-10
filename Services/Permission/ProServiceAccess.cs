using Uamazing.Utils.Web.ResponseModel;
using UzonMail.ProPlugin.Services.License;
using UzonMail.Utils.Web.Access;

namespace UzonMail.ProPlugin.Services.Permission
{
    /// <summary>
    /// 主系统在需要时，会自动调用此服务，生成用户的 pro 权限码
    /// </summary>
    public class ProServiceAccess(LicenseAccessService functionAccess) : IAccessBuilder
    {
        public bool IsCacheable => false;

        /// <summary>
        /// 生成用户的 pro 权限码
        /// </summary>
        /// <param name="userIds"></param>
        /// <returns></returns>
        /// <exception cref="NotImplementedException"></exception>
        public Task<Dictionary<long, List<string>>> GenerateUserPermissionCodes(List<long> userIds)
        {
            var access = new HashSet<string>();

            // 隐藏赞助商
            var level = functionAccess.Current.LicenseType;
            if (level is LicenseType.Professional or LicenseType.Enterprise)
            {
                access.Add("hideSponsor");
                access.Add("professional");
            }

            // 企业版本
            if (level == LicenseType.Enterprise)
            {
                access.Add("enterprise");
            }

            // 转换成用户的授权码
            return Task.FromResult(userIds.ToDictionary(x => x, _ => access.ToList()));
        }
    }
}
