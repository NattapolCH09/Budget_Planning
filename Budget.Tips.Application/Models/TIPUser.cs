namespace Budget.Tips.Application.Models;

public sealed class TIPUser
{
    /// <summary>SamAccountName.</summary>
    public string EmployeeId { get; init; } = string.Empty;
    public string EmployeeName { get; init; } = "N/A";
    /// <summary>Admin/User/IT/MKT/...</summary>
    public string Position { get; init; } = "NoPermit";
    /// <summary>จาก DN</summary>
    public string Department { get; init; } = "N/A";
}
