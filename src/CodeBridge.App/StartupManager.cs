using Microsoft.Win32;

namespace CodeBridge.App;

internal static class StartupManager
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "CodeBridge";

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: false);
            return key?.GetValue(ValueName) is string value && value.Length > 0;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Log.Warn("读取开机启动设置失败：" + ex.GetType().Name);
            return false;
        }
    }

    public static bool Set(bool enabled, out string? error)
    {
        error = null;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true)
                            ?? Registry.CurrentUser.CreateSubKey(RunKey);
            if (key is null)
            {
                error = "无法打开启动项注册表";
                return false;
            }

            if (enabled)
            {
                var command = $"\"{AppPaths.ExePath}\" --minimized";
                key.SetValue(ValueName, command, RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }

            Log.Info(enabled ? "已开启开机自动启动" : "已关闭开机自动启动");
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            error = ex.Message;
            Log.Warn("写入开机启动设置失败：" + ex.GetType().Name);
            return false;
        }
    }
}
