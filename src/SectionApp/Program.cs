using Avalonia;
using System.Reflection;

namespace SectionApp;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
#if !SVERKA_UNRESTRICTED_TEST
        string? marker = typeof(Program).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .SingleOrDefault(a => a.Key == "StartupMarker")?.Value;
        // Outside the corporate network the program does not start, silently.
        if (!CanStart(marker)) return 1;
#endif
        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            try
            {
                string logPath = Path.Combine(Path.GetTempPath(), "sverka-crash.log");
                File.WriteAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}]\n{ex}\n");
            }
            catch { }
            return 1;
        }
    }

    internal static bool CanStart(string? marker)
        => CanStart(marker, OperatingSystem.IsWindows(), File.Exists);

    internal static bool CanStart(string? marker, bool isWindows, Func<string, bool> fileExists)
    {
        if (!isWindows || string.IsNullOrWhiteSpace(marker)) return false;
        if (!marker.StartsWith(@"\\", StringComparison.Ordinal) || marker.StartsWith(@"\\?\", StringComparison.Ordinal)
            || marker.StartsWith(@"\\.\", StringComparison.Ordinal)) return false;
        var parts = marker[2..].Split('\\');
        return parts.Length >= 3 && parts.All(p => p.Length > 0 && p != "." && p != "..") && fileExists(marker);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
