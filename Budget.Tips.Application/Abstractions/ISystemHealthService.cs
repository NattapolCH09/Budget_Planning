using Budget.Tips.Application.ViewModels.Monitoring;

namespace Budget.Tips.Application.Abstractions;

/// <summary>
/// Composes the Monitoring "System Health" tab:
///   - Oracle round-trip (via <see cref="IMonitoringRepository.PingAsync"/>)
///   - Active Directory reachability (open <c>PrincipalContext</c>)
///   - Background job snapshot (via <see cref="IReportProgressReporter"/>)
///   - Current process metrics (memory / uptime / threads)
///   - App identity (machine name, environment, server time)
/// </summary>
public interface ISystemHealthService
{
    Task<SystemHealthVm> GetAsync(CancellationToken ct = default);
}
