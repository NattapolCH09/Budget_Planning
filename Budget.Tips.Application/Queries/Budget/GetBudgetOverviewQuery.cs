using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Helpers;
using Budget.Tips.Application.ViewModels.Budget;
using Budget.Tips.Domain.ValueObjects.Budget;
using MediatR;

namespace Budget.Tips.Application.Queries.Budget;

/// <summary>
/// Project-centric Budget Overview. Lists every project (and per-department BAU marker) that
/// has FORECAST/BUDGET activity in any year ≤ <see cref="FiscalYear"/>, merged with whether a
/// budget request exists for the SELECTED <see cref="FiscalYear"/>. Projects/depts with no
/// request for that year become a synthetic "Waiting" row.
///
/// <see cref="ScopeMapIds"/>: <c>null</c> = all departments (Reviewer/Admin);
/// a non-empty list = only those departments (Drafter → own dept);
/// an empty list = no departments (Drafter without a department) → returns nothing.
/// </summary>
public sealed record GetBudgetOverviewQuery(
    int                  FiscalYear,
    IReadOnlyList<long>? ScopeMapIds,
    string?              Type,
    string?              StatusGroup,
    string?              Keyword,
    int                  Page,
    int                  PageSize) : IRequest<BudgetOverviewResultVm>;

public sealed class GetBudgetOverviewHandler
    : IRequestHandler<GetBudgetOverviewQuery, BudgetOverviewResultVm>
{
    public const  string WaitingStatus = "Waiting";
    private const string WaitingGroup  = "WAITING";

    private readonly IBudgetProjectRepository    _projects;
    private readonly IBudgetRequestRepository    _requests;
    private readonly IBudgetDepartmentRepository _departments;

    public GetBudgetOverviewHandler(
        IBudgetProjectRepository    projects,
        IBudgetRequestRepository    requests,
        IBudgetDepartmentRepository departments)
    {
        _projects    = projects;
        _requests    = requests;
        _departments = departments;
    }

    public async Task<BudgetOverviewResultVm> Handle(GetBudgetOverviewQuery q, CancellationToken ct)
    {
        // Drafter with no department → sees nothing.
        if (q.ScopeMapIds is { Count: 0 })
            return new BudgetOverviewResultVm { Page = q.Page, PageSize = q.PageSize };

        var fy    = q.FiscalYear;
        var scope = q.ScopeMapIds;   // null = all departments

        // Department-name lookup (fallback to MapId text on miss).
        var depts    = await _departments.GetAllActiveAsync(ct);
        var deptName = depts.ToDictionary(d => d.MapId, d => d.DepartmentName);
        string NameOf(long mapId) => deptName.TryGetValue(mapId, out var n) ? n : mapId.ToString();

        // 1. Project universe (projects + BAU markers) for all years ≤ fy.
        var universe = await _projects.GetProjectsUpToYearAsync(scope, fy, ct);

        // 2. Existing (non-Cancelled) requests for the selected fy.
        var requests = await _requests.GetForOverviewAsync(scope, fy, ct);

        // Merge key. A BAU header has a null ProjectCode in Oracle, so BAU keys ignore the code.
        static string Key(long mapId, string type, string? code) =>
            mapId + "|" + type + "|" +
            (string.IsNullOrEmpty(code) ? "" : code.Trim().ToUpperInvariant());

        var reqByKey = new Dictionary<string, BudgetRequestOverviewRow>();
        foreach (var r in requests)
        {
            var type = NormalizeType(r.BudgetType);
            reqByKey[Key(r.MapId, type, type == "BAU" ? null : r.ProjectCode)] = r;
        }

        var consumed = new HashSet<string>();
        var rows     = new List<BudgetOverviewRowVm>();

        // 3a. Project rows from the universe.
        foreach (var p in universe.Where(p => NormalizeType(p.BudgetType) == "Project"))
        {
            var key = Key(p.MapId, "Project", p.ProjectCode);
            if (!consumed.Add(key)) continue;   // dedup the universe itself
            reqByKey.TryGetValue(key, out var req);
            rows.Add(BuildRow(p.MapId, NameOf(p.MapId), fy, "Project", p.ProjectCode, p.ProjectName, req));
        }

        // 3b. BAU rows — one per department that has BAU activity ≤ fy.
        foreach (var mapId in universe
                     .Where(p => NormalizeType(p.BudgetType) == "BAU")
                     .Select(p => p.MapId)
                     .Distinct())
        {
            var key = Key(mapId, "BAU", null);
            if (!consumed.Add(key)) continue;
            reqByKey.TryGetValue(key, out var req);
            rows.Add(BuildRow(mapId, NameOf(mapId), fy, "BAU", null, null, req));
        }

        // 3c. Requests with no matching universe entry (project absent from the view, or a BAU
        //     dept with no activity row) — never drop an existing request.
        foreach (var (key, r) in reqByKey)
        {
            if (!consumed.Add(key)) continue;
            var type = NormalizeType(r.BudgetType);
            rows.Add(BuildRow(
                r.MapId, NameOf(r.MapId), fy, type,
                type == "BAU" ? null : r.ProjectCode,
                type == "BAU" ? null : r.ProjectCode,   // name unknown here → show the code
                r));
        }

        // 3d. Scope to the configured baseline FILE_IDs (BudgetBaseline:FileIds), if any — only
        //     BAU + projects that actually have BUDGETDETAIL rows for those files survive. A
        //     null result means the config is empty, i.e. no scoping (pre-baseline behavior).
        var fileKeys = await _projects.GetFileScopedProjectKeysAsync(scope, ct);
        if (fileKeys is not null)
        {
            rows = rows.Where(r =>
            {
                if (!r.IsWaiting) return true;   // a real request always shows, regardless of baseline fact data
                var code = (r.Type == "BAU" ? "BAU" : (r.ProjectCode ?? "")).Trim().ToUpperInvariant();
                return fileKeys.Contains((r.DepartmentMapId, code));
            }).ToList();
        }

        // 4. Type + keyword filters — also the basis for the KPI cards (counted BEFORE the
        //    status filter so the cards stay populated and remain clickable).
        IEnumerable<BudgetOverviewRowVm> baseSet = rows;

        if (!string.IsNullOrWhiteSpace(q.Type))
            baseSet = baseSet.Where(x => string.Equals(x.Type, q.Type, StringComparison.OrdinalIgnoreCase));

        if (!string.IsNullOrWhiteSpace(q.Keyword))
        {
            var kw = q.Keyword.Trim();
            baseSet = baseSet.Where(x =>
                (x.DepartmentName?.Contains(kw, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (x.ProjectCode?.Contains(kw, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (x.ProjectName?.Contains(kw, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        var baseList = baseSet.ToList();
        var summary  = BuildSummary(baseList);

        // 5. Status filter for the table rows.
        IEnumerable<BudgetOverviewRowVm> filtered = baseList;
        if (!string.IsNullOrWhiteSpace(q.StatusGroup))
        {
            if (string.Equals(q.StatusGroup, WaitingGroup, StringComparison.OrdinalIgnoreCase))
                filtered = filtered.Where(x => x.IsWaiting);
            else if (string.Equals(q.StatusGroup, BudgetStatusGroup.InReview, StringComparison.OrdinalIgnoreCase))
                // To Account is cumulative — an Editing row is still "sent to account", so the
                // filtered list matches the KPI card count (PendingCount + EditingCount).
                filtered = filtered.Where(x => !x.IsWaiting &&
                    (string.Equals(GroupOf(x.Status), BudgetStatusGroup.InReview, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(GroupOf(x.Status), BudgetStatusGroup.Editing,  StringComparison.OrdinalIgnoreCase)));
            else
                filtered = filtered.Where(x => !x.IsWaiting &&
                    string.Equals(GroupOf(x.Status), q.StatusGroup, StringComparison.OrdinalIgnoreCase));
        }

        // 6. Sort: Status group → BAU first → trailing-digits of ProjectCode → dept tiebreaker.
        //    Status order (per spec): Waiting → Editing → Draft → To Account → Approved → Rejected.
        //    ProjectCode "CEO27001" / "NA21001" sort by the trailing number (21001 < 27001),
        //    not by lex (CEO < NA would put CEO first). Codes without trailing digits and BAU
        //    rows (ProjectCode = null) fall to the end of their tier and tiebreak on dept name.
        var ordered = filtered
            .OrderBy(x => StatusRank(x))
            .ThenBy(x => x.Type == "BAU" ? 0 : 1)
            .ThenBy(x => ProjectCodeNumber(x.ProjectCode))
            .ThenBy(x => x.DepartmentName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.ProjectCode ?? "", StringComparer.OrdinalIgnoreCase)
            .ToList();

        // 7. Page (in-memory — the merged set is bounded by the dept scope).
        var total    = ordered.Count;
        var page     = q.Page     < 1 ? 1  : q.Page;
        var pageSize = q.PageSize < 1 ? 20 : q.PageSize;
        var items    = ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList();

        return new BudgetOverviewResultVm
        {
            Total    = total,
            Page     = page,
            PageSize = pageSize,
            Items    = items,
            Summary  = summary,
        };
    }

    private static BudgetOverviewSummary BuildSummary(IReadOnlyList<BudgetOverviewRowVm> rows)
    {
        int draft = 0, inReview = 0, editing = 0, revise = 0, approved = 0, rejected = 0, waiting = 0;
        foreach (var r in rows)
        {
            if (r.IsWaiting) { waiting++; continue; }
            switch (GroupOf(r.Status))
            {
                case BudgetStatusGroup.Draft:    draft++;    break;
                case BudgetStatusGroup.InReview: inReview++; break;
                case BudgetStatusGroup.Editing:  editing++;  break;
                case BudgetStatusGroup.Revise:   revise++;   break;
                case BudgetStatusGroup.Approved: approved++; break;
                case BudgetStatusGroup.Rejected: rejected++; break;
            }
        }
        return new BudgetOverviewSummary(rows.Count, draft, inReview, editing, revise, approved, rejected, waiting);
    }

    private static string NormalizeType(string? budgetType) =>
        string.Equals(budgetType, "BAU", StringComparison.OrdinalIgnoreCase) ? "BAU" : "Project";

    private static BudgetOverviewRowVm BuildRow(
        long mapId, string deptName, int fy, string type,
        string? projectCode, string? projectName, BudgetRequestOverviewRow? req)
    {
        if (req is null)
            return new BudgetOverviewRowVm
            {
                DepartmentMapId = mapId,
                DepartmentName  = deptName,
                FiscalYear      = fy,
                Type            = type,
                ProjectCode     = projectCode,
                ProjectName     = projectName,
                Total           = null,
                Status          = WaitingStatus,
                BudgetRef       = null,
                DetailKey       = null,
                IsWaiting       = true,
            };

        var budgetRef = !string.IsNullOrEmpty(req.RequestCode)
            ? req.RequestCode
            : $"{type}-{fy}-{req.Id.ToString("N")[..8].ToUpperInvariant()}";
        var detailKey = !string.IsNullOrEmpty(req.RequestCode) ? req.RequestCode : req.Id.ToString();

        return new BudgetOverviewRowVm
        {
            DepartmentMapId = mapId,
            DepartmentName  = deptName,
            FiscalYear      = fy,
            Type            = type,
            ProjectCode     = projectCode,
            ProjectName     = projectName,
            Total           = req.TotalBudget,
            Status          = req.Status,
            BudgetRef       = budgetRef,
            DetailKey       = detailKey,
            IsWaiting       = false,
        };
    }

    /// <summary>Map a raw Oracle status string to its overview group key (DRAFT / IN_REVIEW / …).</summary>
    private static string? GroupOf(string rawStatus) =>
        BudgetStatusGroup.GroupFor(BudgetRequestStatusOracle.FromDbString(rawStatus));

    /// <summary>
    /// Sort rank for the table's primary order: Waiting (0) → Editing (1) → Revise (2) →
    /// Draft (3) → To Account / In Review (4) → Approved (5) → Rejected (6) → anything else (99).
    /// Waiting is a synthetic row (no DB record), all others come from the request's
    /// raw Oracle status mapped through <see cref="BudgetStatusGroup"/>. Revise sits right next
    /// to Editing since both are "actionable by someone right now" states.
    /// </summary>
    private static int StatusRank(BudgetOverviewRowVm row)
    {
        if (row.IsWaiting) return 0;
        return GroupOf(row.Status) switch
        {
            BudgetStatusGroup.Editing  => 1,
            BudgetStatusGroup.Revise   => 2,
            BudgetStatusGroup.Draft    => 3,
            BudgetStatusGroup.InReview => 4,
            BudgetStatusGroup.Approved => 5,
            BudgetStatusGroup.Rejected => 6,
            _                          => 99,
        };
    }

    /// <summary>
    /// Extract the trailing decimal digits of a project code as an int for numeric sort.
    /// "CEO27001" → 27001, "NA21001" → 21001, "BAU" / null / "ABC" → int.MaxValue
    /// (so non-numeric and BAU rows fall to the end of their tier; BAU is already
    /// pushed to the top by the Type tier above, so its position is governed by
    /// the dept-name tiebreaker rather than this number).
    /// </summary>
    private static int ProjectCodeNumber(string? projectCode)
    {
        if (string.IsNullOrEmpty(projectCode)) return int.MaxValue;
        int i = projectCode.Length - 1;
        while (i >= 0 && char.IsDigit(projectCode[i])) i--;
        var digits = projectCode[(i + 1)..];
        return int.TryParse(digits, out var n) ? n : int.MaxValue;
    }
}
