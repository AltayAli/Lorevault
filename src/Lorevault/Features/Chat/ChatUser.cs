using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Lorevault.Features.Chat;

/// <summary>The caller's identity as chat data is scoped: the Keycloak <c>sub</c> claim.</summary>
internal static class ChatUser
{
    public static string? OwnerSub(ClaimsPrincipal user) =>
        user.FindFirstValue("sub") is { Length: > 0 } sub ? sub : null;

    /// <summary>An authenticated token without <c>sub</c> is a server/realm misconfiguration, not a client error.</summary>
    public static ProblemHttpResult MissingSub() => TypedResults.Problem(
        title: "Token is missing required identity claims.",
        statusCode: StatusCodes.Status500InternalServerError);
}
