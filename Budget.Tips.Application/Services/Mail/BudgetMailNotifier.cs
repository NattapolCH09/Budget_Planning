using System.Text;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Common;
using Budget.Tips.Application.Models.Mail;
using Budget.Tips.Application.ViewModels.Mail;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Budget.Tips.Application.Services.Mail;

/// <summary>
/// Wires the 4 budget-workflow mail events (SUBMIT / SEND_TO_UPDATE / REQ_REVISE /
/// SUBMIT_REVISED) to IEmailSender. NON-NEGOTIABLE: NotifyAsync's entire body runs inside one
/// try/catch that logs and returns — it must NEVER throw, so a mail failure can never block or
/// undo a status transition that has already committed. Mirrors BudgetReviewActionHandler's
/// PromoteToForecastAsync / SnapshotApprovedRequestAsync defensive wrappers.
/// </summary>
public sealed class BudgetMailNotifier : IBudgetMailNotifier
{
    private readonly IEmailSender                _emailSender;
    private readonly IMailTemplateRepository      _templates;
    private readonly IMailRecipientRepository     _recipients;
    private readonly IUserPermissionRepository    _users;
    private readonly IBudgetRequestRepository     _requests;
    private readonly MailNotifierOptions          _options;
    private readonly ILogger<BudgetMailNotifier>  _logger;

    public BudgetMailNotifier(
        IEmailSender                  emailSender,
        IMailTemplateRepository       templates,
        IMailRecipientRepository      recipients,
        IUserPermissionRepository     users,
        IBudgetRequestRepository      requests,
        IOptions<MailNotifierOptions> options,
        ILogger<BudgetMailNotifier>   logger)
    {
        _emailSender = emailSender;
        _templates   = templates;
        _recipients  = recipients;
        _users       = users;
        _requests    = requests;
        _options     = options.Value;
        _logger      = logger;
    }

    public async Task NotifyAsync(
        MailEvent evt, long requestId, string actionBy, string? remark, CancellationToken ct = default)
    {
        var eventCode = evt.ToEventCode();
        try
        {
            var template = await _templates.GetAsync(eventCode, ct);
            if (template is null || !template.IsActive)
            {
                _logger.LogInformation("BudgetMailNotifier: no active template for {EventCode} — skipping", eventCode);
                return;
            }

            var ctx = await _requests.GetMailContextAsync(requestId, ct);
            if (ctx is null)
            {
                _logger.LogWarning(
                    "BudgetMailNotifier: no request context for REQUEST_ID={RequestId} ({EventCode}) — skipping",
                    requestId, eventCode);
                return;
            }

            var resolved = await ResolveRecipientsAsync(evt, ctx.MapId, ctx.CreatedBy, ct);

            if (resolved.UsedFallback)
            {
                _logger.LogWarning(
                    "BudgetMailNotifier: used FallbackTo for {EventCode} req {RequestCode} — " +
                    "reviewer unresolved (USER.ROLE not available yet).",
                    eventCode, ctx.RequestCode);
            }

            if (resolved.To.Count == 0)
            {
                _logger.LogInformation(
                    "BudgetMailNotifier: no recipients resolved for {EventCode} req {RequestCode} " +
                    "(reviewers may be unresolved until USER.ROLE exists)",
                    eventCode, ctx.RequestCode);
                return;
            }

            var to  = resolved.To;
            var cc  = resolved.Cc;
            var bcc = resolved.Bcc;

            var subject = Render(template.Subject ?? "", evt, ctx, actionBy, remark);
            var body    = Render(template.Body    ?? "", evt, ctx, actionBy, remark);

            // SmtpEmailSender already no-ops when Mail:Enabled=false.
            var message = new EmailMessage(to, cc, bcc, subject, body, template.IsHtml);
            await _emailSender.SendAsync(message, ct);

            // Recipient addresses at Debug only.
            _logger.LogInformation(
                "BudgetMailNotifier: sent {EventCode} for req {RequestCode} " +
                "(to={ToCount} cc={CcCount} bcc={BccCount})",
                eventCode, ctx.RequestCode, to.Count, cc.Count, bcc.Count);
            _logger.LogDebug(
                "BudgetMailNotifier recipients: to=[{To}] cc=[{Cc}] bcc=[{Bcc}]",
                string.Join(",", to), string.Join(",", cc), string.Join(",", bcc));
        }
        catch (Exception ex)
        {
            // NON-NEGOTIABLE: never throw — a mail failure must never block/undo a workflow
            // action whose status write has already committed.
            _logger.LogError(ex,
                "BudgetMailNotifier: unexpected error notifying {EventCode} for REQUEST_ID={RequestId}",
                eventCode, requestId);
        }
    }

    /// <inheritdoc/>
    public async Task NotifyBulkAsync(
        MailEvent evt, IReadOnlyList<long> requestIds, string actionBy, string? remark,
        CancellationToken ct = default)
    {
        if (requestIds is not { Count: > 0 }) return;

        // One request → the regular per-request template reads better than a 1-row digest.
        if (requestIds.Count == 1)
        {
            await NotifyAsync(evt, requestIds[0], actionBy, remark, ct);
            return;
        }

        var bulkCode = evt == MailEvent.SubmitRevised ? "SUBMIT_REVISED_BULK" : "SUBMIT_BULK";
        try
        {
            var template = await _templates.GetAsync(bulkCode, ct);
            if (template is null)
            {
                // Older DB without the bulk templates yet — degrade to one mail per request
                // rather than silently notifying nobody.
                _logger.LogWarning(
                    "BudgetMailNotifier: no {BulkCode} template — falling back to per-request mail",
                    bulkCode);
                foreach (var id in requestIds)
                    await NotifyAsync(evt, id, actionBy, remark, ct);
                return;
            }
            if (!template.IsActive)
            {
                _logger.LogInformation(
                    "BudgetMailNotifier: {BulkCode} template inactive — skipping bulk mail", bulkCode);
                return;
            }

            var contexts = new List<MailRequestContext>(requestIds.Count);
            foreach (var id in requestIds)
            {
                var c = await _requests.GetMailContextAsync(id, ct);
                if (c is not null) contexts.Add(c);
            }
            if (contexts.Count == 0)
            {
                _logger.LogWarning(
                    "BudgetMailNotifier: no request contexts resolved for {BulkCode} — skipping", bulkCode);
                return;
            }

            // One bulk click = one department, so recipients resolve once from the first request.
            var first    = contexts[0];
            var resolved = await ResolveRecipientsAsync(evt, first.MapId, createdBy: null, ct);
            if (resolved.To.Count == 0)
            {
                _logger.LogInformation(
                    "BudgetMailNotifier: no recipients resolved for {BulkCode} — skipping", bulkCode);
                return;
            }

            // No amounts in the list by design (user request 2026-07-22) — header TOTAL_BUDGET
            // is often 0 at submit time, and the accounting team reviews figures in the app,
            // not the mail. {GrandTotal} stays available for templates that still want it.
            var list  = new StringBuilder();
            var grand = 0m;
            for (var i = 0; i < contexts.Count; i++)
            {
                var c = contexts[i];
                grand += c.TotalAmount;
                list.Append(i + 1).Append(". ").Append(BuildBudgetTitle(c)).Append("\r\n")
                    .Append("   ").Append(BuildDetailUrl(c)).Append("\r\n");
            }
            var listText = list.ToString().TrimEnd();

            string Expand(string s) => (s ?? "")
                .Replace("{RequestList}",  listText)
                .Replace("{RequestCount}", contexts.Count.ToString())
                .Replace("{GrandTotal}",   grand.ToString("N2"));

            var subject = Render(Expand(template.Subject ?? ""), evt, first, actionBy, remark);
            var body    = Render(Expand(template.Body    ?? ""), evt, first, actionBy, remark);

            await _emailSender.SendAsync(
                new EmailMessage(resolved.To, resolved.Cc, resolved.Bcc, subject, body, template.IsHtml), ct);

            _logger.LogInformation(
                "BudgetMailNotifier: sent {BulkCode} digest for {Count} request(s) " +
                "(to={ToCount} cc={CcCount} bcc={BccCount})",
                bulkCode, contexts.Count, resolved.To.Count, resolved.Cc.Count, resolved.Bcc.Count);
        }
        catch (Exception ex)
        {
            // Same contract as NotifyAsync: never throw past a committed status transition.
            _logger.LogError(ex,
                "BudgetMailNotifier: unexpected error in bulk notify {BulkCode} ({Count} ids)",
                bulkCode, requestIds.Count);
        }
    }

    /// <summary>
    /// Recipient resolution shared by NotifyAsync (live send) and PreviewRecipientsAsync
    /// (Settings/Mail admin viewer), so the two can never drift. Computes dynamic TO
    /// (reviewers-else-FallbackTo), MAIL_RECIPIENT TO/CC/BCC rows, auto dept-CC from ROLEDEPT,
    /// and cross-list dedupe.
    /// </summary>
    private async Task<MailRecipientPreviewVm> ResolveRecipientsAsync(
        MailEvent evt, long mapId, string? createdBy, CancellationToken ct)
    {
        var eventCode = evt.ToEventCode();

        IReadOnlyList<string> dynamicTo = evt switch
        {
            MailEvent.Submit or MailEvent.ReqRevise or MailEvent.SubmitRevised
                => await _users.GetReviewerEmailsAsync(ct),
            MailEvent.SendToUpdate
                => await ResolveDrafterEmailAsync(createdBy ?? "", ct),
            _ => Array.Empty<string>(),
        };

        var tableRows = await _recipients.GetAsync(mapId, eventCode, ct);
        var tableTo   = tableRows.Where(r => string.Equals(r.RecipientType, "TO",  StringComparison.OrdinalIgnoreCase)).Select(r => r.Email);
        var tableCc   = tableRows.Where(r => string.Equals(r.RecipientType, "CC",  StringComparison.OrdinalIgnoreCase)).Select(r => r.Email);
        var tableBcc  = tableRows.Where(r => string.Equals(r.RecipientType, "BCC", StringComparison.OrdinalIgnoreCase)).Select(r => r.Email);

        var to = Dedupe(dynamicTo.Concat(tableTo));

        // Auto-CC the submitting department's users (BUDGET_SMARTREP_ROLEDEPT membership —
        // today effectively the drafter map) on department-initiated events only. Best-effort:
        // GetUserEmailsByMapIdAsync already never throws, but this is wrapped again anyway —
        // a mail-CC lookup must never be the thing that blocks a send (or a preview).
        IReadOnlyList<string> deptCc = Array.Empty<string>();
        var isDeptEvent = evt is MailEvent.Submit or MailEvent.SubmitRevised or MailEvent.ReqRevise;
        if (isDeptEvent && _options.CcDepartmentUsers)
        {
            try
            {
                deptCc = await _users.GetUserEmailsByMapIdAsync(mapId, ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "BudgetMailNotifier: GetUserEmailsByMapIdAsync failed for {EventCode} MAP_ID={MapId} " +
                    "— continuing without department CC.",
                    eventCode, mapId);
            }
        }

        // Auto-CC every active Admin on EVERY event (Mail:CcAdmins, default on).
        // Best-effort like deptCc — an admin lookup failure must never block a send.
        IReadOnlyList<string> adminCc = Array.Empty<string>();
        if (_options.CcAdmins)
        {
            try
            {
                adminCc = await _users.GetAdminEmailsAsync(ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "BudgetMailNotifier: GetAdminEmailsAsync failed for {EventCode} " +
                    "— continuing without admin CC.", eventCode);
            }
        }

        var toSet = new HashSet<string>(to, StringComparer.OrdinalIgnoreCase);
        var cc    = Dedupe(tableCc.Concat(deptCc).Concat(adminCc)).Where(a => !toSet.Contains(a)).ToList();
        var bcc   = Dedupe(tableBcc);

        // Local-test redirect (Mail:AdminsOnly): the mail goes ONLY to active Admins —
        // the real recipients above are logged for inspection but never contacted.
        if (_options.AdminsOnly)
        {
            var admins = adminCc;
            if (admins.Count == 0)
            {
                try { admins = await _users.GetAdminEmailsAsync(ct); }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex,
                        "BudgetMailNotifier: AdminsOnly redirect — GetAdminEmailsAsync failed; mail will be skipped.");
                    admins = Array.Empty<string>();
                }
            }
            _logger.LogWarning(
                "BudgetMailNotifier: Mail:AdminsOnly ACTIVE — {EventCode} redirected to {AdminCount} admin(s); " +
                "suppressed real recipients to=[{To}] cc=[{Cc}] bcc=[{Bcc}]",
                eventCode, admins.Count, string.Join(",", to), string.Join(",", cc), string.Join(",", bcc));
            return new MailRecipientPreviewVm(Dedupe(admins), Array.Empty<string>(), Array.Empty<string>(), UsedFallback: false);
        }

        // FallbackTo is an interim safety net for TO specifically (an email with no primary
        // recipient isn't a meaningful notification even if some CC/BCC rows exist).
        var usedFallback = false;
        if (to.Count == 0)
        {
            var fallback = Dedupe(
                (_options.FallbackTo ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            if (fallback.Count > 0)
            {
                to = fallback;
                usedFallback = true;
            }
        }

        return new MailRecipientPreviewVm(to, cc, bcc, usedFallback);
    }

    /// <inheritdoc/>
    public Task<MailRecipientPreviewVm> PreviewRecipientsAsync(long mapId, CancellationToken ct = default)
        => ResolveRecipientsAsync(MailEvent.Submit, mapId, createdBy: null, ct);

    private async Task<IReadOnlyList<string>> ResolveDrafterEmailAsync(string createdBy, CancellationToken ct)
    {
        var email = await _users.GetEmailByUserIdAsync(createdBy, ct);
        return string.IsNullOrWhiteSpace(email) ? Array.Empty<string>() : new[] { email };
    }

    private static List<string> Dedupe(IEnumerable<string> addresses) =>
        addresses
            .Select(a => (a ?? "").Trim())
            .Where(a => a.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private string BuildDetailUrl(MailRequestContext ctx) =>
        string.IsNullOrWhiteSpace(_options.AppBaseUrl)
            ? $"/Budget/Detail/{ctx.DetailKey}"
            : _options.AppBaseUrl.TrimEnd('/') + "/Budget/Detail/" + ctx.DetailKey;

    /// <summary>
    /// {BudgetTitle}: composed server-side so BAU mails never render an empty
    /// ProjectCode/ProjectName pair (BAU requests have no project row).
    /// </summary>
    private static string BuildBudgetTitle(MailRequestContext ctx) =>
        string.Equals(ctx.BudgetType, "BAU", StringComparison.Ordinal)
            ? $"BAU — {ctx.DepartmentName}"
            : $"โครงการ {ctx.ProjectCode} {ctx.ProjectName}";

    private string Render(string template, MailEvent evt, MailRequestContext ctx, string actionBy, string? remark)
    {
        if (string.IsNullOrEmpty(template)) return template;

        var detailUrl = BuildDetailUrl(ctx);

        // {Status} isn't carried by MailRequestContext/NotifyAsync directly — derive it from
        // the event itself, since each event maps 1:1 to the Oracle status the transition just
        // wrote (mirrors BudgetReviewActionHandler._transitions' .To status per action).
        var status = evt switch
        {
            MailEvent.Submit        => "Pending",
            MailEvent.SendToUpdate  => "Editing",
            MailEvent.ReqRevise     => "Revise",
            MailEvent.SubmitRevised => "Pending",
            _                       => "",
        };

        var fiscalYearTh = ctx.FiscalYear + 543;
        var budgetTitle  = BuildBudgetTitle(ctx);

        var map = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["{RequestCode}"]        = ctx.RequestCode ?? "",
            ["{DepartmentName}"]     = ctx.DepartmentName ?? "",
            ["{BudgetType}"]         = ctx.BudgetType ?? "",
            ["{ProjectCode}"]        = ctx.ProjectCode ?? "",
            ["{ProjectName}"]        = ctx.ProjectName ?? "",
            ["{FiscalYearCE}"]       = ctx.FiscalYear.ToString(),
            ["{FiscalYearTH}"]       = fiscalYearTh.ToString(),
            ["{FiscalYearThRange}"]  = $"{fiscalYearTh}-{fiscalYearTh + 2}",
            ["{BudgetTitle}"]        = budgetTitle,
            ["{TotalAmount}"]        = ctx.TotalAmount.ToString("N2"),
            ["{ActionBy}"]           = actionBy ?? "",
            ["{Remark}"]             = remark ?? "",
            ["{Status}"]             = status,
            ["{DetailUrl}"]          = detailUrl,
        };

        // Unknown {placeholders} are simply never matched here, so they pass through untouched.
        var sb = new StringBuilder(template);
        foreach (var (key, value) in map)
            sb.Replace(key, value);
        return sb.ToString();
    }
}
