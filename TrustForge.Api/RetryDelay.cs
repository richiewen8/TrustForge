namespace TrustForge.Api;

internal static class RetryDelay
{
    public static TimeSpan ForAttempt(int attemptCount)
    {
        int exponent = Math.Clamp(attemptCount, 1, 8);
        return TimeSpan.FromSeconds(Math.Min(300, Math.Pow(2, exponent)));
    }
}
