using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace Lorevault.Infrastructure.Auth;

internal static class AuthExtensions
{
    private static readonly TimeSpan ClockSkew = TimeSpan.FromSeconds(30);

    public static IServiceCollection AddKeycloakAuth(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<KeycloakOptions>()
            .Bind(configuration.GetSection(KeycloakOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer();

        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<KeycloakOptions>>((jwt, keycloakOptions) => ConfigureJwtBearer(jwt, keycloakOptions.Value));

        services.AddAuthorizationBuilder()
            .AddPolicy(AuthPolicies.User, policy => policy.RequireAuthenticatedUser().RequireRole(RealmRoles.User))
            .AddPolicy(AuthPolicies.Admin, policy => policy.RequireAuthenticatedUser().RequireRole(RealmRoles.Admin))
            // Secure by default: every endpoint needs a valid token unless it opts out with AllowAnonymous.
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        return services;
    }

    private static void ConfigureJwtBearer(JwtBearerOptions jwt, KeycloakOptions keycloak)
    {
        jwt.Authority = keycloak.Authority.ToString();
        jwt.Audience = keycloak.Audience;
        jwt.RequireHttpsMetadata = keycloak.RequireHttpsMetadata;
        jwt.MapInboundClaims = false;

        jwt.TokenValidationParameters.ValidIssuer = keycloak.ValidIssuer;
        jwt.TokenValidationParameters.ValidAudience = keycloak.Audience;
        jwt.TokenValidationParameters.NameClaimType = "preferred_username";
        jwt.TokenValidationParameters.RoleClaimType = KeycloakRealmRoles.RoleClaimType;
        jwt.TokenValidationParameters.ClockSkew = ClockSkew;

        jwt.Events = new JwtBearerEvents
        {
            OnTokenValidated = context =>
            {
                if (context.Principal is not null)
                {
                    context.Principal = KeycloakRealmRoles.WithRoleClaims(context.Principal);
                }

                return Task.CompletedTask;
            },
        };
    }
}
