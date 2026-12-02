using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;

internal static class Installer
{
    private const string Executable = "Agentic Studio.exe";
    private const string Launcher = "agenticPower.exe";

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--extract-for-test")
        {
            Extract(args[1]);
            return 0;
        }
        if (args.Length == 4 && args[0] == "--apply-update-for-test")
        {
            try
            {
                using (var payload = File.OpenRead(args[2]))
                    DesktopUpdate.Apply(args[1], payload, Int64.Parse(args[3]));
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
        }

        string programs = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");
        string destination = Path.Combine(programs, "agenticPower");
        if (args.Length == 1 && args[0] == "--launch")
            return Launch(destination);
        bool installAndOpen = args.Length == 1 && args[0] == "--install-and-open";

        string staging = Path.Combine(programs, "agenticPower-setup-" + Guid.NewGuid().ToString("N"));
        try
        {
            string prompt = "Install agenticPower for your Windows account?\n\n" + destination +
                "\n\nInstall Node.js 18 or newer and add it to PATH to use the workflow. " +
                "To run AI workers, install Codex CLI and sign in on this PC.";
            if (!installAndOpen && MessageBox.Show(prompt, "agenticPower Setup", MessageBoxButtons.OKCancel,
                MessageBoxIcon.Question) != DialogResult.OK)
                return 0;

            if (!Directory.Exists(destination))
            {
                Extract(staging);
                Directory.Move(staging, destination);
            }
            else
            {
                Reinstall(destination, staging);
            }
            string launcher = Path.Combine(destination, Launcher);
            if (!File.Exists(launcher))
                File.Copy(Assembly.GetExecutingAssembly().Location, launcher);
            CreateShortcut(Environment.SpecialFolder.Programs, destination);
            CreateShortcut(Environment.SpecialFolder.DesktopDirectory, destination);
            if (installAndOpen)
            {
                Process.Start(new ProcessStartInfo(Path.Combine(destination, Executable)) {
                    WorkingDirectory = destination
                });
                return 0;
            }
            MessageBox.Show("Open agenticPower from Start or your desktop.", "Installation complete",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }
        catch (Exception error)
        {
            MessageBox.Show(error.Message, "agenticPower Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, true);
        }
    }

    private static int Launch(string destination)
    {
        using (var gate = InstallationGate())
        {
            try
            {
                if (!gate.WaitOne(0))
                    return 0;
            }
            catch (AbandonedMutexException) { }

            try
            {
                if (!WorkerRunning(destination) &&
                    !IsAppRunning(destination))
                    DesktopUpdate.Check(destination);
                using (var app = Process.Start(new ProcessStartInfo(Path.Combine(destination, Executable)) {
                    WorkingDirectory = destination
                }))
                    app.WaitForExit();
                return 0;
            }
            catch (Exception error)
            {
                MessageBox.Show(error.Message, "agenticPower", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
            finally { gate.ReleaseMutex(); }
        }
    }

    private static Mutex InstallationGate()
    {
        return new Mutex(false, @"Local\agenticPower-" +
            System.Security.Principal.WindowsIdentity.GetCurrent().User.Value);
    }

    private static void Reinstall(string destination, string staging)
    {
        using (var gate = InstallationGate())
        {
            try
            {
                if (!gate.WaitOne(0))
                    throw new IOException("Close agenticPower before reinstalling.");
            }
            catch (AbandonedMutexException) { }

            try
            {
                if (IsAppRunning(destination) || WorkerRunning(destination))
                    throw new IOException("Finish or stop the worker and close Agentic Studio before reinstalling.");

                Extract(staging);
                long version = DesktopUpdate.InstalledVersion(staging);
                if (version < DesktopUpdate.InstalledVersion(destination))
                    throw new IOException("This installer is older than the installed version.");

                using (Stream payload = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
                    DesktopUpdate.Apply(destination, payload, version, reinstall: true);
            }
            finally { gate.ReleaseMutex(); }
        }
    }

    // An AI worker is building a website (old shared lock, or a per-website lock whose process is still alive).
    private static bool WorkerRunning(string destination)
    {
        var locks = new System.Collections.Generic.List<string> { Path.Combine(destination, "desktop", "worker-runtime.lock") };
        string jobs = Path.Combine(destination, "jobs");
        if (Directory.Exists(jobs)) foreach (string job in Directory.GetDirectories(jobs)) locks.Add(Path.Combine(job, "worker.lock"));
        foreach (string file in locks)
        {
            try
            {
                if (!File.Exists(file)) continue;
                var m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(file), "\"pid\"\\s*:\\s*(\\d+)");
                if (!m.Success) continue;
                using (var p = Process.GetProcessById(int.Parse(m.Groups[1].Value))) if (!p.HasExited) return true;
            }
            catch { }
        }
        return false;
    }

    private static bool IsAppRunning(string destination)
    {
        foreach (Process app in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Executable)))
        {
            using (app)
            {
                try
                {
                    if (String.Equals(app.MainModule.FileName, Path.Combine(destination, Executable),
                        StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                catch (System.ComponentModel.Win32Exception) { return true; }
                catch (InvalidOperationException) { }
            }
        }
        return false;
    }

    private static void Extract(string destination)
    {
        Directory.CreateDirectory(destination);
        using (Stream payload = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
        using (var archive = new ZipArchive(payload, ZipArchiveMode.Read))
            archive.ExtractToDirectory(destination);
    }

    private static void CreateShortcut(Environment.SpecialFolder folder, string destination)
    {
        string location = Environment.GetFolderPath(folder);
        string path = Path.Combine(location, "agenticPower.lnk");
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic shortcut = shell.CreateShortcut(path);
        shortcut.TargetPath = Path.Combine(destination, Launcher);
        shortcut.Arguments = "--launch";
        shortcut.WorkingDirectory = destination;
        shortcut.IconLocation = Path.Combine(destination, "desktop", "agenticPower.ico") + ",0";
        shortcut.Save();
    }
}
