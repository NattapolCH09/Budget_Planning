namespace Budget.Tips.Application.Common;

/// <summary>
/// The subset of "Mail" config that BudgetMailNotifier (Application layer) needs directly.
/// Kept separate from Infrastructure's MailOptions (SMTP host/port/credentials) so the notifier
/// can stay in Application without referencing Infrastructure — mirrors FiscalCalendarOptions'
/// own Application-owned Options-pattern precedent. Both classes are populated from the same
/// "Mail" config section; see ServiceCollectionExtensions.AddMailServices.
/// </summary>
public sealed class MailNotifierOptions
{
    /// <summary>Base URL for {DetailUrl} (e.g. the UAT PathBase host + "/accCP2"). Empty → relative link.</summary>
    public string AppBaseUrl { get; set; } = "";

    /// <summary>Comma-separated interim TO recipients used until USER.ROLE-based reviewer routing is live.</summary>
    public string FallbackTo { get; set; } = "";

    /// <summary>
    /// Auto-CC the submitting department's users (BUDGET_SMARTREP_ROLEDEPT membership — today
    /// effectively the drafter map) on SUBMIT/SUBMIT_REVISED/REQ_REVISE. Default on.
    /// </summary>
    public bool CcDepartmentUsers { get; set; } = true;
}
