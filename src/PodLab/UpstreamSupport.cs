namespace WPods.Core;

// Only the constants and diagnostics needed by the linked WPods core. Do not start
// WPods' background file logger, audio workers, or power-throttling overrides.
internal static class Native
{
    public const int ErrorSuccess = 0;
}

internal static class Log
{
    public static void Info(string category, string message) => System.Diagnostics.Trace.WriteLine(message, category);
    public static void Warn(string category, string message) => System.Diagnostics.Trace.WriteLine(message, category);
}
