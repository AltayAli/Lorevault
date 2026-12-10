using System.Security.Claims;
using Lorevault.Features.Account;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Lorevault.Tests.Unit;

public sealed class MeEndpointTests
{
    [Theory]
    [InlineData(null, "alice")]
    [InlineData("sub-1", null)]
    public void Handle_fails_with_500_when_identity_claims_are_missing(string? sub, string? userName)
    {
        var claims = new List<Claim>();
        if (sub is not null)
        {
            claims.Add(new Claim("sub", sub));
        }

        if (userName is not null)
        {
            claims.Add(new Claim("preferred_username", userName));
        }

        var user = new ClaimsPrincipal(new ClaimsIdentity(claims, "jwt", "preferred_username", ClaimTypes.Role));

        var result = MeEndpoint.Handle(user);

        result.Result.Should().BeOfType<ProblemHttpResult>().Which.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);
    }
}
