namespace Budget.Tips.Presentation.Models;

public class TIPModel
{
    public bool LoginStatus { get; set; }
    public string? EmployeeId { get; set; }
    public string? EmployeeName { get; set; }
    public string? EmployeePosition { get; set; }
    public string? EmployeeDepartment { get; set; }
    public bool IsDebug { get; set; }
    public List<string> Result { get; set; } = new();
    public string? ErrorMsg { get; set; }
    public string? SuccessMsg { get; set; }
    public decimal BudgetPermission { get; set; }
}
