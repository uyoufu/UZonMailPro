using log4net;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json.Linq;
using Quartz;
using UzonMail.CorePlugin.Services.SendCore;
using UzonMail.DB.Extensions;
using UzonMail.DB.SQL;
using UzonMail.DB.SQL.Core.EmailSending;
using UzonMail.ProPlugin.Services.License;
using UzonMail.ProPlugin.SQL;
using UzonMail.ProPlugin.SQL.IPWarmUp;
using UzonMail.Utils.Json;
using UzonMail.Utils.Web.Service;

namespace UzonMail.ProPlugin.Services.IpWarmUp
{
    public class IpWarmUpTaskJob(
        SqlContextPro dbPro,
        SqlContext db,
        SendingGroupService sendingService,
        LicenseAccessService license
    ) : IJob, IScopedService
    {
        private static readonly ILog _logger = LogManager.GetLogger(typeof(IpWarmUpTaskJob));

        public async Task Execute(IJobExecutionContext context)
        {
            if (!license.HasProfessionalAccess)
                return;

            _logger.Info($" IP 预热计划开始执行");

            // 获取组 id
            var warmUpPlanId = context.JobDetail.JobDataMap.GetInt("id");
            if (warmUpPlanId == 0)
            {
                _logger.Warn("IP 预热计划 id 为空");
                return;
            }

            var plan = await dbPro.IpWarmUpUpPlans.FirstOrDefaultAsync(x => x.Id == warmUpPlanId);
            if (plan == null)
            {
                _logger.Warn($"未能匹配到 IP 预热计划: {warmUpPlanId}");
                return;
            }

            // 判断是否需要定制下一次任务
            if (plan.EndDate < DateTime.UtcNow)
            {
                await dbPro.IpWarmUpUpPlans.UpdateAsync(
                    x => x.Id == plan.Id,
                    y => y.SetProperty(p => p.Status, IpWarmUpUpStatus.Completed)
                );
                _logger.Info($"IP 预热计划 {plan.Id} 完成：已经至截止日期");
            }

            // 获取当前任务，若仍在进行中，则下一次再执行
            var lastPlanTask = await dbPro
                .IpWarmUpUpTasks.Where(x => x.IPWarmUpPlanId == plan.Id)
                .OrderByDescending(x => x.Id)
                .Take(1)
                .FirstOrDefaultAsync();

            var isSending = false;
            // 获取最后一次任务
            if (lastPlanTask != null)
            {
                // 判断是否在发送中
                var sendingGroup = await db
                    .SendingGroups.AsNoTracking()
                    .Where(x => x.Id == lastPlanTask.SendingGroupId)
                    .Select(x => new SendingGroup { Status = x.Status })
                    .FirstOrDefaultAsync();
                if (sendingGroup == null)
                {
                    isSending = false;
                }
                else
                {
                    isSending =
                        sendingGroup.Status != SendingGroupStatus.Cancel
                        && sendingGroup.Status != SendingGroupStatus.Finish;
                }
            }

            // 如果在发送中，则跳过
            if (!isSending)
            {
                await CreateWarmUpTaskAndSending(plan);
            }
            else
            {
                _logger.Info($"IP 预热计划 {plan.Id} 上一次发送任务仍在进行中，跳过本次发送");
            }
        }

        private async Task CreateWarmUpTaskAndSending(IpWarmUpUpPlan plan)
        {
            _logger.Info($"IP 预热计划 {plan.Id} 创建发送任务");

            // 生成发送组数据
            var sendingGroup = new SendingGroup
            {
                UserId = plan.UserId,

                Subjects = string.Join("\n", plan.Subjects),
                Body = plan.Body,

                // 获取模板
                Templates =
                    plan.TemplateIds.Count > 0
                        ? await db
                            .EmailTemplates.Where(x => plan.TemplateIds.Contains(x.Id))
                            .ToListAsync()
                        : [],

                // 获取 senderAccount
                SenderAccounts =
                    plan.SenderAccountIds.Count > 0
                        ? await db
                            .SenderAccounts.Where(x => plan.SenderAccountIds.Contains(x.Id))
                            .ToListAsync()
                        : [],

                // 获取 cc
                CcBoxes =
                    plan.CcIds.Count > 0
                        ? await db
                            .RecipientContacts.Where(x => plan.CcIds.Contains(x.Id))
                            .Select(x => new EmailAddress()
                            {
                                Id = x.Id,
                                ObjectId = x.ObjectId,
                                Email = x.Email,
                                Name = x.Name
                            })
                            .ToListAsync()
                        : [],

                // 获取 bcc
                BccBoxes =
                    plan.BccIds.Count > 0
                        ? await db
                            .RecipientContacts.Where(x => plan.BccIds.Contains(x.Id))
                            .Select(x => new EmailAddress()
                            {
                                Id = x.Id,
                                ObjectId = x.ObjectId,
                                Email = x.Email,
                                Name = x.Name
                            })
                            .ToListAsync()
                        : [],

                // 附件
                Attachments =
                    plan.AttachmentIds.Count > 0
                        ? await db
                            .FileUsages.Where(x => plan.AttachmentIds.Contains(x.Id))
                            .ToListAsync()
                        : [],
            };

            // 获取 recipientContact
            var countCalculator = new DailySendCountCalculator(
                plan.StartDate,
                plan.EndDate,
                plan.RecipientContactIds.Count,
                plan.SendCountChartPoints
            );
            var todaySendCount = countCalculator.GetCountForToday();
            if (todaySendCount == 0)
            {
                return;
            }

            // 随机生成收件箱索引
            var randRecipientContactIds = FisherYatesSample(
                plan.RecipientContactIds,
                todaySendCount
            );
            sendingGroup.Recipients = await db
                .RecipientContacts.Where(x => randRecipientContactIds.Contains(x.Id))
                .Select(x => new EmailAddress()
                {
                    Id = x.Id,
                    ObjectId = x.ObjectId,
                    Email = x.Email,
                    Name = x.Name
                })
                .ToListAsync();
            sendingGroup.TotalCount = sendingGroup.Recipients.Count;
            _logger.Info($"IP 预热计划 {plan.Id} 今日发送量为 {randRecipientContactIds.Count}");

            // 获取数据
            if (plan.Data != null)
            {
                var newArr = new JArray();
                foreach (var row in plan.Data)
                {
                    var recipientContact = row.SelectTokenOrDefault(
                        "recipientContact",
                        string.Empty
                    );
                    if (string.IsNullOrEmpty(recipientContact))
                        continue;

                    var existRecipientContact = sendingGroup.Recipients.FirstOrDefault(x =>
                        x.Email == recipientContact
                    );
                    if (existRecipientContact != null)
                    {
                        newArr.Add(row.DeepClone());
                    }
                }
                sendingGroup.Data = newArr;
            }

            // 创建并立即发件
            var newSendingGroup = await sendingService.CreateSendingGroup(sendingGroup);
            await sendingService.SendNow(newSendingGroup);

            // 添加发件任务记录
            var planTask = new IpWarmUpUpTask()
            {
                IPWarmUpPlanId = plan.Id,
                CreateDate = DateTime.UtcNow,
                SendingGroupId = newSendingGroup.Id,
                RecipientCount = sendingGroup.Recipients.Count,
                SenderAccountCount = sendingGroup.SenderAccounts.Count,
                Message = $"计划第 {plan.TasksCount + 1} 次发送，发送到 {sendingGroup.Recipients.Count} 个收件箱",
            };
            dbPro.IpWarmUpUpTasks.Add(planTask);

            // 保存发送次数
            await dbPro.IpWarmUpUpPlans.UpdateAsync(
                x => x.Id == plan.Id,
                y =>
                    y.SetProperty(p => p.TasksCount, plan.TasksCount + 1)
                        .SetProperty(p => p.Status, IpWarmUpUpStatus.InProgress)
            );
            await dbPro.SaveChangesAsync();
        }

        public static List<T> FisherYatesSample<T>(IEnumerable<T> source, int k, Random? rng = null)
        {
            ArgumentNullException.ThrowIfNull(source);
            rng ??= Random.Shared;
            var arr = source.ToArray();
            int n = arr.Length;
            if (k >= n)
                return [.. arr];

            // 完整洗牌（也可以只完成 n-1..n-k 的交换）
            for (int i = n - 1; i > 0; i--)
            {
                int j = rng.Next(0, i + 1);
                (arr[i], arr[j]) = (arr[j], arr[i]);
            }

            return [.. source.Take(k)];
        }
    }
}
