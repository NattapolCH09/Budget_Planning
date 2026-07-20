namespace Budget.Tips.Application.Exceptions;

/// <summary>
/// Thrown by <c>OracleBudgetRequestRepository.CreateAsync</c> when an active budget request
/// (STATUS NOT IN ('Cancelled')) already exists for the same
/// (MAP_ID, FISCAL_YEAR, BUDGET_TYPE, PROJECT_CODE) combination.
/// Callers should return HTTP 409 Conflict and redirect the user to the existing request.
/// </summary>
public sealed class DuplicateRequestException : InvalidOperationException
{
    public long   ExistingRequestId   { get; }
    public string ExistingRequestGuid { get; }
    public string ExistingStatus      { get; }

    public DuplicateRequestException(
        long   existingRequestId,
        string existingRequestGuid,
        string existingStatus,
        string budgetType)
        : base($"มีคำขอ {budgetType} ของแผนก/ปีงบ/โปรเจคนี้อยู่แล้ว " +
               $"(Request #{existingRequestId}) — กรุณาแก้ไขรายการเดิม")
    {
        ExistingRequestId   = existingRequestId;
        ExistingRequestGuid = existingRequestGuid;
        ExistingStatus      = existingStatus;
    }
}
