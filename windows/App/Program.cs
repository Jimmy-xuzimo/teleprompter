using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Teleprompter;

internal static class Program
{
    [STAThread]
    public static int Main()
    {
        var application = new App();
        application.InitializeComponent();
        var exitCode = application.Run();

        // WeType 2.1.2.13 can fail fast during native process-detach, after WPF
        // has closed the windows and the application has saved and released its state.
        if (exitCode == 0 && HasAffectedInputMethod())
            TerminateProcess(GetCurrentProcess(), 0);

        return exitCode;
    }

    private static bool HasAffectedInputMethod()
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            return process.Modules.Cast<ProcessModule>().Any(module =>
                string.Equals(module.ModuleName, "wetype_tip.dll", StringComparison.OrdinalIgnoreCase) &&
                module.FileVersionInfo is { FileMajorPart: 2, FileMinorPart: 1, FileBuildPart: 2, FilePrivatePart: 13 });
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException or System.IO.FileNotFoundException)
        {
            return false;
        }
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateProcess(IntPtr process, uint exitCode);
}
