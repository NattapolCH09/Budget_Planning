using Budget.Tips.Application.Abstractions;
using Budget.Tips.Domain.Entities.User;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Budget.Tips.Presentation.Services;

/// <summary>
/// Resolves test-mode state for the current request.
///
/// Production:
///   - Cookie is ignored.
///   - State is derived from <see cref="IUserPermissionService"/> (real DB row).
///   - User not in BUDGET_SMARTREP_USER → least-privilege Drafter with IsActive=true and
///     HasAccess=false, so both the role-based menu gates AND RequireAppAccessMiddleware
///     kick in (redirected to /no-access, all writes blocked).
///
/// Dev / Staging:
///   - Cookie wins (existing test-mode switcher UX) — a switcher-selected role always has
///     HasAccess=true, since the switcher only impersonates real Admin/Drafter/Reviewer roles.
///   - No cookie (or switcher disabled) → tries DB; same LeastPrivilege fallback as
///     Production (HasAccess=false) — set Access:Enforce=false in appsettings.Development.json
///     to keep developers not yet seeded in BUDGET_SMARTREP_USER ungated locally.
///
/// Resolution is async — for sync-property compatibility we cache the result
/// in a scoped field, populated by <see cref="TestModeInitMiddleware"/>.
/// The middleware runs per-request after auth, so by the time any controller /
/// view / handler reads <see cref="Current"/>, <see cref="_cached"/> is set.
/// As a fallback, the getter resolves synchronously from the cookie alone if
/// the middleware was bypassed (e.g. unit tests calling Current directly).
/// </summary>
public sealed class CookieTestModeService : ITestModeService
{
    private const string CookieName = "bt_test_mode";

    private static readonly JsonSerializerOptions _jsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition      = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy        = JsonNamingPolicy.CamelCase
    };

    private readonly IHttpContextAccessor    _accessor;
    private readonly IWebHostEnvironment     _env;
    private readonly ICurrentUserService     _currentUser;
    private readonly IUserPermissionService  _permService;
    private readonly ILogger<CookieTestModeService> _logger;
    private readonly bool _switcherEnabled;

    private TestModeState? _cached;

    public CookieTestModeService(
        IHttpContextAccessor   accessor,
        IWebHostEnvironment    env,
        ICurrentUserService    currentUser,
        IUserPermissionService permService,
        IConfiguration         cfg,
        ILogger<CookieTestModeService> logger)
    {
        _accessor    = accessor;
        _env         = env;
        _currentUser = currentUser;
        _permService = permService;
        _logger      = logger;
        _switcherEnabled = cfg.GetValue<bool>("TestMode:Enabled");
    }

    // ── ITestModeService ─────────────────────────────────────────────────────

    /// <summary>
    /// Returns the cached state populated by <see cref="TestModeInitMiddleware"/>.
    /// Falls back to cookie-only read if the middleware did not run for this
    /// request (unit tests, very early access).
    /// </summary>
    public TestModeState Current => _cached ??= (_switcherEnabled ? ReadFromCookie() : Inactive());

    public bool SwitcherEnabled => _switcherEnabled;

    public void Set(TestRole role, IReadOnlyList<long>? departmentMapIds, string? departmentName,
                    string? impersonatedUser = null)
    {
        IReadOnlyList<long>? mapIds = role == TestRole.Drafter
            ? (departmentMapIds ?? Array.Empty<long>())
            : null;
        long? firstMapId = mapIds is { Count: > 0 } ? mapIds[0] : (long?)null;

        var state = new TestModeState(true, role, firstMapId, departmentName, mapIds, impersonatedUser);
        _cached = state;
        WriteCookie(state);
    }

    public void Clear()
    {
        // Production: cookie is irrelevant — we still recompute from DB next request.
        // Dev/Staging: deleting the cookie restores the "no override" UX.
        _cached = null;
        _accessor.HttpContext?.Response.Cookies.Delete(CookieName);
    }

    public bool CanSeeDashboard  => true;
    public bool CanSeeBudget     => true;
    public bool CanSeeReports    => !Current.IsActive || Current.Role is TestRole.Admin or TestRole.Reviewer;
    public bool CanSeeSettings   => !Current.IsActive || Current.Role is TestRole.Admin or TestRole.Reviewer;
    // Admin only. When test mode is OFF (Dev no-cookie) the Inactive() default sets
    // Role=Admin so devs still see the link locally.
    public bool CanSeeMonitoring => Current.Role == TestRole.Admin;

    // ── Async resolution (called by middleware once per request) ─────────────

    /// <summary>
    /// Resolve and cache the test-mode state for this request. Idempotent —
    /// repeat calls within the same scope are no-ops.
    /// </summary>
    internal async Task EnsureResolvedAsync(CancellationToken ct)
    {
        if (_cached is not null) return;

        if (_env.IsProduction())
        {
            // DB is the source of truth. Cookie is ignored entirely.
            _cached = await TryResolveFromDbAsync(ct)
                      ?? LeastPrivilege();   // no DB row → least privilege
            _logger.LogDebug(
                "EnsureResolvedAsync (Production): role={Role} mapId={MapId}",
                _cached.Role, _cached.DepartmentMapId);
            return;
        }

        // Dev / Staging — honor the test-mode cookie ONLY when the switcher is enabled.
        if (_switcherEnabled)
        {
            var cookieState = ReadFromCookie();
            if (cookieState.IsActive)
            {
                _cached = cookieState;
                return;
            }
        }

        // No cookie (or switcher disabled) — try DB but fall back to LeastPrivilege (not
        // Inactive) on lookup failure, so an unknown user is HasAccess=false consistently
        // across every environment (matches the Production branch above; also makes the
        // no-access gate testable locally by flipping Access:Enforce=true in Dev config).
        _cached = await TryResolveFromDbAsync(ct) ?? LeastPrivilege();
    }

    // ── Private helpers ──────────────────────────────────────────────────────

    private async Task<TestModeState?> TryResolveFromDbAsync(CancellationToken ct)
    {
        try
        {
            var tipUser = await _currentUser.GetCurrentAsync(ct);
            var userName = tipUser?.EmployeeId;

            // TEMPORARY diagnostic (investigation: per-user no-access despite active DB row) —
            // remove once root cause is confirmed. Fires unconditionally (before the null/empty
            // check below) so a failed/empty AD resolution is visible even though it short-circuits.
            _logger.LogInformation(
                "AuthTrace(TryResolveFromDbAsync): tipUser={HasTipUser} EmployeeId='{EmployeeId}'",
                tipUser is not null, userName ?? "(null)");

            if (string.IsNullOrWhiteSpace(userName))
            {
                _logger.LogDebug("TryResolveFromDbAsync: empty userName — null");
                return null;
            }

            var perm = await _permService.GetPermissionAsync(userName, ct);
            if (perm is null)
            {
                _logger.LogDebug(
                    "TryResolveFromDbAsync: no permission for USER_ID={Id}", userName);
                return null;
            }

            var testRole = perm.Role switch
            {
                AppRole.Admin    => TestRole.Admin,
                AppRole.Reviewer => TestRole.Reviewer,
                _                => TestRole.Drafter,
            };
            // Reviewer/Admin have empty AllowedMapIds (no restriction by convention) →
            // DepartmentMapIds = null (unrestricted). Drafters are restricted to exactly
            // their ROLEDEPT-assigned MAP_IDs (possibly empty — no department assigned).
            IReadOnlyList<long>? mapIds = testRole == TestRole.Drafter ? perm.AllowedMapIds : null;
            var firstMapId = mapIds is { Count: > 0 } ? mapIds[0] : (long?)null;

            return new TestModeState(
                IsActive: true,
                Role: testRole,
                DepartmentMapId: firstMapId,
                DepartmentName: null,
                DepartmentMapIds: mapIds);
        }
        catch (Exception ex)
        {
            // Defensive: never let a permission lookup crash the request.
            _logger.LogWarning(ex,
                "TryResolveFromDbAsync: lookup failed — returning null (least privilege)");
            return null;
        }
    }

    private TestModeState ReadFromCookie()
    {
        var ctx = _accessor.HttpContext;
        if (ctx is null) return Inactive();

        var raw = ctx.Request.Cookies[CookieName];
        if (string.IsNullOrWhiteSpace(raw)) return Inactive();

        try
        {
            var dto = JsonSerializer.Deserialize<CookieDto>(raw, _jsonOpts);
            if (dto is null) return Inactive();

            var role = Enum.IsDefined(typeof(TestRole), dto.Role)
                ? (TestRole)dto.Role
                : TestRole.Admin;

            IReadOnlyList<long>? mapIds = role == TestRole.Drafter
                ? (dto.DeptIds is { Length: > 0 }
                       ? (IReadOnlyList<long>)dto.DeptIds
                       : dto.DeptId.HasValue ? new[] { dto.DeptId.Value } : Array.Empty<long>())
                : null;
            var firstId = mapIds is { Count: > 0 } ? mapIds[0] : (long?)null;

            return new TestModeState(true, role, firstId, dto.DeptName, mapIds, dto.User);
        }
        catch
        {
            return Inactive();
        }
    }

    private void WriteCookie(TestModeState state)
    {
        var ctx = _accessor.HttpContext;
        if (ctx is null) return;

        var dto  = new CookieDto
        {
            Role     = (int)state.Role,
            DeptId   = state.DepartmentMapId,
            DeptIds  = state.DepartmentMapIds?.ToArray(),
            DeptName = state.DepartmentName,
            User     = state.ImpersonatedUser
        };
        var json = JsonSerializer.Serialize(dto, _jsonOpts);

        ctx.Response.Cookies.Append(CookieName, json, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Expires  = DateTimeOffset.UtcNow.AddDays(30)
        });
    }

    private static TestModeState Inactive() =>
        new(IsActive: false, Role: TestRole.Admin, DepartmentMapId: null, DepartmentName: null,
            DepartmentMapIds: null);

    /// <summary>
    /// Fallback for a signed-in user not in BUDGET_SMARTREP_USER (or inactive) — used in every
    /// environment (see EnsureResolvedAsync). IsActive=true so role-based menu gates apply;
    /// Role=Drafter so Settings/Reports menus are hidden; HasAccess=false additionally routes
    /// the user to /no-access and blocks every write via RequireAppAccessMiddleware.
    /// </summary>
    private static TestModeState LeastPrivilege() =>
        new(IsActive: true, Role: TestRole.Drafter, DepartmentMapId: null, DepartmentName: null,
            DepartmentMapIds: Array.Empty<long>(), HasAccess: false);

    private sealed class CookieDto
    {
        public int     Role     { get; set; }
        public long?   DeptId   { get; set; }   // compat: first/only dept (old cookies)
        public long[]? DeptIds  { get; set; }   // multi-dept (new; wins over DeptId when present)
        public string? DeptName { get; set; }
        public string? User     { get; set; }   // impersonated user label (null = generic role)
    }
}
