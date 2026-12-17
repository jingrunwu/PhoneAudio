using Microsoft.Win32;

namespace Linked;

/// <summary>
/// Manages the current-user Windows sign-in startup entry. The registry value is the
/// source of truth, so running verification instances from temporary data directories
/// does not create or change startup state unless the checkbox is explicitly toggled.
/// </summary>
internal static class StartupRegistration
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "PhoneAudio";

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(ValueName) is string value && !string.IsNullOrWhiteSpace(value);
        }
        catch
        {
            return false;
        }
    }

    public static bool TrySet(bool enabled, out string error)
    {
        error = null;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (key == null)
            {
                error = "无法打开当前用户的启动项注册表键。";
                return false;
            }

            if (enabled)
            {
                key.SetValue(ValueName, "\"" + Application.ExecutablePath + "\"", RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}
