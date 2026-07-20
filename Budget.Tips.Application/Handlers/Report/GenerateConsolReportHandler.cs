using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Queries.Report;
using MediatR;

namespace Budget.Tips.Application.Handlers.Report;

public sealed class GenerateConsolReportHandler
    : IRequestHandler<GenerateConsolReportQuery, byte[]>
{
    private readonly IConsolBauReportRepository     _bauRepo;
    private readonly IConsolProjectReportRepository _projectRepo;

    public GenerateConsolReportHandler(
        IConsolBauReportRepository     bauRepo,
        IConsolProjectReportRepository projectRepo)
    {
        _bauRepo     = bauRepo;
        _projectRepo = projectRepo;
    }

    public Task<byte[]> Handle(GenerateConsolReportQuery request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.ReportType))
            throw new ApplicationException("Report type is required.");

        if (request.StartDate > request.EndDate)
            throw new ApplicationException("Start date must be on or before end date.");

        return request.ReportType switch
        {
            "Consol-BAU"     => _bauRepo.GetReportAsync(request.StartDate, request.EndDate, ct),
            "Consol-Project" => _projectRepo.GetReportAsync(request.StartDate, request.EndDate, ct),
            _                => throw new ApplicationException($"Unknown report type: {request.ReportType}")
        };
    }
}
