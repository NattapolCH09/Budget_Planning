using Budget.Tips.Domain.ValueObjects.Budget;

namespace Budget.Tips.Application.Commands.Budget;

/// <summary>
/// Centralised validation for the Add / Update Pre Budget commands. Both
/// handlers call <see cref="Validate"/> before touching the repository so
/// the rules live in one place — the table has check constraints for the
/// same bounds, but we want early friendly errors (Thai-language messages)
/// instead of generic Oracle constraint violations on the client.
/// </summary>
internal static class PreBudgetValidator
{
    public const int MaxAssetNameLength = 200;
    public const int MinDurationYears   = 3;
    /// <summary>
    /// Bumped 7 → 10 to cover the full official asset depreciation schedule (IS = 10, SW = 3-10,
    /// etc.). DBA must relax CK_BSREP_PRE_BUDGET_DURATION from IN (3,4,5,6,7) to BETWEEN 3 AND 10
    /// so the DB doesn't reject the newly-allowed values.
    /// </summary>
    public const int MaxDurationYears   = 10;
    /// <summary>
    /// Start-date window: the request's filing year (Y0 = FY - 1 = 2026) up to FY + 2 (= 2029).
    /// Months 1-6 in Y0 are the "closed period" — those have already passed by the time the
    /// request is filed (a Pre Budget row dated Y0-Jun or earlier would land in actuals that have
    /// already been reconciled), so a Pre Budget row can only target Jul-Dec of Y0 or any month
    /// in Y0+1..FY+2.
    /// <code>
    ///   Y0 (2026):       Jul ─── Dec     ✓ allowed
    ///                    Jan ─── Jun     ✗ rejected (closed period)
    ///   FY  (2027):      Jan ─── Dec     ✓ allowed
    ///   FY+1 (2028):     Jan ─── Dec     ✓ allowed
    ///   FY+2 (2029):     Jan ─── Dec     ✓ allowed
    ///   Anything else                    ✗ rejected
    /// </code>
    /// Bumped 2027 → 2026 so the year-bounds check accepts dates in Y0; the dedicated month check
    /// below (<see cref="MinStartMonthY0"/>) handles the closed-period rejection inside Y0.
    /// </summary>
    public const int MinFiscalYear      = 2026;
    /// <summary>End of the allowed Pre Budget start-date window (FY + 2). See <see cref="MinFiscalYear"/>.</summary>
    public const int MaxFiscalYear      = 2029;
    /// <summary>Months 1-6 in Y0 (the filing year) are the closed period — see <see cref="MinFiscalYear"/>.</summary>
    public const int MinStartMonthY0    = 7;

    public static void Validate(
        string   assetName,
        string   accountCode,
        DateTime startDate,
        int      durationYears,
        decimal  amount)
    {
        if (string.IsNullOrWhiteSpace(assetName))
            throw new ArgumentException("กรุณากรอกชื่อ Asset", nameof(assetName));
        if (assetName.Trim().Length > MaxAssetNameLength)
            throw new ArgumentException($"ชื่อ Asset ยาวเกิน {MaxAssetNameLength} ตัวอักษร", nameof(assetName));

        if (!AssetCategory.IsValid(accountCode))
            throw new ArgumentException(
                $"หมวด '{accountCode}' ไม่อยู่ในรายการที่อนุญาต", nameof(accountCode));

        if (durationYears < MinDurationYears || durationYears > MaxDurationYears)
            throw new ArgumentException(
                $"ระยะเวลาต้องอยู่ระหว่าง {MinDurationYears}-{MaxDurationYears} ปี",
                nameof(durationYears));

        if (amount <= 0m)
            throw new ArgumentException("จำนวนเงินต้องมากกว่า 0", nameof(amount));

        if (startDate.Year < MinFiscalYear || startDate.Year > MaxFiscalYear)
            throw new ArgumentException(
                $"วันเริ่มต้องอยู่ในช่วงปี {MinFiscalYear}-{MaxFiscalYear}",
                nameof(startDate));

        if (startDate.Year == MinFiscalYear && startDate.Month < MinStartMonthY0)
            throw new ArgumentException(
                $"วันเริ่มในปี {MinFiscalYear} ต้องเป็นเดือน {MinStartMonthY0} ขึ้นไป " +
                "(เดือน 1-6 ปิดงวดแล้ว)",
                nameof(startDate));
    }
}
