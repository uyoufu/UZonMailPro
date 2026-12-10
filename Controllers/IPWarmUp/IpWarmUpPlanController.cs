using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Uamazing.Utils.Web.ResponseModel;
using UzonMail.CorePlugin.Services.SendCore;
using UzonMail.CorePlugin.Services.Settings;
using UzonMail.DB.Extensions;
using UzonMail.DB.SQL;
using UzonMail.DB.SQL.Core.EmailSending;
using UzonMail.ProPlugin.Controllers.Base;
using UzonMail.ProPlugin.Controllers.IPWarmUp.DTOs;
using UzonMail.ProPlugin.Services.IpWarmUp;
using UzonMail.ProPlugin.Services.License;
using UzonMail.ProPlugin.SQL;
using UzonMail.ProPlugin.SQL.IPWarmUp;
using UzonMail.Utils.Web.PagingQuery;
using UzonMail.Utils.Web.ResponseModel;

namespace UzonMail.ProPlugin.Controllers.IPWarmUp
{
    /// <summary>
    /// IP 预热计划控制器
    /// </summary>
    public class IpWarmUpPlanController(
        TokenService tokenService,
        SqlContextPro dbPro,
        SqlContext db,
        IpWarmUpTaskService ipWarmUpTaskService,
        SendingGroupService sendingGroupService,
        LicenseAccessService license
    ) : ControllerBasePro
    {
        /// <summary>
        /// 添加 IP 预热计划
        /// 使用 SendStartDate 和 SendEndDate 接收预热周期
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<ResponseResult<IpWarmUpUpPlan>> AddIpWarmUpPlan(
            [FromBody] WarmUpPlanData data
        )
        {
            if (!license.HasProfessionalAccess)
                return ResponseResult<IpWarmUpUpPlan>.Fail("IP 预热需要专业版授权");

            var tokenPayloads = tokenService.GetTokenPayloads();
            data.UserId = tokenPayloads.UserId;

            var plan = await ipWarmUpTaskService.CreatePlan(data);
            return plan.ToSuccessResponse();
        }

        /// <summary>
        /// 获取数据数量
        /// </summary>
        /// <returns></returns>
        [HttpGet("filtered-count")]
        public async Task<ResponseResult<int>> GetIpWarmUpPlanCount(string filter)
        {
            var userId = tokenService.GetUserSqlId();
            var dbSet = dbPro.IpWarmUpUpPlans.AsNoTracking().Where(x => x.UserId == userId);
            if (!string.IsNullOrEmpty(filter))
            {
                dbSet = dbSet.Where(x => x.Name.Contains(filter));
            }
            var count = await dbSet.CountAsync();
            return count.ToSuccessResponse();
        }

        /// <summary>
        /// 获取数据数据
        /// </summary>
        /// <param name="filter"></param>
        /// <param name="pagination"></param>
        /// <returns></returns>
        [HttpPost("filtered-data")]
        public async Task<ResponseResult<List<IpWarmUpUpPlan>>> GetIpWarmUpPlanData(
            string filter,
            Pagination pagination
        )
        {
            var userId = tokenService.GetUserSqlId();
            var dbSet = dbPro.IpWarmUpUpPlans.AsNoTracking().Where(x => x.UserId == userId);
            if (!string.IsNullOrEmpty(filter))
            {
                dbSet = dbSet.Where(x => x.Name.Contains(filter));
            }

            var results = await dbSet.Page(pagination).ToListAsync();
            return results.ToSuccessResponse();
        }

        /// <summary>
        /// 通过 ids 来删除数据
        /// </summary>
        /// <param name="Ids"></param>
        /// <returns></returns>
        [HttpDelete("ids")]
        public async Task<ResponseResult<bool>> DeleteIpWarmUpPlanDatas([FromBody] List<long> Ids)
        {
            var userId = tokenService.GetUserSqlId();

            // 查找属于自己的计划
            var selfPlans = await dbPro
                .IpWarmUpUpPlans.Where(x => x.UserId == userId && Ids.Contains(x.Id))
                .ToListAsync();

            // 停止对应的发件任务
            var sendingGroupIds = await dbPro
                .IpWarmUpUpTasks.Where(x => selfPlans.Select(x => x.Id).Contains(x.IPWarmUpPlanId))
                .Select(x => x.SendingGroupId)
                .ToListAsync();
            var sendingGroups = await db
                .SendingGroups.AsNoTracking()
                .Where(x => sendingGroupIds.Contains(x.Id))
                .ToListAsync();

            var message = "手动取消";
            foreach (var sendingGroup in sendingGroups)
            {
                await sendingGroupService.RemoveSendingGroupTask(sendingGroup, message);
                await sendingGroupService.UpdateSendingGroupStatus(
                    sendingGroup.Id,
                    SendingGroupStatus.Pause,
                    message
                );
            }

            // 删除计划
            await dbPro
                .IpWarmUpUpPlans.Where(x => x.UserId == userId && Ids.Contains(x.Id))
                .ExecuteDeleteAsync();

            // 删除关联的定时任务
            foreach (var planId in Ids)
            {
                await ipWarmUpTaskService.DeletePlanSchedule(planId);
            }

            return true.ToSuccessResponse();
        }

        /// <summary>
        /// 获取指定预热计划的最新发送组 ID
        /// </summary>
        /// <param name="planObjectId"></param>
        /// <returns></returns>
        [HttpGet("sendingGroupIds/latest")]
        public async Task<ResponseResult<long>> GetLatestSendingGroupOfSchedulePlan(
            string planObjectId
        )
        {
            var userId = tokenService.GetUserSqlId();

            var plan = await dbPro
                .IpWarmUpUpPlans.AsNoTracking()
                .Where(x => x.UserId == userId && x.ObjectId == planObjectId)
                .FirstOrDefaultAsync();
            if (plan == null)
                return 0L.ToSuccessResponse();

            var planTask = await dbPro
                .IpWarmUpUpTasks.Where(x => x.IPWarmUpPlanId == plan.Id)
                .OrderByDescending(x => x.Id)
                .FirstOrDefaultAsync();
            if (planTask == null)
                return 0L.ToSuccessResponse();

            return planTask.SendingGroupId.ToSuccessResponse();
        }
    }
}
