namespace Lorevault.Features.Admin.HangfireDashboard;

internal static partial class HangfireDashboardLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Hangfire dashboard login by {UserName}")]
    public static partial void AdminLogin(ILogger logger, string userName);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Hangfire dashboard login by {UserName} without admin role; access will be denied")]
    public static partial void NonAdminLogin(ILogger logger, string userName);
}
