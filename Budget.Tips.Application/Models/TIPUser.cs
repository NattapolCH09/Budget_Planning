namespace Budget.Tips.Application.Models;

public sealed class TIPUser
{
    public string EmployeeId { get; init; } = string.Empty;   // SamAccountName
    public string EmployeeName { get; init; } = "N/A";
    public string Position { get; init; } = "NoPermit";       // Admin/User/IT/MKT/...
    public string Department { get; init; } = "N/A";          // จาก DN
}
