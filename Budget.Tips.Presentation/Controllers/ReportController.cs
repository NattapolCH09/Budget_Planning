using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Queries.Report;
using Budget.Tips.Application.ViewModels.Report;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Budget.Tips.Presentation.Controllers;

[Authorize]
public sealed class ReportController : Controller
{
    private const string ContentTypeXlsx =
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private readonly ISender                 _sender;
    private readonly IReportJobService       _jobService;
    private readonly IReportProgressReporter _reporter;
    private readonly ITestModeService        _testMode;

    public ReportController(
        ISender                 sender,
        IReportJobService       jobService,
        IReportProgressReporter reporter,
        ITestModeService        testMode)
    {
        _sender     = sender;
        _jobService = jobService;
        _reporter   = reporter;
        _testMode   = testMode;
    }

    [HttpGet("/Report")]
    public IActionResult Index()
    {
        // New request-based reports (from the approved snapshot) are visible to everyone.
        var types = new List<ReportTypeOption>
        {
            new("Checklist",              "Checklist"),
            new("Consol-BAU-Request",     "Consol BAU"),
            new("Consol-Project-Request", "Consol Project"),
        };

        // Legacy FORECASTDETAIL reports stay available as an admin-only fallback.
        // Uses the existing test-mode role; default users (test mode off, or Reviewer/Drafter)
        // see only the new reports.
        var test = _testMode.Current;
        if (test.IsActive && test.Role == TestRole.Admin)
        {
            types.Add(new("Consol-BAU",     "Consol BAU (เดิม / FORECASTDETAIL)"));
            types.Add(new("Consol-Project", "Consol Project (เดิม / FORECASTDETAIL)"));
        }

        return View(new ReportIndexVm { ReportTypes = types });
    }

    // ── Job-based flow ──────────────────────────────────────────────────────────

    [HttpPost("/Report/StartGenerate")]
    [ValidateAntiForgeryToken]
    public IActionResult StartGenerate([FromForm] ReportRequestDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.ReportType))
            return BadRequest(new { message = "กรุณาเลือกประเภทรายงาน" });

        if (!TryResolveDateRange(dto, out var startDate, out var endDate, out var error))
            return BadRequest(new { message = error });

        var jobId = _jobService.StartJob(dto.ReportType, startDate, endDate);
        return Ok(new { jobId });
    }

    [HttpGet("/Report/Progress/{jobId}")]
    public IActionResult Progress(string jobId)
    {
        var jobStatus = _reporter.GetStatus(jobId);
        if (jobStatus is null)
            return NotFound(new { message = "ไม่พบข้อมูลรายงาน" });

        return Ok(new
        {
            jobId        = jobStatus.JobId,
            percent      = jobStatus.Percent,
            status       = jobStatus.Status,
            currentStep  = jobStatus.CurrentStep,
            isCompleted  = jobStatus.IsCompleted,
            isFailed     = jobStatus.IsFailed,
            errorMessage = jobStatus.ErrorMessage
        });
    }

    [HttpGet("/Report/DownloadGenerated/{jobId}")]
    public async Task<IActionResult> DownloadGenerated(string jobId, CancellationToken ct)
    {
        var jobStatus = _reporter.GetStatus(jobId);
        if (jobStatus is null)
            return NotFound(new { message = "ไม่พบข้อมูลรายงาน" });
        if (!jobStatus.IsCompleted)
            return BadRequest(new { message = "รายงานยังไม่เสร็จสมบูรณ์" });
        if (jobStatus.IsFailed)
            return UnprocessableEntity(new { message = "รายงานจัดทำไม่สำเร็จ" });

        var filePath = jobStatus.FilePath;
        if (string.IsNullOrEmpty(filePath))
            return NotFound(new { message = "ไม่พบไฟล์รายงาน กรุณาจัดทำรายงานใหม่อีกครั้ง" });

        byte[] bytes;
        try
        {
            bytes = await System.IO.File.ReadAllBytesAsync(filePath, ct);
        }
        catch (FileNotFoundException)
        {
            return NotFound(new { message = "ไม่พบไฟล์รายงาน กรุณาจัดทำรายงานใหม่อีกครั้ง" });
        }

        // Clears FilePath and deletes the temp file — must happen after reading.
        _reporter.MarkDownloaded(jobId);

        return File(bytes, ContentTypeXlsx, BuildFileName(jobStatus.ReportType));
    }

    // ── Legacy direct-download endpoint (backward compatibility only) ───────────

    [HttpPost("/Report/Download")]
    public async Task<IActionResult> Download([FromForm] ReportRequestDto dto, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(dto.ReportType))
            return BadRequest(new { message = "กรุณาเลือกประเภทรายงาน" });

        if (!TryResolveDateRange(dto, out var startDate, out var endDate, out var error))
            return BadRequest(new { message = error });

        byte[] bytes;
        try
        {
            bytes = await _sender.Send(
                new GenerateConsolReportQuery(dto.ReportType, startDate, endDate), ct);
        }
        catch (ApplicationException ex)
        {
            return UnprocessableEntity(new { message = ex.Message });
        }

        return File(bytes, ContentTypeXlsx, BuildFileName(dto.ReportType));
    }

    // ── Per-request export (synchronous direct download) ────────────────────────
    // {id} is the same GUID the Detail page uses (BudgetDetailVm.Id / BudgetIdEncoder).
    [HttpGet("/Report/RequestExport/{id:guid}")]
    public async Task<IActionResult> RequestExport(Guid id, CancellationToken ct)
    {
        Application.Queries.Report.RequestReportResult r;
        try
        {
            r = await _sender.Send(new Application.Queries.Report.GenerateRequestReportQuery(id), ct);
        }
        catch (InvalidOperationException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        return File(r.Bytes, ContentTypeXlsx, r.FileName);
    }

    // ── Helpers ─────────────────────────────────────────────────────────────────

    private static string BuildFileName(string reportType)
    {
        // CE year — display moved to Gregorian in Program.cs RequestLocalization.
        var today = DateOnly.FromDateTime(DateTime.Today);
        return $"{reportType}_{today.Year}{today.Month:00}{today.Day:00}.xlsx";
    }

    /// <summary>
    /// Resolve the date range used downstream by <c>_jobService.StartJob</c> /
    /// <c>GenerateConsolReportQuery</c>. Prefers the new fiscal-year input
    /// (CE) and falls back to the legacy startDate/endDate strings so any caller
    /// still posting the old form shape keeps working.
    ///
    /// Fiscal-year semantics here = full Gregorian year (Jan 1 – Dec 31) —
    /// matches the rest of the codebase per CLAUDE.md (FiscalYear stored CE).
    /// </summary>
    private static bool TryResolveDateRange(
        ReportRequestDto dto,
        out DateOnly startDate,
        out DateOnly endDate,
        out string?  error)
    {
        if (dto.FiscalYear.HasValue && dto.FiscalYear.Value > 0)
        {
            var fy = dto.FiscalYear.Value;
            startDate = new DateOnly(fy, 1,  1);
            endDate   = new DateOnly(fy, 12, 31);
            error     = null;
            return true;
        }

        if (!DateOnly.TryParse(dto.StartDate, out startDate))
        {
            endDate = default;
            error   = "วันที่เริ่มต้นไม่ถูกต้อง";
            return false;
        }
        if (!DateOnly.TryParse(dto.EndDate, out endDate))
        {
            error = "วันที่สิ้นสุดไม่ถูกต้อง";
            return false;
        }
        if (startDate > endDate)
        {
            error = "วันที่เริ่มต้นต้องไม่เกินวันที่สิ้นสุด";
            return false;
        }

        error = null;
        return true;
    }
}

// Form-binding DTO — lives in Presentation because it is specific to the HTTP form.
public sealed class ReportRequestDto
{
    public string ReportType { get; set; } = string.Empty;

    /// <summary>Preferred input — fiscal year in CE (e.g. 2027).</summary>
    public int?   FiscalYear { get; set; }

    /// <summary>Legacy date inputs — kept for backward compat with any caller
    /// still posting the old form shape (direct POST to /Report/Download etc.).</summary>
    public string StartDate  { get; set; } = string.Empty;
    public string EndDate    { get; set; } = string.Empty;
}
