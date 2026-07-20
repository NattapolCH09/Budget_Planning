namespace Budget.Tips.Presentation.Models;

public sealed record MenuItem(
    string  Title,
    string  Path,
    string? Icon            = null,
    bool    Visible         = true,
    string? Section         = null,
    bool    HasDividerAfter = false,
    /// <summary>
    /// Optional test-mode visibility gate.
    /// Values: <c>"reports"</c>, <c>"settings"</c>, or <c>null</c> (always visible).
    /// Evaluated by <see cref="Budget.Tips.Presentation.ViewComponents.SidebarViewComponent"/>
    /// against <see cref="Budget.Tips.Application.Abstractions.ITestModeService"/>.
    /// </summary>
    string? VisibilityGroup = null
);