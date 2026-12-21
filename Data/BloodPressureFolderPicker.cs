using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace MedicalManager.Data;

internal static class BloodPressureFolderPicker
{
    public static Task<string?> PickAsync()
    {
        var done = new TaskCompletionSource<string?>();
        var thread = new Thread(() =>
        {
            try
            {
                done.SetResult(OperatingSystem.IsWindows() ? PickWindowsFolder() : null);
            }
            catch (Exception ex)
            {
                done.SetException(ex);
            }
        });
        if (OperatingSystem.IsWindows())
            thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        return done.Task;
    }

    [SupportedOSPlatform("windows")]
    private static string? PickWindowsFolder()
    {
        var shellType = Type.GetTypeFromProgID("Shell.Application");
        if (shellType is null)
            return null;

        dynamic? shell = Activator.CreateInstance(shellType);
        if (shell is null)
            return null;

        const int options = 0x0001 | 0x0010 | 0x0040; // filesystem folders, show edit box, new dialog
        dynamic? folder = shell.BrowseForFolder(0, "Select the folder of blood pressure readings", options, 0);
        if (folder is null)
            return null;

        try
        {
            string? path = folder.Self?.Path;
            return string.IsNullOrWhiteSpace(path) ? null : path;
        }
        finally
        {
            if (Marshal.IsComObject(folder))
                Marshal.ReleaseComObject(folder);
            if (Marshal.IsComObject(shell))
                Marshal.ReleaseComObject(shell);
        }
    }
}
