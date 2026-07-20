using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Commands.Budget;
using Budget.Tips.Application.Models.Mail;
using Budget.Tips.Application.ViewModels.Budget;
using Budget.Tips.Domain.Entities.Budget;
using Budget.Tips.Domain.ValueObjects.Budget;

namespace Budget.Tips.Infrastructure.Persistence.Repositories.Budget;

public sealed class InMemoryBudgetRequestRepository : IBudgetRequestRepository
{
    private static readonly List<BudgetRequest> _items = Seed();
    // FiscalYear is stored in Christian Era (ค.ศ.) throughout the domain.
    // Views add +543 for Buddhist Era display. Using TH() here for seed labels only.
    private static int TH(int add = 0) => DateTime.Now.Year + add;

    public Task<IReadOnlyList<BudgetRequest>> GetAsync(
        BudgetRequestType? type, int? year, string? keyword, long? departmentMapId, CancellationToken ct)
    {
        IEnumerable<BudgetRequest> q = _items;

        if (type.HasValue)
            q = q.Where(x => x.Type == type.Value);

        if (year.HasValue)
            q = q.Where(x => x.FiscalYear == year.Value);

        // Direct MapId compare. Mock seed data has DepartmentMapId = null on all entries,
        // so filtering by any MapId returns 0 results in mock mode — accepted (see CLAUDE.md §7).
        if (departmentMapId.HasValue)
            q = q.Where(x => x.DepartmentMapId == departmentMapId.Value);

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var k = keyword.Trim();

            static bool Contains(string? hay, string needle) =>
                hay?.Contains(needle, StringComparison.CurrentCultureIgnoreCase) == true;

            static string TypeText(BudgetRequestType t) => t switch
            {
                BudgetRequestType.BAU => "BAU",
                BudgetRequestType.Project => "Project",
                _ => t.ToString()
            };

            static string StatusText(BudgetStatus s) => s switch
            {
                BudgetStatus.Draft       => "Draft",
                BudgetStatus.Pending     => "Pending",
                BudgetStatus.Revise      => "Revise",
                BudgetStatus.Fail        => "Fail",
                BudgetStatus.WaitApprove => "WaitApprove",
                BudgetStatus.Confirmed   => "Confirmed",
                BudgetStatus.Cancelled   => "Cancelled",
                BudgetStatus.Approved    => "Approved",
                _                        => s.ToString()
            };

            q = q.Where(x =>
                   Contains(x.Title, k)
                || Contains(x.Center, k)
                || Contains(TypeText(x.Type), k)
                || Contains(StatusText(x.Status), k)
                || Contains(x.StatusNote, k)                         // ✅ ค้นหาเจอ feedback
                || x.FiscalYear.ToString().Contains(k, StringComparison.OrdinalIgnoreCase)
                || (x.Reviewers?.Any(r => Contains(r, k)) ?? false)
            );
        }

        // เรียงล่าสุดก่อน
        q = q.OrderByDescending(x => x.CreatedAt);

        return Task.FromResult((IReadOnlyList<BudgetRequest>)q.ToList());
    }

    public Task<bool> SendForApprovalAsync(Guid id, CancellationToken ct)
    {
        var f = _items.FirstOrDefault(x => x.Id == id);
        if (f is null) return Task.FromResult(false);
        if (f.Status == BudgetStatus.Draft) f.Status = BudgetStatus.Pending;
        return Task.FromResult(true);
    }

    // ── CreateAsync (stub — InMemory mode; Oracle repo handles real writes) ──
    public Task<long> CreateAsync(
        SaveBudgetRequestCommand cmd,
        CancellationToken ct)
    {
        // InMemoryBudgetRequestRepository is Singleton/dev-only.
        // Write path always routes to OracleBudgetRequestRepository in production.
        // Return a fake ID so callers don't crash during local dev/testing.
        var fakeId = (long)(_items.Count + 1);
        return Task.FromResult(fakeId);
    }

    // ── UpdateStatusAsync (stub) ──────────────────────────────────────────────
    public Task<bool> UpdateStatusAsync(
        long requestId, string status, string modifiedBy, CancellationToken ct)
    {
        // No-op for in-memory mode.
        return Task.FromResult(true);
    }

    // ── CheckExistsAsync (stub — always returns not found in mock mode) ──────
    public Task<BudgetExistenceVm> CheckExistsAsync(
        long mapId, int fiscalYear, string budgetType, string? projectCode,
        CancellationToken ct)
        => Task.FromResult(new BudgetExistenceVm { Found = false });

    // ── UpdateAsync (stub) ────────────────────────────────────────────────────
    public Task<long> UpdateAsync(
        SaveBudgetRequestCommand cmd,
        CancellationToken ct)
        => Task.FromResult(cmd.RequestId);

    // ── GetForEditAsync (stub — always returns null in mock mode) ────────────
    public Task<BudgetRequestEditVm?> GetForEditAsync(
        long requestId,
        CancellationToken ct)
        => Task.FromResult<BudgetRequestEditVm?>(null);

    // ── GetRequestIdByCodeAsync (stub — mock rows have no REQUEST_CODE) ───────
    public Task<long?> GetRequestIdByCodeAsync(string requestCode, CancellationToken ct)
        => Task.FromResult<long?>(null);

    // ── SnapshotApprovedRequestAsync (stub — no Oracle in mock mode) ─────────
    public Task SnapshotApprovedRequestAsync(long requestId, string approvedBy, CancellationToken ct)
        => Task.CompletedTask;

    // ── GetForOverviewAsync (stub — empty in mock mode) ──────────────────────
    public Task<IReadOnlyList<BudgetRequestOverviewRow>> GetForOverviewAsync(
        IReadOnlyList<long>? mapIds, int fiscalYear, CancellationToken ct)
        => Task.FromResult<IReadOnlyList<BudgetRequestOverviewRow>>(Array.Empty<BudgetRequestOverviewRow>());

    // ── GetMailContextAsync (stub — no Oracle in mock mode) ──────────────────
    public Task<MailRequestContext?> GetMailContextAsync(long requestId, CancellationToken ct)
        => Task.FromResult<MailRequestContext?>(null);

    private static List<BudgetRequest> Seed()
    {
        var now = DateTime.UtcNow;
        return new()
        {
            // ── Existing 6 (CreatedBy added) ──────────────────────────────────

            new() {
                Title = "งบดำเนินงานประจำฝ่าย HR",
                Center = "BAU Center: HR",
                FiscalYear = TH(),
                Type = BudgetRequestType.BAU,
                Status = BudgetStatus.Draft,
                TotalBudget = 3_250_000m,
                CreatedBy = "สมหญิง รักงาน",
                Reviewers = { "รอเสนอผู้ตรวจสอบ" },
                StatusNote = "เตรียมแนบใบเสนอราคา (POC) และสรุปค่าใช้จ่ายรายเดือนย้อนหลัง 6 เดือน",
                CreatedAt = now.AddDays(-3).AddHours(-2)
            },
            new() {
                Title = "งบดำเนินงานประจำฝ่าย IT",
                Center = "BAU Center: IT",
                FiscalYear = TH(),
                Type = BudgetRequestType.BAU,
                Status = BudgetStatus.Pending,
                TotalBudget = 4_041_000m,
                CreatedBy = "สมชาย ใจดี",
                Reviewers = { "คุณกรทัศน์ (Accounting)", "คุณกนกพร (Finance)" },
                StatusNote = "กำลังตรวจสอบ: ขอใบแจงรายละเอียดหมวด 'ซอฟต์แวร์' แยกรายสัญญา",
                CreatedAt = now.AddDays(-1).AddHours(-4)
            },
            new() {
                Title = "โครงการปรับปรุงระบบเครือข่ายสาขา",
                Center = "Project Owner: IT",
                FiscalYear = TH(),
                Type = BudgetRequestType.Project,
                Status = BudgetStatus.Draft,
                TotalBudget = 12_500_000m,
                CreatedBy = "วิชัย เทคโนโลยี",
                Reviewers = { "ฝ่ายโครงสร้างพื้นฐาน" },
                StatusNote = "กรุณาแนบ TOR และแผนจัดซื้อ (PR Plan) รายไตรมาส",
                CreatedAt = now.AddDays(-5)
            },
            new() {
                Title = "โครงการ Mobile App ลูกค้า",
                Center = "Project Owner: MKT",
                FiscalYear = TH(1),
                Type = BudgetRequestType.Project,
                Status = BudgetStatus.Approved,
                TotalBudget = 8_800_000m,
                CreatedBy = "นภา มาร์เก็ตติ้ง",
                Reviewers = { "คณะกรรมการงบประมาณ" },
                StatusNote = "",
                CreatedAt = now.AddDays(-15)
            },
            new() {
                Title = "โครงการ Data Warehouse Phase 2",
                Center = "Project Owner: FIN",
                FiscalYear = TH(),
                Type = BudgetRequestType.Project,
                Status = BudgetStatus.Fail,
                TotalBudget = 18_400_000m,
                CreatedBy = "ประภา การเงิน",
                Reviewers = { "คุณกรทัศน์ (Accounting)", "คุณนารา (Budget Control)", "คุณสายชล (CFO)" },
                StatusNote = "ไม่อนุมัติ: วงเงินรวมเกินเพดานปีนี้ 15% และไม่มีแผนเลื่อนงบของโครงการอื่น",
                CreatedAt = now.AddDays(-8).AddHours(-6)
            },
            new() {
                Title = "งบดำเนินงานประจำฝ่ายจัดซื้อ",
                Center = "BAU Center: Purchasing",
                FiscalYear = TH(-1),
                Type = BudgetRequestType.BAU,
                Status = BudgetStatus.Pending,
                TotalBudget = 2_175_000m,
                CreatedBy = "จิรา จัดซื้อ",
                Reviewers = { "คุณสิทธิชัย", "คุณวารุณี", "คุณภาสกร", "คุณจิราภรณ์" },
                StatusNote = "โปรดตรวจสอบสัญญาบริการขนส่ง—มีการทับซ้อนสัญญาเดิม",
                CreatedAt = now.AddDays(-20).AddHours(-2)
            },

            // ── New 14 items — full status coverage ───────────────────────────

            // Draft (1 more → total 3)
            new() {
                Title = "งบดำเนินงานประจำฝ่ายกฎหมาย",
                Center = "BAU Center: Legal",
                FiscalYear = TH(),
                Type = BudgetRequestType.BAU,
                Status = BudgetStatus.Draft,
                TotalBudget = 1_850_000m,
                CreatedBy = "อุปการ กฎหมาย",
                Reviewers = { "รอเสนอผู้ตรวจสอบ" },
                StatusNote = "รอรวบรวมค่าธรรมเนียมสมาคมและค่าที่ปรึกษากฎหมายภายนอก",
                CreatedAt = now.AddDays(-2)
            },

            // Pending (1 more → total 3)
            new() {
                Title = "งบดำเนินงานประจำฝ่ายการเงิน",
                Center = "BAU Center: Finance",
                FiscalYear = TH(),
                Type = BudgetRequestType.BAU,
                Status = BudgetStatus.Pending,
                TotalBudget = 5_620_000m,
                CreatedBy = "บัญชี ดีงาม",
                Reviewers = { "คุณนารา (Budget Control)" },
                StatusNote = "ตรวจสอบรายการค่าสอบบัญชีและค่าธรรมเนียมนักคณิตศาสตร์",
                CreatedAt = now.AddDays(-4).AddHours(-1)
            },

            // Revise (2)
            new() {
                Title = "โครงการพัฒนาระบบ HR Self-Service",
                Center = "Project Owner: HR",
                FiscalYear = TH(),
                Type = BudgetRequestType.Project,
                Status = BudgetStatus.Revise,
                TotalBudget = 6_300_000m,
                CreatedBy = "HR พัฒนา",
                Reviewers = { "คุณกนกพร (Finance)", "คุณวิทยา (IT)" },
                StatusNote = "ขอให้ปรับ Forecast ไตรมาส 3-4 ใหม่และแนบเอกสาร TOR ฉบับสมบูรณ์",
                CreatedAt = now.AddDays(-10)
            },
            new() {
                Title = "โครงการอัปเกรดระบบ ERP",
                Center = "Project Owner: IT",
                FiscalYear = TH(1),
                Type = BudgetRequestType.Project,
                Status = BudgetStatus.Revise,
                TotalBudget = 22_000_000m,
                CreatedBy = "ไอที ระบบ",
                Reviewers = { "คุณสายชล (CFO)", "คุณกรทัศน์ (Accounting)" },
                StatusNote = "ให้แยกรายการ License และ Implementation ออกจากกัน",
                CreatedAt = now.AddDays(-12).AddHours(-3)
            },

            // Fail (1 more → total 2)
            new() {
                Title = "งบดำเนินงานประจำฝ่ายปฏิบัติการ",
                Center = "BAU Center: Operation",
                FiscalYear = TH(),
                Type = BudgetRequestType.BAU,
                Status = BudgetStatus.Fail,
                TotalBudget = 7_100_000m,
                CreatedBy = "ปฏิบัติการ ดี",
                Reviewers = { "คุณนารา (Budget Control)", "คุณสายชล (CFO)" },
                StatusNote = "ไม่อนุมัติ: สัดส่วนค่าล่วงเวลาสูงเกิน 25% ของงบบุคคล",
                CreatedAt = now.AddDays(-25)
            },

            // WaitApprove (2)
            new() {
                Title = "โครงการ Digital Marketing Platform",
                Center = "Project Owner: MKT",
                FiscalYear = TH(),
                Type = BudgetRequestType.Project,
                Status = BudgetStatus.WaitApprove,
                TotalBudget = 9_450_000m,
                CreatedBy = "การตลาด ดิจิทัล",
                Reviewers = { "คณะกรรมการงบประมาณ" },
                StatusNote = "ผ่านการตรวจสอบแล้ว รอคณะกรรมการลงนาม",
                CreatedAt = now.AddDays(-7)
            },
            new() {
                Title = "โครงการ Business Intelligence Dashboard",
                Center = "Project Owner: FIN",
                FiscalYear = TH(1),
                Type = BudgetRequestType.Project,
                Status = BudgetStatus.WaitApprove,
                TotalBudget = 14_200_000m,
                CreatedBy = "การเงิน วิเคราะห์",
                Reviewers = { "คณะกรรมการงบประมาณ", "คุณสายชล (CFO)" },
                StatusNote = "อยู่ระหว่างรอนัดประชุมคณะกรรมการ",
                CreatedAt = now.AddDays(-9).AddHours(-5)
            },

            // Confirmed (3)
            new() {
                Title = "งบดำเนินงานประจำฝ่าย IT (ปีถัดไป)",
                Center = "BAU Center: IT",
                FiscalYear = TH(1),
                Type = BudgetRequestType.BAU,
                Status = BudgetStatus.Confirmed,
                TotalBudget = 4_800_000m,
                CreatedBy = "ไอที ยืนยัน",
                Reviewers = { "คุณกรทัศน์ (Accounting)", "คุณกนกพร (Finance)" },
                StatusNote = "",
                CreatedAt = now.AddDays(-30)
            },
            new() {
                Title = "งบดำเนินงานประจำฝ่าย HR (ปีถัดไป)",
                Center = "BAU Center: HR",
                FiscalYear = TH(1),
                Type = BudgetRequestType.BAU,
                Status = BudgetStatus.Confirmed,
                TotalBudget = 3_900_000m,
                CreatedBy = "HR ยืนยัน",
                Reviewers = { "คุณกนกพร (Finance)" },
                StatusNote = "",
                CreatedAt = now.AddDays(-28)
            },
            new() {
                Title = "โครงการปรับปรุง Data Center",
                Center = "Project Owner: IT",
                FiscalYear = TH(1),
                Type = BudgetRequestType.Project,
                Status = BudgetStatus.Confirmed,
                TotalBudget = 31_500_000m,
                CreatedBy = "ปฏิบัติการ โปร",
                Reviewers = { "คณะกรรมการงบประมาณ", "คุณสายชล (CFO)" },
                StatusNote = "",
                CreatedAt = now.AddDays(-35)
            },

            // Cancelled (2)
            new() {
                Title = "โครงการจัดซื้อระบบ WMS",
                Center = "Project Owner: Purchasing",
                FiscalYear = TH(),
                Type = BudgetRequestType.Project,
                Status = BudgetStatus.Cancelled,
                TotalBudget = 11_000_000m,
                CreatedBy = "จัดซื้อ ยกเลิก",
                Reviewers = { "คุณกรทัศน์ (Accounting)" },
                StatusNote = "ยกเลิก: โครงการถูกรวมเข้ากับ ERP Upgrade",
                CreatedAt = now.AddDays(-40)
            },
            new() {
                Title = "งบโฆษณาประจำปีฝ่าย Marketing",
                Center = "BAU Center: Marketing",
                FiscalYear = TH(),
                Type = BudgetRequestType.BAU,
                Status = BudgetStatus.Cancelled,
                TotalBudget = 4_500_000m,
                CreatedBy = "การตลาด ยกเลิก",
                Reviewers = { "คุณกนกพร (Finance)" },
                StatusNote = "ยกเลิก: ปรับโครงสร้างองค์กรฝ่าย Marketing",
                CreatedAt = now.AddDays(-45)
            },

            // Approved (2 more → total 3)
            new() {
                Title = "โครงการ e-Contract ระบบสัญญาอิเล็กทรอนิกส์",
                Center = "Project Owner: Legal",
                FiscalYear = TH(),
                Type = BudgetRequestType.Project,
                Status = BudgetStatus.Approved,
                TotalBudget = 5_750_000m,
                CreatedBy = "กฎหมาย อนุมัติ",
                Reviewers = { "คณะกรรมการงบประมาณ" },
                StatusNote = "",
                CreatedAt = now.AddDays(-22)
            },
            new() {
                Title = "งบดำเนินงานประจำฝ่ายการเงิน (ปีถัดไป)",
                Center = "BAU Center: Finance",
                FiscalYear = TH(1),
                Type = BudgetRequestType.BAU,
                Status = BudgetStatus.Approved,
                TotalBudget = 6_100_000m,
                CreatedBy = "การเงิน อนุมัติ",
                Reviewers = { "คณะกรรมการงบประมาณ", "คุณสายชล (CFO)" },
                StatusNote = "",
                CreatedAt = now.AddDays(-18)
            },
        };
    }
}
