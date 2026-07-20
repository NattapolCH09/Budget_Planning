using MediatR;

namespace Budget.Tips.Application.Queries.Report;

public record GenerateConsolReportQuery(
    string ReportType,
    DateOnly StartDate,
    DateOnly EndDate
) : IRequest<byte[]>;
