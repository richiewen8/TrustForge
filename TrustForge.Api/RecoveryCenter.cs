using System.Security.Claims;
using System.Text.Json;

namespace TrustForge.Api;

// Only empty, fixed-name signals cross the privilege boundary. No restore endpoint.
internal static class RecoveryCenter
{
    private const string Queue = "/run/trustforge-dr/queue";
    private const string State = "/var/lib/trustforge-dr/status.json";
    private static readonly object Gate = new();
    private static readonly string[] Actions = ["backup", "nas", "verify", "check-nas", "disable", "sync", "probe",
        .. Enumerable.Range(0, 24).Select(h => $"daily-{h:00}")];

    private static string? Pending() => Actions.FirstOrDefault(a => File.Exists(Path.Combine(Queue, a)));

    internal static IResult Status()
    {
        var available = OperatingSystem.IsLinux() && Directory.Exists(Queue);
        return Results.Ok(new { available, pending = available ? Pending() : null,
            state = available && File.Exists(State) ? JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(State)) : (JsonElement?)null });
    }

    internal static IResult Submit(string action, ClaimsPrincipal user, ILoggerFactory logs)
    {
        if (!Actions.Contains(action)) return Results.BadRequest(new { error = "不支持该操作" });
        if (!OperatingSystem.IsLinux() || !Directory.Exists(Queue))
            return Results.Problem("未安装恢复工具", statusCode: 503);
        lock (Gate)
        {
            if (Pending() != null) return Results.Conflict(new { error = "已有操作等待执行" });
            using var marker = File.Open(Path.Combine(Queue, action), FileMode.CreateNew, FileAccess.Write);
            logs.CreateLogger("RecoveryCenter").LogInformation("Recovery request {Action} from {Subject}",
                action, user.FindFirst("sub")?.Value ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value);
        }
        return Results.Accepted(value: new { action });
    }
}
