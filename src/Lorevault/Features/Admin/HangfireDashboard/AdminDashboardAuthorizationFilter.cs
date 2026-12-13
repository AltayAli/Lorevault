using Hangfire.Dashboard;
using Lorevault.Infrastructure.Auth;
using Microsoft.AspNetCore.Authentication;

namespace Lorevault.Features.Admin.HangfireDashboard;

/// <summary>
/// Second gate behind the endpoint policy: the dashboard cookie itself must hold an authenticated
/// principal with realm role <c>admin</c>. Authenticating the cookie scheme here (instead of trusting
/// <c>HttpContext.User</c>) means a bearer token can never open the dashboard, even if the endpoint
/// policy were removed. Hangfire answers a denial with 401/403, never with the page.
/// </summary>
internal sealed class AdminDashboardAuthorizationFilter : IDashboardAsyncAuthorizationFilter
{
    public async Task<bool> AuthorizeAsync(DashboardContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var result = await context.GetHttpContext().AuthenticateAsync(HangfireDashboardEndpoints.CookieScheme);
        return result.Succeeded
            && result.Principal.Identity?.IsAuthenticated == true
            && result.Principal.IsInRole(RealmRoles.Admin);
    }
}
