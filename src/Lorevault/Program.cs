using Lorevault.Features.Account;
using Lorevault.Features.Chat;
using Lorevault.Features.Admin.HangfireDashboard;
using Lorevault.Features.Ingestion;
using Lorevault.Infrastructure;
using Lorevault.Infrastructure.Health;
using Lorevault.Infrastructure.Logging;
using Lorevault.Infrastructure.Web;

var builder = WebApplication.CreateBuilder(args);

builder.AddLorevaultLogging();
builder.Services.AddLorevaultInfrastructure(builder.Configuration);
builder.Services.AddHangfireDashboardAuth(builder.Configuration);
builder.Services.AddIngestion(builder.Configuration);
builder.Services.AddChat(builder.Configuration);
builder.Services.AddOpenApi();

var app = builder.Build();

app.UseLorevaultRequestLogging();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseCors(WebClientCors.PolicyName);
app.UseAuthentication();
app.UseAuthorization();
// After auth: the chat limiter partitions by the caller's sub.
app.UseRateLimiter();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
}

app.MapLorevaultHealthChecks();
app.MapAccountEndpoints();
app.MapChatEndpoints();
app.MapHangfireDashboardEndpoints();

await app.RunAsync();
