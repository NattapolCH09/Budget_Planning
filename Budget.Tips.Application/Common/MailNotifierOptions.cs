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

    /// <summary>
    /// Auto-CC every active Admin (USER.ROLE = 'Admin') on EVERY workflow mail event.
    /// Default OFF (user decision 2026-07-22: admins receive mail only in local testing,
    /// via Mail:AdminsOnly in appsettings.Development.json — never on UAT/prod).
    /// </summary>
    public bool CcAdmins { get; set; } = false;

    /// <summary>
    /// Local-test redirect: when true, EVERY workflow mail is sent ONLY to active Admins —
    /// resolved reviewers/drafters/dept users/MAIL_RECIPIENT rows are logged but never
    /// contacted. Intended for appsettings.Development.json on dev machines; must stay
    /// false (default) on UAT/production.
    /// </summary>
    public bool AdminsOnly { get; set; } = false;
}
