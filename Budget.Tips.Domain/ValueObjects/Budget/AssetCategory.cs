namespace Budget.Tips.Domain.ValueObjects.Budget;

/// <summary>
/// The six asset account-code categories surfaced in the Pre Budget modal.
/// Acts as a whitelist for incoming AccountCode values — every Add/Update
/// command must call <see cref="IsValid"/> before touching the database
/// so we never write a code that the rest of the system doesn't recognise.
///
/// Code 10701001 ("โปรแกรมคอมพิวเตอร์") is verified against the production
/// ACCOUNT master (no 10609001 exists), so this whitelist is canonical.
/// </summary>
public static class AssetCategory
{
    public static readonly IReadOnlyList<(string Code, string Name)> All = new[]
    {
        ("10604001", "เครื่องใช้สำนักงาน"),
        ("10605001", "เฟอร์นิเจอร์ และเครื่องตกแต่งสำนักงาน"),
        ("10606001", "เครื่องคอมพิวเตอร์"),
        ("10607001", "ส่วนปรับปรุงตามสัญญาเช่า"),
        ("10608001", "ระบบสัญญาณเครือข่ายและไฟฟ้า"),
        ("10701001", "โปรแกรมคอมพิวเตอร์"),   // verified against ACCOUNT master
    };

    public static bool IsValid(string code) =>
        !string.IsNullOrWhiteSpace(code)
        && All.Any(c => string.Equals(c.Code, code, StringComparison.Ordinal));

    public static string? NameFor(string code) =>
        All.FirstOrDefault(c => c.Code == code).Name;
}
