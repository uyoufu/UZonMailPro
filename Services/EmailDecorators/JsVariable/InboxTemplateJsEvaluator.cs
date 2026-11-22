using Jint;
using Microsoft.Extensions.Logging;
using UzonMail.CorePlugin.Services.EmailDecorator;
using UzonMail.DB.Managers.Cache;
using UzonMail.DB.SQL.Core.EmailSending;
using UzonMail.ProPlugin.Services.License;
using UzonMail.ProPlugin.SQL;
using UzonMail.ProPlugin.SQL.JsVariable;
using UzonMail.Utils.Web.Service;

namespace UzonMail.ProPlugin.Services.EmailDecorators.JsVariable;

public sealed class InboxTemplateJsEvaluator(
    SqlContextPro db,
    LicenseAccessService license,
    IDBCacheManager cacheManager,
    ILogger<InboxTemplateJsEvaluator> logger
) : IInboxTemplateJsEvaluator, IScopedService<IInboxTemplateJsEvaluator>
{
    public async Task<IReadOnlyDictionary<string, InboxTemplateValue>> EvaluateAsync(
        long userId,
        IReadOnlyList<string> expressions,
        InboxTemplateContext context,
        CancellationToken cancellationToken
    )
    {
        if (!await license.HasJsVariableAccess())
            return new Dictionary<string, InboxTemplateValue>();
        var cache = await cacheManager.GetCache<JsVariableCache, SqlContextPro>(db, userId);
        var sender = new EmailAddress
        {
            Email = context.SenderEmail ?? "",
            Name = context.SenderName
        };
        var recipient = new EmailAddress
        {
            Email = context.RecipientEmail ?? "",
            Name = context.RecipientName
        };
        var data = new UzonData
        {
            Source = cache.Source,
            SenderEmail = sender.Email,
            SenderAccount = sender,
            RecipientEmail = recipient.Email,
            RecipientContact = recipient,
            RecipientContacts = [recipient],
            Subject = context.Subject ?? "",
            Body = context.Body ?? ""
        };
        var result = new Dictionary<string, InboxTemplateValue>();
        foreach (var expression in expressions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var definition = cache.Functions.GetValueOrDefault(expression);
            if (
                definition is null
                && EmailVariableHelper.GetAllVariableNames("{{" + expression + "}}").Count != 0
            )
                continue;
            definition ??= new JsFunctionDefinition
            {
                Name = "templateValue",
                FunctionBody = expression
            };
            result[expression] = Evaluate(definition, data, cancellationToken);
        }
        return result;
    }

    private InboxTemplateValue Evaluate(
        JsFunctionDefinition definition,
        UzonData data,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var engine = new Engine(options =>
            {
                options.TimeoutInterval(TimeSpan.FromMilliseconds(500));
                options.LimitMemory(4_000_000);
                options.LimitRecursion(16);
                options.CancellationToken(cancellationToken);
            }).SetValue("uzonData", data);
            var value = engine.Execute(definition.GetFunctionDefinition()).Invoke(definition.Name);
            var text = value.IsString()
                ? value.AsString()
                : new Jint.Native.Json.JsonSerializer(engine).Serialize(value).ToString();
            return new InboxTemplateValue(text, true);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogDebug(
                "Template variable evaluation failed with {ErrorType}",
                error.GetType().Name
            );
            return new InboxTemplateValue(null, true, true);
        }
    }
}
