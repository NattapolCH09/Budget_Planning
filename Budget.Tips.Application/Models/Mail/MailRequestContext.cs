namespace Budget.Tips.Application.Models.Mail;

/// <summary>Everything BudgetMailNotifier needs to render a template for one request.</summary>
public sealed record MailRequestContext(
    long    RequestId,
    string  RequestCode,
    long    MapId,
    string  DepartmentName,
    string  BudgetType,
    string? ProjectCode,
    string? ProjectName,
    int     FiscalYear,
    decimal TotalAmount,
    string  CreatedBy,
    string  DetailKey);
