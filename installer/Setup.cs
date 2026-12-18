using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows.Forms;
using VehicleRegister;

internal static class Setup
{
    private const string AppName = "Vehicle Register";
    private const string ProgramName = "VehicleRegister.exe";
    private const string ShortcutName = "Vehicle Register.lnk";

    [STAThread]
    private static int Main(string[] arguments)
    {
        var previousIndex = Array.IndexOf(arguments, "--wait-for-exit");
        int previousId = 0;
        if (previousIndex >= 0 && previousIndex + 1 < arguments.Length)
            int.TryParse(arguments[previousIndex + 1], out previousId);
        if (Array.IndexOf(arguments, "--install-only") >= 0)
        {
            try
            {
                Install();
                return 0;
            }
            catch
            {
                return 1;
            }
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using (var window = new Form
        {
            Text = AppName + " Setup",
            StartPosition = FormStartPosition.CenterScreen,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            ClientSize = new Size(350, 108),
            MaximizeBox = false,
            MinimizeBox = false,
            ControlBox = false
        })
        {
            var label = new Label { Text = "Installing Vehicle Register…", Left = 20, Top = 18, AutoSize = true };
            var progress = new ProgressBar { Left = 21, Top = 53, Width = 308, Style = ProgressBarStyle.Marquee };
            window.Controls.AddRange(new Control[] { label, progress });
            var exitCode = 0;
            window.Shown += async (_, __) =>
            {
                try
                {
                    var executable = await Task.Run((Func<string>)(() =>
                    {
                        WaitForPrevious(previousId);
                        return Install();
                    }));
                    Process.Start(new ProcessStartInfo(executable) { WorkingDirectory = Path.GetDirectoryName(executable) });
                }
                catch (Exception error)
                {
                    exitCode = 1;
                    MessageBox.Show(window, error.Message, window.Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                window.Close();
            };
            Application.Run(window);
            return exitCode;
        }
    }

    private static void WaitForPrevious(int processId)
    {
        if (processId <= 0)
            return;
        try
        {
            using (var previous = Process.GetProcessById(processId))
            {
                if (previous.ProcessName == "VehicleRegister" && !previous.WaitForExit(30000))
                    throw new IOException("Close Vehicle Register before installing the update.");
            }
        }
        catch (ArgumentException) { }
    }

    private static string Install()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName);
        Directory.CreateDirectory(root);
        using (var payload = Assembly.GetExecutingAssembly().GetManifestResourceStream("VehicleRegister.zip"))
        using (var hash = SHA256.Create())
        {
            var fingerprint = BitConverter.ToString(hash.ComputeHash(payload), 0, 8).Replace("-", "").ToLowerInvariant();
            var install = Path.Combine(root, "app-" + fingerprint);
            var executable = Path.Combine(install, ProgramName);
            if (!File.Exists(executable))
            {
                var stage = Path.Combine(root, "stage-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(stage);
                try
                {
                    payload.Position = 0;
                    using (var archive = new ZipArchive(payload, ZipArchiveMode.Read, true))
                        archive.ExtractToDirectory(stage);
                    Directory.Move(stage, install);
                }
                finally
                {
                    RemoveTemporaryFolder(stage);
                }
            }
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            StartupRegistration.CreateShortcut(Path.Combine(desktop, ShortcutName), executable);
            StartupRegistration.ConfigureForInstall(executable);
            return executable;
        }
    }

    private static void RemoveTemporaryFolder(string folder)
    {
        if (!Directory.Exists(folder)) return;
        try { Directory.Delete(folder, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
