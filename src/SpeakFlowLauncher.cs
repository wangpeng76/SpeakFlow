using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

namespace SpeakFlowLauncher
{
    internal static class Program
    {
        private const string AppName = "SpeakFlow";

        [STAThread]
        private static void Main(string[] args)
        {
            string appDir = AppDomain.CurrentDomain.BaseDirectory;
            string scriptPath = Path.Combine(appDir, "Start-SpeakFlow.ps1");
            if (!File.Exists(scriptPath))
            {
                string sourceLayoutPath = Path.Combine(appDir, "src", "Start-SpeakFlow.ps1");
                if (File.Exists(sourceLayoutPath))
                {
                    scriptPath = sourceLayoutPath;
                }
            }

            if (!File.Exists(scriptPath))
            {
                string legacyScriptPath = Path.Combine(appDir, "Start-CodexReadAloud.ps1");
                string legacySourceLayoutPath = Path.Combine(appDir, "src", "Start-CodexReadAloud.ps1");
                if (File.Exists(legacyScriptPath))
                {
                    scriptPath = legacyScriptPath;
                }
                else if (File.Exists(legacySourceLayoutPath))
                {
                    scriptPath = legacySourceLayoutPath;
                }
            }

            if (!File.Exists(scriptPath))
            {
                MessageBox.Show(
                    "Cannot find the main script: " + scriptPath + "\r\nPlease make sure the launcher and Start-SpeakFlow.ps1 are in the same folder, or the source layout contains src\\Start-SpeakFlow.ps1.",
                    AppName,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return;
            }

            bool startMinimized = false;
            foreach (string arg in args)
            {
                if (string.Equals(arg, "--minimized", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(arg, "-StartMinimized", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(arg, "/StartMinimized", StringComparison.OrdinalIgnoreCase))
                {
                    startMinimized = true;
                }
            }

            string powershell = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                "System32",
                "WindowsPowerShell",
                "v1.0",
                "powershell.exe");

            string arguments =
                "-NoProfile -ExecutionPolicy Bypass -STA -WindowStyle Hidden -File \"" +
                scriptPath.Replace("\"", "\\\"") +
                "\"";

            if (startMinimized)
            {
                arguments += " -StartMinimized";
            }

            try
            {
                ProcessStartInfo startInfo = new ProcessStartInfo
                {
                    FileName = powershell,
                    Arguments = arguments,
                    WorkingDirectory = appDir,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };

                Process.Start(startInfo);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Startup failed: " + ex.Message,
                    AppName,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }
    }
}
