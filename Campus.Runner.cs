using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;

internal static class CampusRunner {
    [STAThread]
    private static int Main(string[] args) {
        try {
            if (args.Length > 1 || (args.Length == 1 && args[0] != "--probe-only")) return 64;
            string directory = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            string script = Path.Combine(directory, "Campus.AutoLogin.ps1");
            if (!File.Exists(script)) return 2;
            string powershell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
            string arguments = "-NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -File \"" + script + "\"";
            if (args.Length == 1) arguments += " -ProbeOnly";
            ProcessStartInfo start = new ProcessStartInfo(powershell, arguments);
            start.UseShellExecute = false;
            start.CreateNoWindow = true;
            start.WindowStyle = ProcessWindowStyle.Hidden;
            start.WorkingDirectory = directory;
            start.RedirectStandardOutput = true;
            start.RedirectStandardError = true;
            using (Process process = Process.Start(start)) {
                Task<string> output = process.StandardOutput.ReadToEndAsync();
                Task<string> errors = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(55000)) {
                    process.Kill();
                    process.WaitForExit();
                    return 124;
                }
                // Drain output without displaying a window or logging credentials.
                Task.WaitAll(output, errors);
                return process.ExitCode;
            }
        } catch { return 2; }
    }
}
