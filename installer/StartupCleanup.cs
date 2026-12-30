using Microsoft.Win32;
using System;
using System.IO;

// MSI commit action, run as the installing user. Never launch the application
// or open any of its user data during an uninstall.
internal static class StartupCleanup
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length != 2 || !Path.IsPathRooted(args[0]) ||
            !String.Equals(Path.GetFileName(args[0]), "DefuSnap.exe", StringComparison.OrdinalIgnoreCase)) return 1;
        string name = args[1];
        if (name != "DefuSnap" && name != "DefuSnapPreview210" && name != "DefuSnapPreview230" && name != "DefuSnapPreview250" && name != "DefuSnapPreview260" && name != "DefuSnapPreview270" &&
            !name.StartsWith("DFLab_", StringComparison.Ordinal)) return 1;
        try
        {
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
            {
                if (key == null) return 0;
                string command = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                if (String.Equals(command, "\"" + args[0] + "\" --tray", StringComparison.OrdinalIgnoreCase))
                    key.DeleteValue(name, false);
            }
            return 0;
        }
        catch (UnauthorizedAccessException) { return 1; }
        catch (System.Security.SecurityException) { return 1; }
        catch (IOException) { return 1; }
    }
}
