using Budget.Tips.Application.BudgetRequests.Queries;
using Budget.Tips.Application.Common;
using Budget.Tips.Application.Exceptions;
using Budget.Tips.Application.Commands.Budget;
using Budget.Tips.Application.Queries.Budget;
using Budget.Tips.Application.ViewModels.Budget;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Domain.Helpers;
using Budget.Tips.Domain.ValueObjects.Budget;
using Budget.Tips.Presentation.Models.Api.Budget;
using Ganss.Xss;
using MediatR;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Budget.Tips.Presentation.Controllers;

public sealed class BudgetController : Controller
{
    private readonly ISender                  _sender;
    private readonly IWebHostEnvironment      _env;
    private readonly ILogger<BudgetController> _logger;
    private readonly FiscalCalendarOptions    _fyOpts;
    private readonly ITestModeService         _testMode;
    private readonly IEditLockService         _editLock;

    public BudgetController(
        ISender                          sender,
        IWebHostEnvironment              env,
        ILogger<BudgetController>        logger,
        IOptions<FiscalCalendarOptions>  fyOpts,
        ITestModeService                 testMode,
        IEditLockService                 editLock)
    {
        _sender   = sender;
        _env      = env;
        _logger   = logger;
        _fyOpts   = fyOpts.Value;
        _testMode = testMode;
        _editLock = editLock;
    }

    #region Helpers

    /// <summary>
    /// Same identity source (User.Identity.Name) is used for acquire, heartbeat, and
    /// release — they must match exactly or a heartbeat/release would target the wrong
    /// lock entry. No ICurrentUserService here: that would mean an async AD round-trip
    /// on every 20s heartbeat, and LockHeartbeat/LockRelease are intentionally synchronous.
    /// </summary>
    private string CurrentUserId => User.Identity?.Name ?? "unknown";

    private static string LockKey(long mapId, int fy, string budgetType, string? projectCode)
        => $"{mapId}:{fy}:{budgetType}:{(projectCode ?? "").Trim()}";

    /// <summary>
    /// A Drafter may only view/edit/comment/save requests for their own ROLEDEPT-assigned
    /// department(s). Reviewer/Admin review across departments by design — unrestricted.
    /// The Create-flow dropdown was already restricted; this closes the direct-GUID hole
    /// on Detail/Edit/Save/Comment.
    /// </summary>
    private bool CanAccessDept(long mapId)
    {
        var tm = _testMode.Current;
        if (tm.Role != TestRole.Drafter) return true;
        return tm.DepartmentMapIds?.Contains(mapId) ?? false;
    }

    /// <summary>
    /// Shared metadata for the Budget pages — fiscal years come from
    /// <c>FiscalCalendarOptions</c>. <c>FiscalYears</c> uses ResolveAvailableYears(), which
    /// de-duplicates and sorts (safe against the ConfigurationBinder int[] append behaviour).
    /// </summary>
    /// <param name="restrictToDeptMapIds">
    /// When set (Drafter), the Department list/filter is narrowed to exactly those MAP_IDs
    /// (their ROLEDEPT-assigned departments — see IUserPermissionService). Null = all
    /// departments (Reviewer/Admin). <c>DepartmentLocked</c> disables the picker only when
    /// there is at most one selectable department — a Drafter with several departments still
    /// gets a free choice among just their own.
    /// </param>
    private async Task<BudgetMetadataVm> GetMetadataAsync(
        CancellationToken ct, IReadOnlyList<long>? restrictToDeptMapIds = null)
    {
        var departments = await _sender.Send(new GetBudgetDepartmentsQuery(), ct);
        if (restrictToDeptMapIds is not null)
        {
            var allowed = restrictToDeptMapIds.ToHashSet();
            departments = departments.Where(d => allowed.Contains(d.MapId)).ToList();
        }
        return new BudgetMetadataVm
        {
            FiscalYears       = _fyOpts.ResolveAvailableYears(),
            CurrentFiscalYear = _fyOpts.DefaultFiscalYear,
            Departments       = departments,
            BudgetTypes       = new[] { "BAU", "Project" },
            DepartmentLocked  = restrictToDeptMapIds is not null && restrictToDeptMapIds.Count <= 1,
        };
    }

    #endregion

    #region Page Actions

    /// <summary>
    /// Budget list page. The KPI block is scoped to the default fiscal year so the first
    /// server-rendered paint matches the default Fiscal Year filter the client applies on
    /// load. The department metadata list is restricted to a Drafter's own ROLEDEPT-assigned
    /// department(s) (Reviewer/Admin see all). <c>WaitingCount</c> is 0 on this first server
    /// paint only — WAITING needs the project universe (uncreated projects), which the
    /// request list here doesn't carry — and overview.js renderSummary overwrites it with the
    /// live count from GET /api/budget/overview on load.
    /// </summary>
    [HttpGet("/Budget")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var requests = await _sender.Send(
            new GetBudgetRequestsQuery(null, _fyOpts.DefaultFiscalYear, null), ct);
        var kpi      = BudgetKpiCalculator.Compute(requests);

        var tm = _testMode.Current;
        IReadOnlyList<long>? restrictDepts = tm.Role == TestRole.Drafter ? tm.DepartmentMapIds : null;

        var vm = new BudgetIndexVm
        {
            Metadata      = await GetMetadataAsync(ct, restrictDepts),
            TotalRequests = kpi.Total,
            DraftCount    = kpi.Draft,
            PendingCount  = kpi.InReview,
            EditingCount  = kpi.Editing,
            ReviseCount   = kpi.Revise,
            ApprovedCount = kpi.Approved,
            WaitingCount  = 0,
        };
        return View(vm);
    }

    /// <summary>
    /// Route value may be a human-readable REQUEST_CODE (e.g. CMOMN001-2027-BAU-0001)
    /// or a legacy GUID — ResolveBudgetRefQuery handles both and yields the canonical GUID.
    /// </summary>
    [HttpGet("/Budget/Detail/{id}")]
    public async Task<IActionResult> Detail(string id, CancellationToken ct)
    {
        var guid = await _sender.Send(new ResolveBudgetRefQuery(id), ct);
        if (guid is null) return NotFound();

        var vm = await _sender.Send(new GetBudgetDetailQuery(guid.Value), ct);
        if (vm is null) return NotFound();

        if (!CanAccessDept(vm.MapId))
        {
            TempData["AccessMsg"] = "คุณไม่มีสิทธิ์เข้าถึงงบประมาณของแผนกนี้";
            return RedirectToAction("Index");
        }

        return View(vm);
    }

    /// <summary>
    /// Create-flow dept restriction: Drafter — own department(s) only (their dropdown is
    /// limited to their ROLEDEPT-assigned MAP_IDs — one or many). Reviewer — own dept only;
    /// Reviewers (mostly บัญชี) can review OTHER departments' submitted budgets, but cannot
    /// CREATE a new request for a department other than their own. Admin — no restriction
    /// (sees every department). Index keeps the original Drafter-only restriction so
    /// Reviewers can still see the full overview list of submissions across departments.
    /// <c>CurrentFiscalYear</c> is Christian Era (ค.ศ.); the view adds 543 for พ.ศ. display.
    /// </summary>
    [HttpGet("/Budget/Create")]
    public async Task<IActionResult> Create(CancellationToken ct)
    {
        var tm = _testMode.Current;
        IReadOnlyList<long>? restrictDepts = (tm.Role == TestRole.Drafter || tm.Role == TestRole.Reviewer)
            ? tm.DepartmentMapIds
            : null;

        var metadata = await GetMetadataAsync(ct, restrictDepts);
        var vm = new CreateBudgetVm
        {
            Metadata          = metadata,
            CurrentFiscalYear = metadata.CurrentFiscalYear,
        };
        return View(vm);
    }

    /// <summary>
    /// Pessimistic edit lock — one user at a time per slot (dept/FY/type/project). The lock
    /// is acquired before the metadata fetch so a blocked user doesn't pay for a DB
    /// round-trip on a page they're about to be bounced away from.
    /// </summary>
    [HttpGet("/Budget/Edit/{id:guid}")]
    public async Task<IActionResult> Edit(Guid id, CancellationToken ct)
    {
        var requestId = BudgetIdEncoder.ToRequestId(id);
        var editVm = await _sender.Send(new GetBudgetRequestForEditQuery(requestId), ct);
        if (editVm is null) return NotFound();

        if (!CanAccessDept(editVm.MapId))
        {
            TempData["AccessMsg"] = "คุณไม่มีสิทธิ์แก้ไขงบประมาณของแผนกนี้";
            return RedirectToAction("Index");
        }

        var lockKey = LockKey(editVm.MapId, editVm.FiscalYear, editVm.BudgetType, editVm.ProjectCode);
        var lockRes = _editLock.TryAcquire(lockKey, CurrentUserId, CurrentUserId);
        if (!lockRes.Acquired)
        {
            TempData["EditLockMsg"] = $"{lockRes.Holder.UserName} กำลังแก้ไขรายการนี้อยู่ กรุณาลองใหม่ภายหลัง";
            return RedirectToAction("Index");
        }

        editVm.Metadata = await GetMetadataAsync(ct);
        return View(editVm);
    }

    #endregion

    #region Wizard & Grid Data APIs

    /// <summary>
    /// Returns the saved detail lines for an existing request (used by Edit wizard JS).
    /// Beyond the core account/period/amount fields, each line also carries: itemName
    /// (required for Edit wizard per-item matching), contractType (brain lines — restores
    /// the CT group on Edit), itemSeq (per-item id — disambiguates same-named items), qty
    /// (sub-row quantity, restored on reload), durationY (asset lifespan years, restored on
    /// reload), and goLiveDate (asset go-live per FT; wizard.js slices the DateTime ISO
    /// string to yyyy-MM-dd).
    /// </summary>
    [HttpGet("/api/budget/request-lines/{id:guid}")]
    public async Task<IActionResult> GetRequestLines(Guid id, CancellationToken ct)
    {
        var requestId = BudgetIdEncoder.ToRequestId(id);
        var editVm = await _sender.Send(new GetBudgetRequestForEditQuery(requestId), ct);
        if (editVm is null) return NotFound();

        var lines = editVm.Lines.Select(l => new
        {
            accountCode    = l.AccountCode,
            periodMonth    = l.PeriodMonth,
            forecastType   = l.ForecastType,
            forecastAmount = l.ForecastAmount,
            itemName       = l.ItemName,
            contractType   = l.ContractType,
            itemSeq        = l.ItemSeq,
            qty            = l.Qty,
            durationY      = l.DurationY,
            goLiveDate     = l.GoLiveDate,
        });
        return Ok(lines);
    }

    [HttpGet("/api/budget/accounts")]
    public async Task<IActionResult> GetAccounts(
        [FromQuery] long? mapId,
        CancellationToken ct = default)
    {
        var accounts = await _sender.Send(new GetBudgetAccountsQuery(mapId), ct);

        var result = accounts.Select(a => new
        {
            code       = a.Code,
            name       = a.NameTh,
            group      = a.Group,
            type       = a.Type,
            sortIndex  = a.SortIndex,
            isEditable = a.IsEditable,
            editHint   = a.EditHint
        });

        return Ok(result);
    }

    /// <summary>
    /// For BAU, <paramref name="projectCode"/> is irrelevant — the sentinel "BAU" is used
    /// to match legacy data.
    /// </summary>
    [HttpGet("/api/budget/rollforward")]
    public async Task<IActionResult> GetRollForward(
        [FromQuery] long    mapId,
        [FromQuery] int     fy,
        [FromQuery] string  budgetType,
        [FromQuery] string? projectCode,
        CancellationToken   ct)
    {
        var effectiveProject = string.Equals(budgetType, "BAU", StringComparison.OrdinalIgnoreCase)
            ? "BAU"
            : (projectCode ?? "");

        var vm = await _sender.Send(
            new GetRollForwardForecastQuery(mapId, effectiveProject, fy), ct);

        return Ok(vm);
    }

    [HttpGet("/api/budget/check-exists")]
    public async Task<IActionResult> CheckExists(
        [FromQuery] long    mapId,
        [FromQuery] int     fiscalYear,
        [FromQuery] string  budgetType,
        [FromQuery] string? projectCode,
        CancellationToken ct)
    {
        var vm = await _sender.Send(
            new CheckBudgetExistsQuery(mapId, fiscalYear, budgetType, projectCode), ct);
        return Ok(new
        {
            found       = vm.Found,
            requestId   = vm.RequestId,
            requestGuid = vm.RequestGuid,
            status      = vm.Status,
            canEdit     = vm.CanEdit,
            isLocked    = vm.IsLocked,
            isApproved  = vm.IsApproved,
        });
    }

    #endregion

    #region Attachments

    /// <summary>
    /// Upload a comment attachment. Returns the relative URL for the stored file.
    /// ⚠ DBA must have added ATTACHMENT_PATH VARCHAR2(500) to BUDGET_SMARTREP_REQ_COMMENT first.
    /// </summary>
    [HttpPost("/api/budget/attachment")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    public async Task<IActionResult> UploadAttachment(
        IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            return BadRequest("No file provided.");

        var ext     = Path.GetExtension(file.FileName).ToLowerInvariant();
        var allowed = new[] { ".xlsx", ".xls", ".pdf", ".docx", ".doc",
                              ".png", ".jpg", ".jpeg", ".txt" };
        if (!allowed.Contains(ext))
            return BadRequest($"File type '{ext}' is not allowed.");

        var uploadDir  = Path.Combine(_env.WebRootPath, "uploads", "comments");
        Directory.CreateDirectory(uploadDir);

        var storedName = $"{Guid.NewGuid():N}_{Path.GetFileName(file.FileName)}";
        var fullPath   = Path.Combine(uploadDir, storedName);

        await using var stream = System.IO.File.Create(fullPath);
        await file.CopyToAsync(stream, ct);

        var relativeUrl = $"/uploads/comments/{storedName}";
        return Ok(new { url = relativeUrl, fileName = file.FileName });
    }

    [HttpPost("/api/budget/image")]
    [RequestSizeLimit(5 * 1024 * 1024)]
    public async Task<IActionResult> UploadCommentImage(IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            return BadRequest(new { error = "No file provided." });

        var allowedMime = new[] { "image/jpeg", "image/png", "image/gif", "image/webp" };
        if (!allowedMime.Contains(file.ContentType.ToLowerInvariant()))
            return BadRequest(new { error = "Only image files are allowed (jpg, png, gif, webp)." });

        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (ext is not (".jpg" or ".jpeg" or ".png" or ".gif" or ".webp"))
            return BadRequest(new { error = "File extension not allowed." });

        var folder = Path.Combine(_env.WebRootPath, "uploads", "comments", "images");
        Directory.CreateDirectory(folder);

        var safeName = $"{Guid.NewGuid():N}{ext}";
        var fullPath = Path.Combine(folder, safeName);

        await using var stream = System.IO.File.Create(fullPath);
        await file.CopyToAsync(stream, ct);

        return Ok(new { url = $"/uploads/comments/images/{safeName}" });
    }

    #endregion

    #region Workflow Actions

    /// <summary>
    /// Adds a comment to a budget request. The HTML body is sanitized to a small allow-list
    /// of tags/attributes/CSS properties; "data:" URIs are blocked and any relative URL that
    /// isn't under our own image upload path (/uploads/comments/images/) is stripped from
    /// src/href. Sanitized text is capped at 2,000 UTF-8 bytes.
    /// </summary>
    [HttpPost("/api/budget/{id:guid}/comment")]
    public async Task<IActionResult> AddComment(
        Guid id,
        [FromBody] AddCommentDto body,
        CancellationToken ct)
    {
        var requestId = BudgetIdEncoder.ToRequestId(id);
        var createdBy = User.Identity?.Name ?? "unknown";

        var sanitizer = new HtmlSanitizer();
        sanitizer.AllowedTags.Clear();
        sanitizer.AllowedTags.UnionWith(new[]
        {
            "p", "br", "strong", "em", "u", "s",
            "span", "a", "ol", "ul", "li", "h1", "h2", "h3", "img"
        });
        sanitizer.AllowedAttributes.Clear();
        sanitizer.AllowedAttributes.UnionWith(new[]
            { "href", "target", "class", "style", "src", "alt", "width", "height" });
        sanitizer.AllowedCssProperties.Clear();
        sanitizer.AllowedCssProperties.UnionWith(new[]
            { "color", "background-color", "font-size" });
        sanitizer.AllowedSchemes.Remove("data");
        sanitizer.FilterUrl += (s, e) =>
        {
            var url = e.OriginalUrl ?? string.Empty;
            if (url.StartsWith("/", StringComparison.Ordinal) &&
                !url.StartsWith("/uploads/comments/images/", StringComparison.OrdinalIgnoreCase))
            {
                e.SanitizedUrl = null;
            }
        };

        var safeHtml = sanitizer.Sanitize(body.Text ?? "");
        if (string.IsNullOrWhiteSpace(safeHtml) && string.IsNullOrWhiteSpace(body.AttachmentPath))
            return BadRequest(new { error = "Comment text or attachment is required." });

        if (System.Text.Encoding.UTF8.GetByteCount(safeHtml) > 2000)
            return BadRequest(new { error = "ข้อความยาวเกินกำหนด (2,000 ตัวอักษร)" });

        var detail = await _sender.Send(new GetBudgetDetailQuery(id), ct);
        if (detail is null) return NotFound();
        if (!CanAccessDept(detail.MapId))
            return StatusCode(StatusCodes.Status403Forbidden,
                new { error = "คุณไม่มีสิทธิ์แสดงความคิดเห็นในงบประมาณของแผนกนี้" });

        await _sender.Send(
            new AddBudgetCommentCommand(
                requestId, safeHtml, createdBy,
                ParentCommentId: null,
                AttachmentPath:  body.AttachmentPath), ct);
        return Ok();
    }

    [HttpPost("/api/budget/{id:guid}/submit")]
    public async Task<IActionResult> SubmitForReview(Guid id, CancellationToken ct)
    {
        var requestId   = BudgetIdEncoder.ToRequestId(id);
        var submittedBy = User.Identity?.Name ?? "unknown";
        try
        {
            await _sender.Send(new SubmitForReviewCommand(requestId, submittedBy), ct);
            return Ok(new { status = "Pending" });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("/api/budget/{id:guid}/cancel")]
    public async Task<IActionResult> CancelRequest(
        Guid id,
        [FromBody] CancelRequestDto body,
        CancellationToken ct)
    {
        var requestId   = BudgetIdEncoder.ToRequestId(id);
        var cancelledBy = User.Identity?.Name ?? "unknown";
        try
        {
            await _sender.Send(new CancelBudgetRequestCommand(requestId, cancelledBy, body.Reason), ct);
            return Ok(new { status = "Cancelled" });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    /// <summary>
    /// Drives a review-workflow action (approve/reject/etc.) for a budget request. A
    /// DbConstraintException (ORA-02290, a check constraint rejecting one of the values
    /// written during the action) is reported with the actual Oracle constraint name —
    /// parsed from the Oracle message text, not a hardcoded guess.
    /// </summary>
    [HttpPost("/api/budget/{id:guid}/action")]
    public async Task<IActionResult> ReviewAction(
        Guid id,
        [FromBody] ReviewActionDto body,
        CancellationToken ct)
    {
        var requestId = BudgetIdEncoder.ToRequestId(id);
        var actionBy  = User.Identity?.Name ?? "unknown";
        try
        {
            await _sender.Send(
                new BudgetReviewActionCommand(requestId, body.Action, actionBy, body.Remark), ct);
            return Ok();
        }
        catch (DbConstraintException cx)
        {
            _logger.LogError(cx,
                "Check constraint {Constraint} violated on request {Id} (action={Action}). " +
                "Full Oracle message: {Message}",
                cx.ConstraintName, id, body.Action, cx.OracleMessage);

            return UnprocessableEntity(new
            {
                error         = $"Oracle check constraint violated: {cx.ConstraintName}",
                constraint    = cx.ConstraintName,
                oracleMessage = cx.OracleMessage,
                action        = body.Action,
                requestId     = id,
            });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "ReviewAction failed for budget {Id} (action={Action})", id, body.Action);
            return StatusCode(500, new { error = "เกิดข้อผิดพลาดในการดำเนินการ กรุณาตรวจสอบ log ฝั่ง server" });
        }
    }

    #endregion

    #region Edit Lock Lifecycle

    /// <summary>Renews the pessimistic edit lock; called by wizard.js while the Edit page is open.</summary>
    [HttpPost("/api/budget/lock/heartbeat")]
    public IActionResult LockHeartbeat([FromBody] LockSlotDto s)
    {
        _editLock.Renew(LockKey(s.MapId, s.FiscalYear, s.BudgetType, s.ProjectCode), CurrentUserId);
        return Ok();
    }

    /// <summary>Releases the pessimistic edit lock; called by wizard.js when the Edit page closes.</summary>
    [HttpPost("/api/budget/lock/release")]
    public IActionResult LockRelease([FromBody] LockSlotDto s)
    {
        _editLock.Release(LockKey(s.MapId, s.FiscalYear, s.BudgetType, s.ProjectCode), CurrentUserId);
        return Ok();
    }

    #endregion

}
