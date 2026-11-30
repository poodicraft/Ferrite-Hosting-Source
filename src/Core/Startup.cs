using Microsoft.Win32;

namespace McHost;

/// <summary>"Start with Windows": a per-user Run entry that starts the app hidden in the tray.</summary>
public static class Startup
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ValueName = "MinecraftServerHosting";

    public static void Set(bool on)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey, true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
            if (on)
            {
                string exe = Environment.ProcessPath;
                string args = QuickButtonHost.RootArg(exe);
                k.SetValue(ValueName, $"\"{exe}\" --tray{args}");
            }
            else k.DeleteValue(ValueName, false);
            SettingsStore.Update(s => s.StartWithWindows = on);
        }
        catch (Exception ex) { throw new UserException("Could not change the Windows startup setting: " + ex.Message); }
    }
}
