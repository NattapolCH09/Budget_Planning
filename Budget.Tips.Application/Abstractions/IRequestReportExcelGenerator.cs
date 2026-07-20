using Budget.Tips.Application.Models.Report;

namespace Budget.Tips.Application.Abstractions;

/// <summary>
/// Builds the per-request Budget Excel workbook (3 sheets: main grid + brain + asset),
/// from scratch, visually/structurally identical to the reference templates. Separate from
/// the aggregate Consol report generators.
/// </summary>
public interface IRequestReportExcelGenerator
{
    byte[] Generate(RequestReportData data);
}
