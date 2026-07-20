using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Models.Budget;
using Budget.Tips.Application.Queries.Budget;
using Budget.Tips.Domain.ValueObjects.Budget;

namespace Budget.Tips.Infrastructure.Persistence.Repositories.Budget;

public sealed class MockBudgetDetailRepository : IBudgetDetailRepository
{
    private readonly IBudgetAccountRepository _accountRepo;

    public MockBudgetDetailRepository(IBudgetAccountRepository accountRepo)
    {
        _accountRepo = accountRepo;
    }

    public async Task<BudgetDetailVm?> GetDetailAsync(Guid id, CancellationToken ct = default)
    {
        BudgetDetailVm vm = await BuildMockAsync(id, ct);
        return vm;
    }

    // ─── Row value helpers ────────────────────────────────────

    private static BudgetRowValues Row(
        decimal? budget, decimal actual, decimal forecast,
        decimal? remaining, bool remPos,
        decimal b1, decimal b2, decimal b3)
        => new(budget, actual, forecast, remaining, remPos, b1, b2, b3);

    private static BudgetRowValues MonthRow(
        decimal actual, decimal forecast,
        decimal b1, decimal b2, decimal b3)
        => new(null, actual, forecast, null, false, b1, b2, b3);

    // ─── Mock data generators ─────────────────────────────────

    private static decimal GenerateMockAmount(int idx, int offset)
        => 50_000m + (idx * 1_750m) + (offset * 3_000m);

    private static readonly string[] _monthNames =
    {
        "มกราคม","กุมภาพันธ์","มีนาคม","เมษายน",
        "พฤษภาคม","มิถุนายน","กรกฎาคม","สิงหาคม",
        "กันยายน","ตุลาคม","พฤศจิกายน","ธันวาคม"
    };

    private static List<BudgetMonthRow> Months12(
        decimal actual, decimal forecast,
        decimal b1, decimal b2, decimal b3)
    {
        decimal a  = Math.Round(actual   / 12, 0);
        decimal f  = Math.Round(forecast / 12, 0);
        decimal r1 = Math.Round(b1 / 12, 0);
        decimal r2 = Math.Round(b2 / 12, 0);
        decimal r3 = Math.Round(b3 / 12, 0);
        return _monthNames.Select(m => new BudgetMonthRow(m, MonthRow(a, f, r1, r2, r3))).ToList();
    }

    private static List<BudgetMonthRow> GenerateMockMonths(int idx)
    {
        string[] months = {
            "มกราคม","กุมภาพันธ์","มีนาคม","เมษายน",
            "พฤษภาคม","มิถุนายน","กรกฎาคม","สิงหาคม",
            "กันยายน","ตุลาคม","พฤศจิกายน","ธันวาคม"
        };
        return months.Select((m, i) => new BudgetMonthRow(
            m,
            MonthRow(
                GenerateMockAmount(idx, i),
                GenerateMockAmount(idx, i + 1),
                GenerateMockAmount(idx, i + 2),
                GenerateMockAmount(idx, i + 3),
                GenerateMockAmount(idx, i + 4)
            )
        )).ToList();
    }

    // ─── Build ────────────────────────────────────────────────

    private async Task<BudgetDetailVm> BuildMockAsync(Guid id, CancellationToken ct)
    {
        var opexTable = await BuildOpexTable(ct);

        return new BudgetDetailVm
        {
            Id            = id,
            RequestNumber = "BDG-2026-0042",
            DepartmentName  = "ฝ่ายพัฒนาระบบสารสนเทศ",
            RequestTypeName = "BAU",
            FiscalYear    = 2569,
            Status        = BudgetStatus.Pending,
            StatusKey     = "pending",
            UserRole      = "role-requester",

            DataHints = new Dictionary<string, BudgetDataHintVm>
            {
                ["confirmed"]       = new("fa-circle-check", "จะใช้ข้อมูลที่ยืนยันแล้ว ณ 17 มี.ค. 2569 16:00"),
                ["fail"]            = new("fa-circle-info",  "จะใช้ข้อมูลที่ส่งตรวจสอบล่าสุด ณ 17 มี.ค. 2569 14:30"),
                ["revise-rejected"] = new("fa-circle-info",  "จะใช้ข้อมูลที่ยืนยันไว้ก่อนหน้า ณ 17 มี.ค. 2569 16:00"),
            },

            CreatedByName       = "สมชาย ใจดี",
            CreatedByDept       = "ฝ่ายพัฒนาระบบ",
            CreatedAtDisplay    = "17 มี.ค. 2569",
            LastModifiedDisplay = "18 มี.ค. 2569",
            RevisionCount       = 2,
            CreatedBy           = "สมชาย ใจดี",
            LastModifiedBy      = "สมชาย ใจดี",
            LastModified        = new DateTime(2026, 3, 18, 9, 15, 0, DateTimeKind.Utc),

            Comments = new List<BudgetCommentVm>
            {
                new() {
                    Type       = BudgetCommentType.System,
                    SystemText = "ส่งคำขอตรวจสอบแล้ว \u00a0•\u00a0 17 มี.ค. 2569 16:00"
                },
                new() {
                    Type          = BudgetCommentType.Regular,
                    AvatarClass   = "bd-avatar-sc",
                    AvatarInitials= "สช",
                    AuthorName    = "สมชาย ใจดี",
                    Department    = "— ฝ่ายพัฒนาระบบ",
                    TimeDisplay   = "17 มี.ค. 2569 16:05",
                    Text          = "ส่งคำขอเรียบร้อยแล้วครับ รบกวนพิจารณาด้วยนะครับ"
                },
                new() {
                    Type          = BudgetCommentType.Action,
                    ActionIcon    = "fa-rotate-left",
                    ActionLabel   = "อนุญาตให้แก้ไข",
                    AvatarClass   = "bd-avatar-vt",
                    AvatarInitials= "วต",
                    AuthorName    = "ผู้ตรวจสอบ",
                    Department    = "— ฝ่ายการเงิน",
                    TimeDisplay   = "19 มี.ค. 2569",
                    Text          = "กรุณาปรับ Forecast เดือน ก.ค.-ส.ค. ใหม่"
                },
                new() {
                    Type          = BudgetCommentType.Regular,
                    AvatarClass   = "bd-avatar-fc",
                    AvatarInitials= "FC",
                    AuthorName    = "Finance Controller",
                    Department    = "— ฝ่ายการเงิน",
                    TimeDisplay   = "18 มี.ค. 2569 10:30",
                    Text          = "ตรวจสอบแล้ว Forecast บางเดือนยังไม่ครบ",
                    Attachment    = new("fa-file-excel", "หมายเหตุ-ตรวจสอบ.xlsx", "245 KB")
                },
            },

            Activities = new List<BudgetActivityVm>
            {
                new("bd-dot-event",    "ส่งคำขอตรวจสอบแล้ว",   "สมชาย ใจดี • 17 มี.ค. 2569 16:00"),
                new("bd-dot-revision", "สร้างคำขอใหม่ (Rev.1)", "สมชาย ใจดี • 17 มี.ค. 2569 15:59"),
            },

            OpexTable  = opexTable,
            BrainTable = BuildBrainTable(),
            AssetTable = BuildAssetTable(),
        };
    }

    // ─── Tab 3: Opex — built from account master ──────────────

    private async Task<BudgetTableData> BuildOpexTable(CancellationToken ct)
    {
        var accounts = await _accountRepo.GetAllAsync(ct);

        var sections = accounts
            .OrderBy(a => a.SortIndex)
            .GroupBy(a => a.Group)
            .Select(grp =>
            {
                var items = grp.Select(a => new BudgetTableItem(
                    $"s{a.SortIndex}",
                    $"{a.Code} \u2014 {a.NameTh}",
                    Row(
                        GenerateMockAmount(a.SortIndex, 0),
                        GenerateMockAmount(a.SortIndex, 1),
                        GenerateMockAmount(a.SortIndex, 2),
                        GenerateMockAmount(a.SortIndex, 3),
                        true,
                        GenerateMockAmount(a.SortIndex, 4),
                        GenerateMockAmount(a.SortIndex, 5),
                        GenerateMockAmount(a.SortIndex, 6)
                    ),
                    GenerateMockMonths(a.SortIndex)
                )).ToArray();

                var subtotal = Row(
                    items.Sum(i => i.Values.Budget ?? 0m),
                    items.Sum(i => i.Values.Actual),
                    items.Sum(i => i.Values.Forecast),
                    items.Sum(i => i.Values.Remaining ?? 0m),
                    true,
                    items.Sum(i => i.Values.Budget1),
                    items.Sum(i => i.Values.Budget2),
                    items.Sum(i => i.Values.Budget3)
                );

                return new BudgetTableSection(
                    grp.Key,
                    grp.Key == "ทรัพย์สินทั่วไป" ? "asset" : "expense",
                    "รวม",
                    items,
                    subtotal
                );
            }).ToArray();

        var allItems = sections.SelectMany(s => s.Items).ToArray();
        var footer   = new BudgetTableFooter("รวมทั้งหมด", Row(
            allItems.Sum(i => i.Values.Budget    ?? 0m),
            allItems.Sum(i => i.Values.Actual),
            allItems.Sum(i => i.Values.Forecast),
            allItems.Sum(i => i.Values.Remaining ?? 0m),
            true,
            allItems.Sum(i => i.Values.Budget1),
            allItems.Sum(i => i.Values.Budget2),
            allItems.Sum(i => i.Values.Budget3)
        ));

        return new BudgetTableData(2569, sections, footer);
    }

    // ─── Tab 4: Brain ─────────────────────────────────────────

    private static BudgetTableData BuildBrainTable() => new(
        CurrentYear: 2569,
        Sections: new[]
        {
            new BudgetTableSection(
                SectionName    : "ค่าเช่าบริการระบบงาน, อุปกรณ์คอมพิวเตอร์, เครือข่ายและค่าติดตั้ง",
                GroupKey       : "brain-lease",
                SubtotalLabel  : "รวม",
                SubtotalValues : Row(1_000_000, 405_400, 530_000, 64_600, true, 1_050_000, 1_100_000, 1_150_000),
                Items: new[]
                {
                    new BudgetTableItem("b1", "CLD-001 \u2014 Microsoft Azure (Compute + Storage)",
                        Row(600_000, 285_400, 320_000, -5_400, true, 630_000, 660_000, 690_000),
                        Months12(285_400, 320_000, 630_000, 660_000, 690_000)),
                    new BudgetTableItem("b2", "CLD-002 \u2014 Internet Leased Line (400 Mbps)",
                        Row(400_000, 120_000, 210_000, 70_000, true, 420_000, 440_000, 450_000),
                        Months12(120_000, 210_000, 420_000, 440_000, 450_000)),
                }),

            new BudgetTableSection(
                SectionName    : "ค่าบำรุงรักษาระบบด้าน IT (MA) - Software",
                GroupKey       : "brain-ma-sw",
                SubtotalLabel  : "รวม",
                SubtotalValues : Row(1_150_000, 575_000, 575_000, 0, true, 1_207_500, 1_265_000, 1_322_500),
                Items: new[]
                {
                    new BudgetTableItem("b3", "SW-001 \u2014 ระบบบัญชีและการเงิน (ERP)",
                        Row(750_000, 375_000, 375_000, 0, true, 787_500, 825_000, 862_500),
                        Months12(375_000, 375_000, 787_500, 825_000, 862_500)),
                    new BudgetTableItem("b4", "SW-002 \u2014 ระบบ HR และเงินเดือน",
                        Row(400_000, 200_000, 200_000, 0, true, 420_000, 440_000, 460_000),
                        Months12(200_000, 200_000, 420_000, 440_000, 460_000)),
                }),

            new BudgetTableSection(
                SectionName    : "ค่าบำรุงรักษาระบบด้าน IT (MA) - Hardware",
                GroupKey       : "brain-ma-hw",
                SubtotalLabel  : "รวม",
                SubtotalValues : Row(480_000, 240_000, 240_000, 0, true, 504_000, 528_000, 552_000),
                Items: new[]
                {
                    new BudgetTableItem("b5", "HW-001 \u2014 Server &amp; Storage MA",
                        Row(480_000, 240_000, 240_000, 0, true, 504_000, 528_000, 552_000),
                        Months12(240_000, 240_000, 504_000, 528_000, 552_000)),
                }),

            new BudgetTableSection(
                SectionName    : "Software Subscription &amp; Annual Services",
                GroupKey       : "brain-sas",
                SubtotalLabel  : "รวม",
                SubtotalValues : Row(320_000, 160_000, 160_000, 0, true, 336_000, 352_000, 368_000),
                Items: new[]
                {
                    new BudgetTableItem("b6", "SAS-001 \u2014 Microsoft 365 (E3 License)",
                        Row(320_000, 160_000, 160_000, 0, true, 336_000, 352_000, 368_000),
                        Months12(160_000, 160_000, 336_000, 352_000, 368_000)),
                }),
        },
        Footer: new("Total Gross",
            Row(2_950_000, 1_380_400, 1_505_000, 64_600, true, 3_097_500, 3_245_000, 3_392_500)));

    // ─── Tab 5: Asset ─────────────────────────────────────────

    private static BudgetTableData BuildAssetTable() => new(
        CurrentYear: 2569,
        Sections: new[]
        {
            new BudgetTableSection(
                SectionName    : "10604001 \u2014 เครื่องใช้สำนักงาน",
                GroupKey       : "asset-10604",
                SubtotalLabel  : "รวม",
                SubtotalValues : Row(280_000, 140_000, 140_000, 0, true, 294_000, 308_000, 322_000),
                Items: new[]
                {
                    new BudgetTableItem("a1", "เครื่องใช้สำนักงานทั่วไป",
                        Row(280_000, 140_000, 140_000, 0, true, 294_000, 308_000, 322_000),
                        Months12(140_000, 140_000, 294_000, 308_000, 322_000)),
                }),

            new BudgetTableSection(
                SectionName    : "10605001 \u2014 เฟอร์นิเจอร์และเครื่องตกแต่งสำนักงาน",
                GroupKey       : "asset-10605",
                SubtotalLabel  : "รวม",
                SubtotalValues : Row(150_000, 75_000, 75_000, 0, true, 157_500, 165_000, 172_500),
                Items: new[]
                {
                    new BudgetTableItem("a2", "โต๊ะ / เก้าอี้ / ตู้เก็บเอกสาร",
                        Row(150_000, 75_000, 75_000, 0, true, 157_500, 165_000, 172_500),
                        Months12(75_000, 75_000, 157_500, 165_000, 172_500)),
                }),

            new BudgetTableSection(
                SectionName    : "10606001 \u2014 เครื่องคอมพิวเตอร์",
                GroupKey       : "asset-10606",
                SubtotalLabel  : "รวม",
                SubtotalValues : Row(850_000, 320_500, 485_000, 44_500, true, 892_500, 935_000, 977_500),
                Items: new[]
                {
                    new BudgetTableItem("a3", "Notebook / Desktop / Monitor",
                        Row(850_000, 320_500, 485_000, 44_500, true, 892_500, 935_000, 977_500),
                        Months12(320_500, 485_000, 892_500, 935_000, 977_500)),
                }),

            new BudgetTableSection(
                SectionName    : "10607001 \u2014 ส่วนปรับปรุงตามสัญญาเช่า",
                GroupKey       : "asset-10607",
                SubtotalLabel  : "รวม",
                SubtotalValues : Row(200_000, 0, 200_000, 0, true, 210_000, 220_000, 230_000),
                Items: new[]
                {
                    new BudgetTableItem("a4", "ปรับปรุงพื้นที่สำนักงาน",
                        Row(200_000, 0, 200_000, 0, true, 210_000, 220_000, 230_000),
                        Months12(0, 200_000, 210_000, 220_000, 230_000)),
                }),

            new BudgetTableSection(
                SectionName    : "10608001 \u2014 ระบบสัญญาณเครือข่ายและไฟฟ้า",
                GroupKey       : "asset-10608",
                SubtotalLabel  : "รวม",
                SubtotalValues : Row(320_000, 160_000, 160_000, 0, true, 336_000, 352_000, 368_000),
                Items: new[]
                {
                    new BudgetTableItem("a5", "Network Switch / Access Point / UPS",
                        Row(320_000, 160_000, 160_000, 0, true, 336_000, 352_000, 368_000),
                        Months12(160_000, 160_000, 336_000, 352_000, 368_000)),
                }),

            new BudgetTableSection(
                SectionName    : "10701001 \u2014 โปรแกรมคอมพิวเตอร์",
                GroupKey       : "asset-10701",
                SubtotalLabel  : "รวม",
                SubtotalValues : Row(150_000, 85_000, 65_000, 0, true, 157_500, 165_000, 172_500),
                Items: new[]
                {
                    new BudgetTableItem("a6", "Software License (Perpetual)",
                        Row(150_000, 85_000, 65_000, 0, true, 157_500, 165_000, 172_500),
                        Months12(85_000, 65_000, 157_500, 165_000, 172_500)),
                }),
        },
        Footer: new("Total Asset",
            Row(1_950_000, 780_500, 1_125_000, 44_500, true, 2_047_500, 2_145_000, 2_242_500)));

    // Mock: no-op — comments / status changes are not persisted in the mock
    public Task AddCommentAsync(
        long    requestId,
        string  text,
        string  commentType,
        string  createdBy,
        long?   parentCommentId,
        string? attachmentPath = null,
        CancellationToken ct = default)
        => Task.CompletedTask;

    public Task<string?> GetStatusAsync(long requestId, CancellationToken ct = default)
        => Task.FromResult<string?>("Draft");   // mock always returns Draft

    public Task UpdateStatusAsync(
        long    requestId,
        string  fromStatus,
        string  toStatus,
        string  actionBy,
        string? remark,
        CancellationToken ct = default)
        => Task.CompletedTask;   // mock: no-op

    public Task<string?> GetPreviousStatusAsync(long requestId, CancellationToken ct = default)
        => Task.FromResult<string?>(null);   // mock: no history

    public Task RejectAndRevertAsync(
        long    requestId,
        string  fromStatus,
        string  revertToStatus,
        string  rejectedStatus,
        string  actionBy,
        string? remark,
        CancellationToken ct = default)
        => Task.CompletedTask;   // mock: no-op

    // Mock: roll-forward not applicable — returns empty list
    public Task<List<RollForwardRowDto>> GetRollForwardForecastAsync(
        long   mapId,
        string projectCode,
        int    fiscalYear,
        CancellationToken ct = default)
        => Task.FromResult(new List<RollForwardRowDto>());

    // Mock: promote is a no-op — returns 0 rows merged
    public Task<int> PromoteToForecastDetailAsync(
        long   requestId,
        string confirmedBy,
        CancellationToken ct = default)
        => Task.FromResult(0);
}
