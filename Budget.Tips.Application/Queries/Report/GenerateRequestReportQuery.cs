using System.Text;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Domain.Helpers;
using MediatR;

namespace Budget.Tips.Application.Queries.Report;

/// <summary>Generate the per-request Budget Excel workbook for the Detail-page request GUID.</summary>
public sealed record GenerateRequestReportQuery(Guid Id) : IRequest<RequestReportResult>;

/// <summary>The generated workbook bytes + the (sanitized) download filename.</summary>
public sealed record RequestReportResult(byte[] Bytes, string FileName);

public sealed class GenerateRequestReportQueryHandler
    : IRequestHandler<GenerateRequestReportQuery, RequestReportResult>
{
    private readonly IRequestReportDataSource     _source;
    private readonly IRequestReportExcelGenerator _excel;

    public GenerateRequestReportQueryHandler(
        IRequestReportDataSource source, IRequestReportExcelGenerator excel)
    {
        _source = source;
        _excel  = excel;
    }

    public async Task<RequestReportResult> Handle(GenerateRequestReportQuery q, CancellationToken ct)
    {
        var requestId = BudgetIdEncoder.ToRequestId(q.Id);

        var data = await _source.LoadAsync(requestId, ct)
            ?? throw new InvalidOperationException($"Budget request {requestId} not found.");

        var bytes    = _excel.Generate(data);
        var fileName = BuildFileName(data);
        return new RequestReportResult(bytes, fileName);
    }

    /// <summary>
    /// BAU: BAU-{DeptName}.xlsx. Project: Project-{ProjectCode}-{ProjectName}_{DeptName}.xlsx
    /// (drop -{ProjectName} if blank).
    /// </summary>
    private static string BuildFileName(Models.Report.RequestReportData d)
    {
        string raw;
        if (string.Equals(d.BudgetType, "Project", StringComparison.OrdinalIgnoreCase))
        {
            var proj = string.IsNullOrWhiteSpace(d.ProjectName)
                ? d.ProjectCode
                : $"{d.ProjectCode}-{d.ProjectName}";
            raw = $"Project-{proj}_{d.DeptName}";
        }
        else
        {
            raw = $"BAU-{d.DeptName}";
        }
        return Sanitize(raw) + ".xlsx";
    }

    private static string Sanitize(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
            sb.Append(ch is '\\' or '/' or ':' or '*' or '?' or '"' or '<' or '>' or '|' ? '_' : ch);
        return sb.ToString().Trim();
    }
}
