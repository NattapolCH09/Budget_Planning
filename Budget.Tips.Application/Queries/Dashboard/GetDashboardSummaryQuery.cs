using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Common;
using MediatR;
using Microsoft.Extensions.Options;

namespace Budget.Tips.Application.Queries.Dashboard;

public sealed record GetDashboardSummaryQuery(
    int                  FiscalYear,
    IReadOnlyList<long>? ScopeMapIds,      // null = all (Reviewer/Admin); list = only those depts (Drafter)
    string?              BudgetTypeFilter,  // "BAU" | "PROJECT" | null = all
    string?              ProjectCode,
    string?              StatusFilter)      // BudgetStatusGroup key; null/"ALL"/unknown = every status
    : IRequest<DashboardSummaryVm>;

public sealed class GetDashboardSummaryQueryHandler
    : IRequestHandler<GetDashboardSummaryQuery, DashboardSummaryVm>
{
    private readonly IDashboardRepository     _repo;
    private readonly FiscalCalendarOptions    _fyOpts;
    private readonly IBudgetProjectRepository _projects;

    public GetDashboardSummaryQueryHandler(
        IDashboardRepository             repo,
        IOptions<FiscalCalendarOptions>  fyOpts,
        IBudgetProjectRepository         projects)
    {
        _repo     = repo;
        _fyOpts   = fyOpts.Value;
        _projects = projects;
    }

    public async Task<DashboardSummaryVm> Handle(
        GetDashboardSummaryQuery q, CancellationToken ct)
    {
        // Drafter with no assigned departments → empty dashboard (mirrors GetBudgetOverviewHandler).
        if (q.ScopeMapIds is { Count: 0 })
            return new DashboardSummaryVm
            {
                FiscalYears = _fyOpts.ResolveAvailableYears(),
                CurrentYear = _fyOpts.DefaultFiscalYear,
            };

        var raw = await _repo.GetSummaryAsync(
            q.FiscalYear, q.ScopeMapIds, q.BudgetTypeFilter, q.ProjectCode, q.StatusFilter, ct);

        var requests  = raw.Requests;
        var actualMon = raw.ActualByMonth;
        var foreYear  = raw.ForecastYear;

        // ── Y1/Y2/Y3 per-request lookup ─────────────────────────────────────
        var y1Map = foreYear
            .Where(r => r.ForecastType == 1)
            .ToDictionary(r => r.RequestId, r => r.Amount);
        var y2Map = foreYear
            .Where(r => r.ForecastType == 2)
            .ToDictionary(r => r.RequestId, r => r.Amount);
        var y3Map = foreYear
            .Where(r => r.ForecastType == 3)
            .ToDictionary(r => r.RequestId, r => r.Amount);

        // ── KPIs ─────────────────────────────────────────────────────────────
        // All four cards represent the CURRENT year = q.FiscalYear − 1 (P2 encoding: a
        // request filed under FISCAL_YEAR=fy books its current-year line at
        // FORECAST_TYPE=0 / PERIOD_YEAR=fy−1 — see CLAUDE.md §7.1 L6 and
        // OracleDashboardRepository.LoadCurrentYearApprovedBudgetAsync).
        // Total Budget (raw.TotalBudgetAllStatuses) is the legacy APPROVED budget from
        // BUDGET_SMARTREP_BUDGETDETAIL (PERIOD_YEAR=fy−1, baseline FILE_ID-scoped) — despite
        // the property name, it is NOT a BUDGET_REQUEST sum anymore, so it does not honor
        // the status/budgetType/project filters (BUDGETDETAIL has no such columns).
        // Forecast (YTD) sums BUDGET_REQUEST.TOTAL_FORECAST (REQUEST_DETAIL FORECAST_TYPE=0,
        // already fy−1) via `requests`, so it DOES honor those filters.
        // Actual (YTD) has no status concept — it's the fy−1 GL actuals view sum.
        var totalBudget   = raw.TotalBudgetAllStatuses;
        var totalForecast = requests.Sum(r => r.TotalForecast);
        var totalActual   = actualMon.Sum(r => r.ActualAmount);
        var remaining     = totalBudget - totalActual - totalForecast;

        var projCount = requests.Count(r =>
            !string.Equals(r.BudgetType, "BAU", StringComparison.OrdinalIgnoreCase));

        // ── Multi-year cards ─────────────────────────────────────────────────
        // Shows Y1-Y3 only (fy, fy+1, fy+2) — Y0 (fy-1) is intentionally omitted here.
        // Same P2 encoding as REQUEST_DETAIL.FORECAST_TYPE (see LoadForecastYearsAsync):
        // FT=1 → fy (the year actually being requested), FT=2 → fy+1, FT=3 → fy+2.
        // Label is the bare year (no "Y1"/"Y2"/"Y3" prefix) per UI request.
        var fy = q.FiscalYear;
        var y1 = foreYear.Where(r => r.ForecastType == 1).Sum(r => r.Amount);
        var y2 = foreYear.Where(r => r.ForecastType == 2).Sum(r => r.Amount);
        var y3 = foreYear.Where(r => r.ForecastType == 3).Sum(r => r.Amount);

        var multiYear = new[]
        {
            new DashMultiYearItemVm($"{fy}",     fy,     y1, "Budget"),
            new DashMultiYearItemVm($"{fy + 1}", fy + 1, y2, "Planned"),
            new DashMultiYearItemVm($"{fy + 2}", fy + 2, y3, "Planned"),
        };

        // ── DeptStack (BAU vs Project budget per department) ─────────────────
        var deptStack = requests
            .GroupBy(r => (r.MapId, r.DeptName))
            .Select(g => new DashDeptStackVm(
                g.Key.MapId,
                g.Key.DeptName,
                g.Where(r => string.Equals(r.BudgetType, "BAU",
                             StringComparison.OrdinalIgnoreCase)).Sum(r => r.TotalBudget),
                g.Where(r => !string.Equals(r.BudgetType, "BAU",
                             StringComparison.OrdinalIgnoreCase)).Sum(r => r.TotalBudget)))
            .OrderBy(d => d.DeptName)
            .ToList();

        // ── Monthly series ───────────────────────────────────────────────────
        var monthlyActual = new decimal[12];
        foreach (var row in actualMon)
            if (row.PeriodMonth >= 1 && row.PeriodMonth <= 12)
                monthlyActual[row.PeriodMonth - 1] += row.ActualAmount;

        // ── Table rows — merge universe + existing requests ──────────────────────
        // ScopeMapIds is already the right list for GetProjectsUpToYearAsync:
        // null = all depts (Reviewer/Admin), non-null = only the Drafter's depts.
        var projScope = q.ScopeMapIds;

        // Fetch project universe and file-scope keys in parallel.
        var universeTask = _projects.GetProjectsUpToYearAsync(projScope, q.FiscalYear, ct);
        var fileKeysTask = _projects.GetFileScopedProjectKeysAsync(projScope, ct);
        await Task.WhenAll(universeTask, fileKeysTask);
        var universe = universeTask.Result;
        var fileKeys = fileKeysTask.Result;

        // Department name lookup from the already-fetched dept list.
        var deptLookup = raw.Departments.ToDictionary(d => d.MapId, d => d.DeptName);
        string DeptNameOf(long mapId) => deptLookup.TryGetValue(mapId, out var n) ? n : mapId.ToString();

        // Normalise BudgetType (same convention as GetBudgetOverviewHandler).
        static string NormType(string? t) =>
            string.Equals(t, "BAU", StringComparison.OrdinalIgnoreCase) ? "BAU" : "Project";

        // Merge key — BAU rows use an empty project-code segment.
        static string RowKey(long mapId, string type, string? code) =>
            mapId + "|" + type + "|" +
            (string.IsNullOrEmpty(code) ? "" : code.Trim().ToUpperInvariant());

        // Build request lookup by merge key.
        var reqByKey = new Dictionary<string, DashRequestRow>();
        foreach (var r in requests)
        {
            var rType = NormType(r.BudgetType);
            reqByKey[RowKey(r.MapId, rType, rType == "BAU" ? null : r.ProjectCode)] = r;
        }

        // ── 2026 (fy−1) Budget/Actual lookups for the table's "2026 (CURRENT)" column
        // group — keyed by MapId + normalized ProjectCode (BAU rows key on "BAU"). The
        // repo query already GROUP BYs MapId + ProjectCode, so ToDictionary is safe.
        var budget26 = raw.CurrentYearBudgetRows
            .ToDictionary(r => r.MapId + "|" + (r.ProjectCode ?? ""), r => r.Amount);
        var actual26 = raw.CurrentYearActualRows
            .ToDictionary(r => r.MapId + "|" + (r.ProjectCode ?? ""), r => r.Amount);

        static string Key26(long mapId, string type, string? code) =>
            mapId + "|" + (type == "BAU" ? "BAU" : (code ?? "").Trim().ToUpperInvariant());

        // Local builder — returns a Waiting (bare) row or a live request row. Budget/Actual/
        // Forecast/Remaining (positions 6-9) are always the 2026 (fy−1) reference values —
        // matching the KPI strip — regardless of whether a request exists for this row.
        DashTableRowVm MakeDashRow(long mapId, string deptName, string type,
            string? projCode, string? projName, DashRequestRow? req)
        {
            var rowName = type == "BAU"
                ? $"BAU — {deptName}"
                : projName ?? projCode ?? type;

            var y1b = req is null ? 0m : y1Map.GetValueOrDefault(req.RequestId);
            var y2b = req is null ? 0m : y2Map.GetValueOrDefault(req.RequestId);
            var y3b = req is null ? 0m : y3Map.GetValueOrDefault(req.RequestId);

            var k   = Key26(mapId, type, projCode);
            var b26 = budget26.GetValueOrDefault(k);
            var a26 = actual26.GetValueOrDefault(k);
            var f26 = req?.TotalForecast ?? 0m;   // FORECAST_TYPE=0 = fy−1, already correct
            var r26 = b26 - a26 - f26;

            return new DashTableRowVm(req?.RequestId ?? 0L, rowName, deptName, type,
                req?.Status ?? "Waiting", b26, a26, f26, r26, y1b, y2b, y3b);
        }

        var metaRows = new List<(long MapId, string? ProjectCode, DashTableRowVm Row)>();
        var consumed  = new HashSet<string>();

        // 3a. Project rows from the universe.
        foreach (var p in universe.Where(p => NormType(p.BudgetType) == "Project"))
        {
            var key = RowKey(p.MapId, "Project", p.ProjectCode);
            if (!consumed.Add(key)) continue;
            reqByKey.TryGetValue(key, out var req);
            metaRows.Add((p.MapId, p.ProjectCode,
                MakeDashRow(p.MapId, DeptNameOf(p.MapId), "Project", p.ProjectCode, p.ProjectName, req)));
        }

        // 3b. BAU rows — one per dept with BAU activity ≤ fy.
        foreach (var mapId in universe
                     .Where(p => NormType(p.BudgetType) == "BAU")
                     .Select(p => p.MapId)
                     .Distinct())
        {
            var key = RowKey(mapId, "BAU", null);
            if (!consumed.Add(key)) continue;
            reqByKey.TryGetValue(key, out var req);
            metaRows.Add((mapId, null,
                MakeDashRow(mapId, DeptNameOf(mapId), "BAU", null, null, req)));
        }

        // 3c. Existing requests whose project is absent from the universe — never drop.
        foreach (var (key, r) in reqByKey)
        {
            if (!consumed.Add(key)) continue;
            var rType = NormType(r.BudgetType);
            metaRows.Add((r.MapId, rType == "BAU" ? null : r.ProjectCode,
                MakeDashRow(r.MapId, DeptNameOf(r.MapId), rType,
                    rType == "BAU" ? null : r.ProjectCode,
                    rType == "BAU" ? null : r.ProjectCode, r)));
        }

        // 3d. File-scope filter — only when baseline FILE_IDs are configured (null = no filter).
        IEnumerable<(long MapId, string? ProjectCode, DashTableRowVm Row)> scoped = metaRows;
        if (fileKeys is not null)
        {
            scoped = scoped.Where(t =>
            {
                if (t.Row.Status != "Waiting") return true;   // request-backed row always survives
                var code = (t.Row.BudgetType == "BAU" ? "BAU" : (t.ProjectCode ?? ""))
                    .Trim().ToUpperInvariant();
                return fileKeys.Contains((t.MapId, code));
            });
        }

        // Hide Waiting rows when the user narrows to a specific status group —
        // mirrors GetBudgetOverviewHandler step 5 (Waiting visible only for ALL).
        var showWaiting = string.IsNullOrEmpty(q.StatusFilter) ||
                          string.Equals(q.StatusFilter, "ALL", StringComparison.OrdinalIgnoreCase);
        if (!showWaiting)
            scoped = scoped.Where(t => t.Row.Status != "Waiting");

        // Sort: Waiting first → BAU before Project → trailing digits of ProjectCode → dept name.
        var tableRows = scoped
            .OrderBy(t => t.Row.Status == "Waiting" ? 0 : 1)
            .ThenBy(t => t.Row.BudgetType == "BAU" ? 0 : 1)
            .ThenBy(t => ProjectCodeNumber(t.ProjectCode))
            .ThenBy(t => t.Row.DeptName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(t => t.ProjectCode ?? "", StringComparer.OrdinalIgnoreCase)
            .Select(t => t.Row)
            .ToList();

        // ── Project dropdown options (from VW_BUDGET_SR_PROJECT_BY_YEAR, not requests) ──
        var projects = raw.Projects
            .Select(p => new DashProjOptionVm(p.Code, p.Name ?? p.Code))
            .ToList();

        // ── Fiscal years come from FiscalCalendarOptions — same source as
        //    BudgetController.GetMetadataAsync so the dropdowns stay in sync.
        //    ResolveAvailableYears() guards against the ConfigurationBinder
        //    append bug (see FiscalCalendarOptions class-level note).
        var fiscalYears = _fyOpts.ResolveAvailableYears();
        var currentYear = _fyOpts.DefaultFiscalYear;

        // ── Department dropdown ──────────────────────────────────────────────
        // Drafter: narrow to their own department(s) only (supports multi-dept Drafters).
        // Reviewer/Admin: ScopeMapIds is null → show all departments.
        var deptSource = q.ScopeMapIds is not null
            ? raw.Departments.Where(d => q.ScopeMapIds.Contains(d.MapId))
            : raw.Departments;
        var deptOptions = deptSource
            .Select(d => new DashDeptOptionVm(d.MapId, d.DeptName))
            .OrderBy(d => d.Name)
            .ToList();

        return new DashboardSummaryVm
        {
            FiscalYears = fiscalYears,
            CurrentYear = currentYear,
            Departments = deptOptions,
            Projects    = projects,
            Kpi = new DashKpiVm
            {
                TotalBudget   = totalBudget,
                TotalActual   = totalActual,
                TotalForecast = totalForecast,
                Remaining     = remaining,
                ProjectCount  = projCount,
            },
            MultiYear = multiYear,
            DeptStack = deptStack,
            Monthly   = new DashMonthlyVm
            {
                Actual   = monthlyActual,
                Forecast = raw.MonthlyForecast,
            },
            TableRows = tableRows,
        };
    }

    /// <summary>
    /// Extract the trailing decimal digits of a project code as an int for numeric sort — same
    /// convention as GetBudgetOverviewHandler.ProjectCodeNumber. "CEO27001" → 27001,
    /// "NA21001" → 21001, "BAU" / null / non-numeric → int.MaxValue (sorts last within its tier;
    /// BAU is already pushed to the top by the type tier above, so its position among other BAU
    /// rows is governed by the dept-name tiebreaker rather than this number).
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
