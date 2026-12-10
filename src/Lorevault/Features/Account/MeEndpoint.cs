using System.Security.Claims;
using Lorevault.Infrastructure.Auth;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Lorevault.Features.Account;

internal sealed record MeResponse(string UserId, string UserName, string? Email, IReadOnlyList<string> Roles);

internal static class MeEndpoint
{
    public static IEndpointRouteBuilder MapAccountEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/me", Handle)
            .RequireAuthorization(AuthPolicies.User)
            .WithName("GetCurrentUser")
            .WithTags("Account");
        return endpoints;
    }

    /// <summary>
    /// A validated token without <c>sub</c>/<c>preferred_username</c> is a server-side Keycloak mapper
    /// misconfiguration (not a client error): fail with 500 instead of handing out an empty id that
    /// could later key per-user data.
    /// </summary>
    internal static Results<Ok<MeResponse>, ProblemHttpResult> Handle(ClaimsPrincipal user)
    {
        var userId = user.FindFirstValue("sub");
        var userName = user.Identity?.Name;
        if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(userName))
        {
            return TypedResults.Problem(
                title: "Token is missing required identity claims.",
                statusCode: StatusCodes.Status500InternalServerError);
        }

        return TypedResults.Ok(new MeResponse(userId, userName, user.FindFirstValue("email"), KeycloakRealmRoles.Extract(user)));
    }
}
