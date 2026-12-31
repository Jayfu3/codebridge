using System.Security.Cryptography;
using System.Text;

namespace CodeBridge.App;

internal static class AppPaths
{
    static AppPaths()
    {
        var overrideDir = Environment.GetEnvironmentVariable("CODEBRIDGE_DATA_DIR");
        DataDirectory = string.IsNullOrWhiteSpace(overrideDir)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CodeBridge")
            : Path.GetFullPath(overrideDir);

        Directory.CreateDirectory(DataDirectory);

        var normalized = DataDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .ToLowerInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        InstanceId = Convert.ToHexString(hash, 0, 6).ToLowerInvariant();
    }

    public static string DataDirectory { get; }

    /// <summary>Short suffix that lets test instances coexist with the real one.</summary>
    public static string InstanceId { get; }

    public static string ConfigPath => Path.Combine(DataDirectory, "config.json");

    public static string LogPath => Path.Combine(DataDirectory, "bridge.log");

    public static string GuidePath => Path.Combine(DataDirectory, "使用教程.html");

    public static string MutexName => $@"Local\CodeBridge-{InstanceId}";

    public static string ShowEventName => $@"Local\CodeBridge-Show-{InstanceId}";

    public static string ExePath => Environment.ProcessPath ?? Application.ExecutablePath;
}
