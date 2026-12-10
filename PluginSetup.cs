using UzonMail.DB.SQL;
using UzonMail.ProPlugin.Services.License;
using UzonMail.ProPlugin.SQL;
using UzonMail.Utils.Plugin;
using UzonMail.Utils.Web;

namespace UzonMail.ProPlugin
{
    /// <summary>
    /// 加载插件
    /// </summary>
    public class PluginSetup : IPlugin
    {
        public int Priority => 1;

        public void ConfigureServices(IHostApplicationBuilder hostBuilder)
        {
            var services = hostBuilder.Services;
            services
                .AddHttpClient(
                    UzonServerLicenseClient.ClientName,
                    client =>
                    {
                        client.BaseAddress = UzonServerLicenseClient.BaseUri;
                        client.Timeout = TimeSpan.FromSeconds(10);
                        client.MaxResponseContentBufferSize = 16 * 1024;
                    }
                )
                .ConfigurePrimaryHttpMessageHandler(
                    () => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }
                );

            // 添加数据库上下文
            services.AddSqlContext<SqlContextPro, PostgreSqlContextPro, SqLiteContextPro>(
                hostBuilder.Configuration
            );
        }

        public void ConfigureApp(IApplicationBuilder app) { }
    }
}
