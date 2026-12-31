using System.Text;

namespace CodeBridge.App;

/// <summary>Small local log. Callers must never pass message bodies, codes or tokens.</summary>
internal static class Log
{
    private static readonly object Sync = new();
    private const long MaxBytes = 1024 * 1024;

    public static void Info(string message) => Write("INFO", message);

    public static void Warn(string message) => Write("WARN", message);

    public static void Error(string message, Exception? exception = null)
    {
        var text = exception is null
            ? message
            : message + " | " + exception.GetType().Name + ": " + exception.Message;
        Write("ERROR", text);
    }

    private static void Write(string level, string message)
    {
        try
        {
            lock (Sync)
            {
                Directory.CreateDirectory(AppPaths.DataDirectory);
                var file = new FileInfo(AppPaths.LogPath);
                if (file.Exists && file.Length > MaxBytes)
                {
                    var old = Path.Combine(AppPaths.DataDirectory, "bridge.old.log");
                    File.Move(AppPaths.LogPath, old, overwrite: true);
                }

                var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {level} {message}{Environment.NewLine}";
                File.AppendAllText(AppPaths.LogPath, line, Encoding.UTF8);
            }
        }
        catch (Exception)
        {
            // Logging must never take the app down.
        }
    }
}
