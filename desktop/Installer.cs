using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

// agenticPower Setup: per-user install (no admin), registered in Windows "Installed apps" with a real
// uninstaller. The same exe is copied into the install folder as agenticPower.exe and acts as the launcher
// (--launch) and the uninstaller (--uninstall).
internal static class Installer
{
    internal const string Executable = "Agentic Studio.exe";
    internal const string Launcher = "agenticPower.exe";
    internal const string AppName = "agenticPower";
    // Test mode (AGENTIC_INSTALL_DIR set): separate folder, registry entry and lock; no shortcuts.
    internal static readonly string TestDirectory = Environment.GetEnvironmentVariable("AGENTIC_INSTALL_DIR");
    internal static bool TestMode { get { return !String.IsNullOrEmpty(TestDirectory); } }
    private static string UninstallKey { get { return @"Software\Microsoft\Windows\CurrentVersion\Uninstall\agenticPower" + (TestMode ? "-test" : ""); } }
    internal static readonly string LogFile = Path.Combine(Path.GetTempPath(), "agenticPower-setup.log");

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

        string destination = DefaultDestination();
        if (args.Length == 1 && args[0] == "--launch")
            return Launch(destination);

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        bool quiet = Array.IndexOf(args, "--quiet") >= 0;
        try
        {
            if (args.Length >= 1 && args[0] == "--uninstall")
                return StartUninstall(destination, quiet);
            if (args.Length >= 2 && args[0] == "--uninstall-from")
                return RunUninstall(args[1], quiet);
            if (args.Length == 1 && args[0] == "--install-quiet")
            {
                Install(destination, true, null);
                return 0;
            }
            if (args.Length == 1 && args[0] == "--install-and-open")
            {
                Install(destination, true, null);
                OpenApp(destination);
                return 0;
            }
            var window = new SetupWindow(destination);
            Application.Run(window);
            return window.ExitCode;
        }
        catch (Exception error)
        {
            Log(error);
            if (!quiet)
                Dialog.Show(null, Friendly(error), "agenticPower Setup", true, "OK");
            return 1;
        }
    }

    internal static string DefaultDestination()
    {
        if (TestMode) return Path.GetFullPath(TestDirectory);
        string programs = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");
        return Path.Combine(programs, AppName);
    }

    // ---------- install ----------

    internal static long PackagedVersion()
    {
        using (Stream payload = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
        using (var archive = new ZipArchive(payload, ZipArchiveMode.Read))
        {
            var entry = archive.GetEntry("desktop/release-version.txt");
            if (entry == null) return 0;
            using (var reader = new StreamReader(entry.Open()))
            {
                long version;
                return Int64.TryParse(reader.ReadToEnd().Trim(), out version) ? version : 0;
            }
        }
    }

    internal static bool IsInstalled(string destination)
    {
        return File.Exists(Path.Combine(destination, Executable));
    }

    internal static void Install(string destination, bool desktopShortcut, Action<int, string> progress)
    {
        if (progress == null) progress = delegate { };
        string programs = Path.GetDirectoryName(destination);
        Directory.CreateDirectory(programs);
        string staging = Path.Combine(programs, "agenticPower-setup-" + Guid.NewGuid().ToString("N"));
        using (var gate = InstallationGate())
        {
            bool owned = false;
            try
            {
                try { owned = gate.WaitOne(TimeSpan.FromSeconds(5)); }
                catch (AbandonedMutexException) { owned = true; }
                if (!owned)
                    throw new SetupException("agenticPower is still open or updating. Close it, then select Install again.");
                progress(8, "Checking that agenticPower is closed…");
                if (WorkerRunning(destination))
                    throw new SetupException("An AI worker is still building a website. Open agenticPower and stop it (or let it finish), then run Setup again.");
                if (IsAppRunning(destination))
                    throw new SetupException("agenticPower is open. Close it, then select Install again.");

                progress(15, "Unpacking files…");
                Extract(staging);
                long version = DesktopUpdate.InstalledVersion(staging);
                if (!Directory.Exists(destination))
                {
                    progress(55, "Copying files…");
                    Directory.Move(staging, destination);
                }
                else
                {
                    // Always continue over an existing install (older, same or newer build). Only program files are
                    // replaced; jobs, sites, settings and sign-ins are never touched. A failed copy is rolled back.
                    int jobsBefore = CountFolders(Path.Combine(destination, "jobs")), sitesBefore = CountFolders(Path.Combine(destination, "sites"));
                    progress(55, "Updating program files. Your websites, tasks and settings are kept…");
                    using (Stream payload = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
                        DesktopUpdate.Apply(destination, payload, version, reinstall: true, force: true);
                    if (CountFolders(Path.Combine(destination, "jobs")) < jobsBefore || CountFolders(Path.Combine(destination, "sites")) < sitesBefore)
                        throw new SetupException("Setup stopped because some websites or tasks looked missing after the update. Nothing was deleted on purpose; check " + destination + ".");
                    Log("Kept " + jobsBefore + " tasks and " + sitesBefore + " website folders");
                }

                InstallRuntime(destination, progress);
                progress(75, "Installing the launcher and uninstaller…");
                InstallLauncher(destination);
                InstallDependencies(destination, progress);
                progress(93, "Creating shortcuts…");
                CreateShortcut(Environment.SpecialFolder.Programs, destination);
                if (desktopShortcut) CreateShortcut(Environment.SpecialFolder.DesktopDirectory, destination);
                progress(92, "Adding agenticPower to Windows Installed apps…");
                Register(destination, version);
                CleanupOldCopies(destination);
                progress(100, "agenticPower is installed.");
                Log("Installed build " + version + " to " + destination);
            }
            finally
            {
                if (owned) gate.ReleaseMutex();
                try { if (Directory.Exists(staging)) Directory.Delete(staging, true); } catch { }
            }
        }
    }

    // xz-compressed runtime, unpacked with Windows' built-in tar. Returns false when this installer has no xz runtime.
    // If this Windows cannot unpack it, Setup continues and the app downloads Node.js and Codex on first launch.
    private static bool InstallRuntimeXz(string destination, Action<int, string> progress)
    {
        var assembly = Assembly.GetExecutingAssembly();
        using (Stream stream = assembly.GetManifestResourceStream("runtime.tar.xz"))
        {
            if (stream == null) return false;
            string bundled = BundledRuntimeVersions();
            string runtime = Path.Combine(destination, "runtime");
            string installed = Path.Combine(runtime, "versions.json");
            if (bundled != null && File.Exists(installed) && File.ReadAllText(installed) == bundled && File.Exists(Path.Combine(runtime, "node", "node.exe")))
                return true;
            string tar = Path.Combine(Environment.SystemDirectory, "tar.exe");
            string archive = Path.Combine(Path.GetTempPath(), "agenticPower-runtime-" + Guid.NewGuid().ToString("N") + ".tar.xz");
            string staging = Path.Combine(destination, "runtime-new-" + Guid.NewGuid().ToString("N"));
            try
            {
                progress(58, "Unpacking the built-in Node.js and AI engine…");
                using (var file = File.Create(archive)) stream.CopyTo(file);
                Directory.CreateDirectory(staging);
                if (!File.Exists(tar)) { Log("tar.exe not found; the app will download its tools on first launch"); return true; }
                using (var process = Process.Start(new ProcessStartInfo(tar, "-xf \"" + archive + "\" -C \"" + staging + "\"") {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true }))
                {
                    var errors = process.StandardError.ReadToEndAsync();
                    process.StandardOutput.ReadToEnd();
                    if (!process.WaitForExit(15 * 60 * 1000)) { try { process.Kill(); } catch { } Log("Unpacking the runtime timed out"); return true; }
                    if (process.ExitCode != 0 || !File.Exists(Path.Combine(staging, "node", "node.exe")))
                    {
                        Log("This Windows could not unpack the built-in runtime (" + errors.Result.Trim() + "); the app will download its tools on first launch");
                        return true;
                    }
                }
                progress(74, "Built-in Node.js and AI engine unpacked.");
                if (Directory.Exists(runtime))
                {
                    string old = Path.Combine(destination, "runtime-old-" + Guid.NewGuid().ToString("N"));
                    try { Directory.Move(runtime, old); }
                    catch (Exception error) { Log("Runtime in use, kept the old one: " + error.Message); return true; }
                    try { Directory.Delete(old, true); } catch { }
                }
                Directory.Move(staging, runtime);
                return true;
            }
            finally
            {
                try { if (File.Exists(archive)) File.Delete(archive); } catch { }
                try { if (Directory.Exists(staging)) Directory.Delete(staging, true); } catch { }
            }
        }
    }

    // Problems from the last dependency step (shown when Setup finishes; the app retries them when it opens).
    internal static readonly List<string> DependencyProblems = new List<string>();

    // Before the app runs for the first time, install everything it needs that is not built in
    // (Vercel publishing tool; Node.js/Codex if the built-in copy could not be unpacked; a browser if none exists).
    private static void InstallDependencies(string destination, Action<int, string> progress)
    {
        DependencyProblems.Clear();
        progress(78, "Installing what agenticPower needs…");
        try
        {
            using (var process = Process.Start(new ProcessStartInfo(Path.Combine(destination, Executable), "--install-dependencies") {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                WorkingDirectory = destination }))
            {
                process.ErrorDataReceived += delegate { };
                process.BeginErrorReadLine();
                string line;
                int step = 0;
                while ((line = process.StandardOutput.ReadLine()) != null)
                {
                    line = line.Trim();
                    if (line.StartsWith("STEP ")) progress(Math.Min(91, 79 + (++step)), line.Substring(5));
                    else if (line.StartsWith("OK ")) progress(Math.Min(91, 79 + step), "✔ " + line.Substring(3));
                    else if (line.StartsWith("FAIL ")) DependencyProblems.Add(line.Substring(5));
                }
                if (!process.WaitForExit(30 * 60 * 1000)) { try { process.Kill(); } catch { } DependencyProblems.Add("Installing the tools took too long."); }
            }
        }
        catch (Exception error) { DependencyProblems.Add("Could not run the tool installer: " + error.Message); }
        foreach (string problem in DependencyProblems) Log("Dependency: " + problem);
    }

    private static int CountFolders(string dir)
    {
        try { return Directory.Exists(dir) ? Directory.GetDirectories(dir).Length : 0; } catch { return 0; }
    }

    // Versions of the Node.js and Codex AI engine carried inside this installer (null when it carries none).
    internal static string BundledRuntimeVersions()
    {
        using (Stream versions = Assembly.GetExecutingAssembly().GetManifestResourceStream("runtime-versions.json"))
            if (versions != null) using (var reader = new StreamReader(versions)) return reader.ReadToEnd();
        using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("runtime.zip"))
        {
            if (stream == null) return null;
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                var entry = archive.GetEntry("versions.json");
                if (entry == null) return null;
                using (var reader = new StreamReader(entry.Open())) return reader.ReadToEnd();
            }
        }
    }

    // Unpacks the built-in runtime into <app>\runtime (node\ and codex\). Skipped when the same versions are installed.
    private static void InstallRuntime(string destination, Action<int, string> progress)
    {
        if (InstallRuntimeXz(destination, progress)) return;
        using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("runtime.zip"))
        {
            if (stream == null) return;
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                var versions = archive.GetEntry("versions.json");
                string bundled;
                using (var reader = new StreamReader(versions.Open())) bundled = reader.ReadToEnd();
                string runtime = Path.Combine(destination, "runtime");
                string installed = Path.Combine(runtime, "versions.json");
                if (File.Exists(installed) && File.ReadAllText(installed) == bundled && File.Exists(Path.Combine(runtime, "node", "node.exe")))
                    return;
                string staging = Path.Combine(destination, "runtime-new-" + Guid.NewGuid().ToString("N"));
                string root = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;
                try
                {
                    int done = 0, total = archive.Entries.Count;
                    foreach (var entry in archive.Entries)
                    {
                        string target = Path.GetFullPath(Path.Combine(staging, entry.FullName));
                        if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("Unexpected file in the built-in runtime: " + entry.FullName);
                        if (entry.FullName.EndsWith("/")) { Directory.CreateDirectory(target); continue; }
                        Directory.CreateDirectory(Path.GetDirectoryName(target));
                        entry.ExtractToFile(target, true);
                        if (++done % 40 == 0)
                            progress(58 + 16 * done / total, "Installing the built-in Node.js and AI engine… " + (100 * done / total) + "%");
                    }
                    if (Directory.Exists(runtime))
                    {
                        string old = Path.Combine(destination, "runtime-old-" + Guid.NewGuid().ToString("N"));
                        try { Directory.Move(runtime, old); }
                        catch (Exception error)
                        {
                            // Something is still using the old runtime; keep it and try again next install.
                            Log("Runtime in use, kept the old one: " + error.Message);
                            return;
                        }
                        try { Directory.Delete(old, true); } catch { }
                    }
                    Directory.Move(staging, runtime);
                }
                finally
                {
                    try { if (Directory.Exists(staging)) Directory.Delete(staging, true); } catch { }
                    try { foreach (string old in Directory.GetDirectories(destination, "runtime-old-*")) Directory.Delete(old, true); } catch { }
                }
            }
        }
    }

    // The launcher is the same exe as Setup. It is replaced on every install so new features (like the
    // uninstaller) reach existing installs. A running copy is renamed out of the way first.
    private static void InstallLauncher(string destination)
    {
        string self = Assembly.GetExecutingAssembly().Location;
        string launcher = Path.Combine(destination, Launcher);
        if (String.Equals(Path.GetFullPath(self), Path.GetFullPath(launcher), StringComparison.OrdinalIgnoreCase))
            return;
        if (File.Exists(launcher))
        {
            try { File.Delete(launcher); }
            catch (Exception)
            {
                File.Move(launcher, Path.Combine(destination, "agenticPower.old-" + Guid.NewGuid().ToString("N") + ".exe"));
            }
        }
        File.Copy(self, launcher);
    }

    private static void CleanupOldCopies(string destination)
    {
        try
        {
            foreach (string old in Directory.GetFiles(destination, "agenticPower.old-*.exe"))
                try { File.Delete(old); } catch { }
            var backups = Directory.GetFiles(destination, "studio-before-reinstall-*.exe")
                .Concat(Directory.GetFiles(destination, "studio-previous-*.exe"))
                .OrderByDescending(File.GetLastWriteTimeUtc).Skip(2);
            foreach (string old in backups)
                try { File.Delete(old); } catch { }
        }
        catch { }
    }

    internal static void Register(string destination, long version)
    {
        try
        {
            using (var key = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                string launcher = Path.Combine(destination, Launcher);
                key.SetValue("DisplayName", AppName);
                key.SetValue("DisplayVersion", "1.0." + version);
                key.SetValue("Publisher", AppName);
                key.SetValue("DisplayIcon", Path.Combine(destination, "desktop", "agenticPower.ico"));
                key.SetValue("InstallLocation", destination);
                key.SetValue("UninstallString", "\"" + launcher + "\" --uninstall");
                key.SetValue("QuietUninstallString", "\"" + launcher + "\" --uninstall --quiet");
                key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                key.SetValue("EstimatedSize", (int)Math.Min(Int32.MaxValue, ProgramSize(destination) / 1024), RegistryValueKind.DWord);
            }
        }
        catch (Exception error) { Log(error); }
    }

    private static long ProgramSize(string destination)
    {
        long total = 0;
        try
        {
            foreach (string file in Directory.EnumerateFiles(destination, "*", SearchOption.AllDirectories))
                try { total += new FileInfo(file).Length; } catch { }
        }
        catch { }
        return total;
    }

    internal static void OpenApp(string destination)
    {
        Process.Start(new ProcessStartInfo(Path.Combine(destination, Launcher), "--launch") {
            WorkingDirectory = destination
        });
    }

    // ---------- uninstall ----------

    // Windows runs "agenticPower.exe --uninstall" from the install folder. A running exe cannot delete its own
    // folder, so it copies itself to %TEMP% and lets that copy do the work.
    private static int StartUninstall(string destination, bool quiet)
    {
        string self = Assembly.GetExecutingAssembly().Location;
        string folder = Path.GetFullPath(destination).TrimEnd('\\') + "\\";
        if (Path.GetFullPath(self).StartsWith(folder, StringComparison.OrdinalIgnoreCase))
        {
            string temp = Path.Combine(Path.GetTempPath(), "agenticPower-uninstall-" + Guid.NewGuid().ToString("N") + ".exe");
            File.Copy(self, temp);
            Process.Start(new ProcessStartInfo(temp, "--uninstall-from \"" + destination + "\"" + (quiet ? " --quiet" : "") + (DeleteAll ? " --delete-all" : "")) {
                UseShellExecute = false,
                WorkingDirectory = Path.GetTempPath()
            });
            return 0;
        }
        return RunUninstall(destination, quiet);
    }

    // Quiet uninstall keeps websites and tasks unless --delete-all is given.
    private static bool DeleteAll { get { return Array.IndexOf(Environment.GetCommandLineArgs(), "--delete-all") >= 0; } }

    private static int RunUninstall(string destination, bool quiet)
    {
        try
        {
            if (quiet)
            {
                Uninstall(destination, !DeleteAll, null);
                return 0;
            }
            var window = new UninstallWindow(destination);
            Application.Run(window);
            return window.ExitCode;
        }
        finally { DeleteSelfLater(); }
    }

    private static void DeleteSelfLater()
    {
        string self = Assembly.GetExecutingAssembly().Location;
        if (!Path.GetFileName(self).StartsWith("agenticPower-uninstall-", StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            Process.Start(new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1 -n 3 > nul & del /f /q \"" + self + "\"") {
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden
            });
        }
        catch { }
    }

    // Returns the paths that could not be removed (usually files another program still has open).
    internal static List<string> Uninstall(string destination, bool keepData, Action<int, string> progress)
    {
        if (progress == null) progress = delegate { };
        var leftovers = new List<string>();
        using (var gate = InstallationGate())
        {
            bool owned = false;
            try
            {
                try { owned = gate.WaitOne(TimeSpan.FromSeconds(10)); }
                catch (AbandonedMutexException) { owned = true; }
                if (!owned || IsAppRunning(destination))
                    throw new SetupException("agenticPower is open. Close it, then select Uninstall again.");
                if (WorkerRunning(destination))
                    throw new SetupException("An AI worker is still building a website. Open agenticPower and stop it (or let it finish), then uninstall.");

                progress(10, "Removing shortcuts…");
                if (!TestMode) foreach (var place in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.DesktopDirectory })
                    try { File.Delete(Path.Combine(Environment.GetFolderPath(place), "agenticPower.lnk")); } catch { }

                progress(25, "Removing agenticPower from Windows Installed apps…");
                try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch (Exception error) { Log(error); }

                progress(40, "Removing program files…");
                if (Directory.Exists(destination))
                {
                    foreach (string entry in Directory.GetFileSystemEntries(destination))
                    {
                        string name = Path.GetFileName(entry);
                        if (keepData && (name.Equals("jobs", StringComparison.OrdinalIgnoreCase) || name.Equals("sites", StringComparison.OrdinalIgnoreCase)))
                            continue;
                        if (keepData && name.Equals("desktop", StringComparison.OrdinalIgnoreCase) && Directory.Exists(entry))
                        {
                            foreach (string file in Directory.GetFiles(entry))
                                if (!file.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) ForceDelete(file, leftovers);
                            continue;
                        }
                        ForceDelete(entry, leftovers);
                    }
                    progress(80, "Cleaning up…");
                    if (!keepData) ForceDelete(destination, leftovers);
                }
                if (!keepData && !TestMode)
                {
                    // Sign-ins and keys saved for this Windows user (Google, IndexNow) outside the program folder.
                    string settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppName);
                    if (Directory.Exists(settings)) ForceDelete(settings, leftovers);
                }
                progress(100, "agenticPower was removed.");
                Log("Uninstalled from " + destination + (keepData ? " (websites and tasks kept)" : " (everything removed)") +
                    (leftovers.Count > 0 ? "; left: " + String.Join(", ", leftovers) : ""));
            }
            finally { if (owned) gate.ReleaseMutex(); }
        }
        return leftovers;
    }

    private static void ForceDelete(string target, List<string> leftovers)
    {
        for (int attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                if (Directory.Exists(target))
                {
                    foreach (string file in Directory.GetFiles(target, "*", SearchOption.AllDirectories))
                        File.SetAttributes(file, FileAttributes.Normal);
                    Directory.Delete(target, true);
                }
                else if (File.Exists(target))
                {
                    File.SetAttributes(target, FileAttributes.Normal);
                    File.Delete(target);
                }
                return;
            }
            catch (Exception) { Thread.Sleep(300); }
        }
        if (File.Exists(target) || Directory.Exists(target)) leftovers.Add(target);
    }

    // ---------- shared helpers ----------

    internal static void CloseApp(string destination, bool force)
    {
        foreach (Process app in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Executable)))
        {
            using (app)
            {
                try
                {
                    if (!String.Equals(app.MainModule.FileName, Path.Combine(destination, Executable), StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (force) app.Kill(); else app.CloseMainWindow();
                    app.WaitForExit(8000);
                }
                catch { }
            }
        }
    }

    internal static string Friendly(Exception error)
    {
        if (error is SetupException) return error.Message;
        if (error is UnauthorizedAccessException || error is IOException)
            return "Windows would not let Setup change some files. Close agenticPower (and any window showing its folder), then try again.\n\nDetails: " + error.Message + "\nLog: " + LogFile;
        return "Something went wrong: " + error.Message + "\n\nA log was saved to " + LogFile;
    }

    internal static void Log(object message)
    {
        try { File.AppendAllText(LogFile, DateTime.Now.ToString("s") + " " + message + Environment.NewLine); } catch { }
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
                {
                    DesktopUpdate.Check(destination);
                    try { Register(destination, DesktopUpdate.InstalledVersion(destination)); } catch { }
                }
                using (var app = Process.Start(new ProcessStartInfo(Path.Combine(destination, Executable)) {
                    WorkingDirectory = destination
                }))
                    app.WaitForExit();
                return 0;
            }
            catch (Exception error)
            {
                Log(error);
                MessageBox.Show(error.Message, "agenticPower", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
            finally { gate.ReleaseMutex(); }
        }
    }

    private static Mutex InstallationGate()
    {
        return new Mutex(false, @"Local\agenticPower-" + (TestMode ? "test-" : "") +
            System.Security.Principal.WindowsIdentity.GetCurrent().User.Value);
    }

    // An AI worker is building a website (old shared lock, or a per-website lock whose process is still alive).
    internal static bool WorkerRunning(string destination)
    {
        var locks = new List<string> { Path.Combine(destination, "desktop", "worker-runtime.lock") };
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

    internal static bool IsAppRunning(string destination)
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
        if (TestMode) return;
        string location = Environment.GetFolderPath(folder);
        string path = Path.Combine(location, "agenticPower.lnk");
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic shortcut = shell.CreateShortcut(path);
        shortcut.TargetPath = Path.Combine(destination, Launcher);
        shortcut.Arguments = "--launch";
        shortcut.WorkingDirectory = destination;
        shortcut.Description = "Build and publish SEO websites with AI";
        shortcut.IconLocation = Path.Combine(destination, "desktop", "agenticPower.ico") + ",0";
        shortcut.Save();
    }
}

internal sealed class SetupException : Exception
{
    public SetupException(string message) : base(message) { }
}

// ---------- look and feel (matches the app's dark theme) ----------

internal static class Look
{
    public static readonly Color Back = Color.FromArgb(17, 19, 24);
    public static readonly Color Panel = Color.FromArgb(27, 30, 38);
    public static readonly Color Text = Color.FromArgb(225, 228, 235);
    public static readonly Color Muted = Color.FromArgb(150, 156, 170);
    public static readonly Color Accent = Color.FromArgb(245, 222, 179);
    public static readonly Color Good = Color.FromArgb(120, 210, 150);
    public static readonly Color Warn = Color.FromArgb(240, 190, 100);
    public static readonly Color Bad = Color.FromArgb(240, 120, 120);

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    // Dark title bar on Windows 10 (2004+) and 11; ignored elsewhere.
    public static void DarkTitle(Form form)
    {
        form.HandleCreated += delegate
        {
            try { int on = 1; if (DwmSetWindowAttribute(form.Handle, 20, ref on, 4) != 0) DwmSetWindowAttribute(form.Handle, 19, ref on, 4); } catch { }
        };
    }

    public static Form Window(string title, int width, int height)
    {
        var form = new Form {
            Text = title, ClientSize = new Size(width, height), BackColor = Back, ForeColor = Text,
            Font = new Font("Segoe UI", 10f), FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false, MinimizeBox = true, StartPosition = FormStartPosition.CenterScreen,
            AutoScaleMode = AutoScaleMode.Dpi
        };
        try { form.Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location); } catch { }
        DarkTitle(form);
        return form;
    }

    public static Label Label(Control parent, string text, int x, int y, int width, int height, Color color, float size = 10f, bool bold = false)
    {
        var label = new Label {
            Text = text, Location = new Point(x, y), Size = new Size(width, height), ForeColor = color,
            BackColor = Color.Transparent, Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular)
        };
        parent.Controls.Add(label);
        return label;
    }

    public static Button Button(Control parent, string text, int x, int y, int width, bool primary)
    {
        var button = new Button {
            Text = text, Location = new Point(x, y), Size = new Size(width, 36), FlatStyle = FlatStyle.Flat,
            BackColor = primary ? Accent : Panel, ForeColor = primary ? Back : Text, Cursor = Cursors.Hand,
            Font = new Font("Segoe UI", 10f, primary ? FontStyle.Bold : FontStyle.Regular)
        };
        button.FlatAppearance.BorderColor = primary ? Accent : Color.FromArgb(60, 65, 78);
        parent.Controls.Add(button);
        return button;
    }

    public static CheckBox Check(Control parent, string text, int x, int y, int width, bool value)
    {
        var box = new CheckBox {
            Text = text, Location = new Point(x, y), Size = new Size(width, 26), Checked = value,
            ForeColor = Text, BackColor = Color.Transparent, Cursor = Cursors.Hand
        };
        parent.Controls.Add(box);
        return box;
    }

    public static void Header(Control parent, string title, string subtitle)
    {
        try
        {
            var icon = new PictureBox {
                Image = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location).ToBitmap(),
                SizeMode = PictureBoxSizeMode.Zoom, Location = new Point(24, 22), Size = new Size(44, 44), BackColor = Color.Transparent
            };
            parent.Controls.Add(icon);
        }
        catch { }
        Label(parent, title, 80, 18, 440, 32, Accent, 17f, true);
        Label(parent, subtitle, 82, 50, 440, 22, Muted, 9.5f);
    }
}

// Themed message box.
internal static class Dialog
{
    public static int Show(IWin32Window owner, string text, string title, bool problem, params string[] buttons)
    {
        using (var form = Look.Window(title, 460, 10))
        {
            form.MinimizeBox = false;
            form.StartPosition = owner == null ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent;
            form.ShowInTaskbar = owner == null;
            var marker = Look.Label(form, problem ? "!" : "?", 22, 20, 28, 34, problem ? Look.Warn : Look.Accent, 18f, true);
            var message = new Label {
                Text = text, Location = new Point(58, 22), MaximumSize = new Size(380, 0), AutoSize = true,
                ForeColor = Look.Text, BackColor = Color.Transparent
            };
            form.Controls.Add(message);
            int y = Math.Max(70, message.Bottom + 22);
            int result = buttons.Length - 1;
            int x = 460 - 20;
            for (int i = buttons.Length - 1; i >= 0; i--)
            {
                int width = Math.Max(96, TextRenderer.MeasureText(buttons[i], form.Font).Width + 30);
                x -= width;
                int index = i;
                var button = Look.Button(form, buttons[i], x, y, width, i == 0);
                button.Click += delegate { result = index; form.Close(); };
                if (i == 0) form.AcceptButton = button;
                x -= 10;
            }
            form.ClientSize = new Size(460, y + 56);
            if (owner == null) form.ShowDialog(); else form.ShowDialog(owner);
            return result;
        }
    }
}

// ---------- Setup window ----------

internal sealed class SetupWindow : Form
{
    private readonly string destination;
    private readonly CheckBox desktop, open;
    private readonly Button install, cancel;
    private readonly ProgressBar bar;
    private readonly Label status, nodeStatus, codexStatus;
    private readonly LinkLabel nodeLink;
    private bool busy, finished;
    public int ExitCode = 0;

    public SetupWindow(string destination)
    {
        this.destination = destination;
        var shell = Look.Window("agenticPower Setup", 560, 470);
        Text = shell.Text; ClientSize = shell.ClientSize; BackColor = shell.BackColor; ForeColor = shell.ForeColor;
        Font = shell.Font; FormBorderStyle = shell.FormBorderStyle; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi; Icon = shell.Icon; shell.Dispose();

        long version = Installer.PackagedVersion();
        bool update = Installer.IsInstalled(destination);
        long installed = update ? DesktopUpdate.InstalledVersion(destination) : 0;
        Look.Header(this, "agenticPower", "Build and publish SEO websites with AI · build " + version);

        string intro = update
            ? (installed > 0 ? "agenticPower build " + installed + " is already installed. " : "agenticPower is already installed. ") +
              "Setup continues over it and keeps your websites, tasks, settings and sign-ins."
            : "Setup installs agenticPower for your Windows account. No administrator rights are needed.";
        Look.Label(this, intro, 24, 88, 512, 42, Look.Text);
        Look.Label(this, "Install location", 24, 134, 200, 20, Look.Muted, 9f);
        var path = new TextBox {
            Text = destination, ReadOnly = true, Location = new Point(24, 155), Size = new Size(512, 26),
            BackColor = Look.Panel, ForeColor = Look.Text, BorderStyle = BorderStyle.FixedSingle
        };
        Controls.Add(path);

        desktop = Look.Check(this, "Create a desktop shortcut", 24, 194, 500, true);
        open = Look.Check(this, "Open agenticPower when Setup finishes", 24, 222, 500, true);

        var needs = new Panel { Location = new Point(24, 260), Size = new Size(512, 100), BackColor = Look.Panel };
        Controls.Add(needs);
        Look.Label(needs, "What agenticPower needs", 12, 8, 300, 20, Look.Muted, 9f, true);
        nodeStatus = Look.Label(needs, "⏳  Checking for Node.js…", 12, 30, 330, 20, Look.Muted, 9.5f);
        nodeLink = new LinkLabel { Text = "Get Node.js", Location = new Point(360, 30), Size = new Size(140, 20), Visible = false,
            LinkColor = Look.Accent, ActiveLinkColor = Look.Accent, BackColor = Color.Transparent };
        nodeLink.LinkClicked += delegate { try { Process.Start("https://nodejs.org/en/download"); } catch { } };
        needs.Controls.Add(nodeLink);
        codexStatus = Look.Label(needs, "⏳  Checking for the Codex AI engine…", 12, 52, 490, 20, Look.Muted, 9.5f);
        Look.Label(needs, "✔  Vercel publishing tool and website checks are set up during install", 12, 74, 490, 20, Look.Good, 9.5f);

        bar = new ProgressBar { Location = new Point(24, 370), Size = new Size(512, 10), Visible = false, Style = ProgressBarStyle.Continuous };
        Controls.Add(bar);
        status = Look.Label(this, "", 24, 382, 512, 34, Look.Muted, 9.5f);

        install = Look.Button(this, update ? "Update" : "Install", 336, 418, 200, true);
        cancel = Look.Button(this, "Cancel", 224, 418, 100, false);
        AcceptButton = install;
        ActiveControl = install;
        Look.DarkTitle(this);
        install.Click += delegate { if (finished) Finish(); else Start(); };
        cancel.Click += delegate { Close(); };
        FormClosing += (s, e) => { if (busy) { e.Cancel = true; status.Text = "Please wait. Setup is finishing…"; } };
        Shown += delegate { CheckRequirements(); };
    }

    private void CheckRequirements()
    {
        string bundled = null;
        try { bundled = Installer.BundledRuntimeVersions(); } catch { }
        if (bundled != null)
        {
            var versions = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Dictionary<string, object>>(bundled);
            Func<string, string> get = key => versions.ContainsKey(key) && versions[key] != null ? versions[key].ToString() : "";
            nodeStatus.Text = "✔  Node.js " + get("node") + " is built in"; nodeStatus.ForeColor = Look.Good;
            codexStatus.Text = "✔  Codex AI engine is built in (" + get("codex").Replace("codex-cli", "version").Trim() + "). Sign in once in the app."; codexStatus.ForeColor = Look.Good;
            return;
        }
        Task.Run(() =>
        {
            string node = Run("node", "--version");
            bool codex = Run("cmd.exe", "/c where codex") != null || CodexInstalled();
            BeginInvoke((Action)delegate
            {
                if (node != null && node.StartsWith("v"))
                {
                    int major; Int32.TryParse(node.Substring(1).Split('.')[0], out major);
                    if (major >= 18) { nodeStatus.Text = "✔  Node.js " + node.Trim() + " found"; nodeStatus.ForeColor = Look.Good; }
                    else { nodeStatus.Text = "⚠  Node.js " + node.Trim() + " is too old (need 18 or newer)"; nodeStatus.ForeColor = Look.Warn; nodeLink.Visible = true; }
                }
                else { nodeStatus.Text = "ⓘ  Node.js not found. agenticPower installs it automatically when it opens."; nodeStatus.ForeColor = Look.Muted; }
                if (codex) { codexStatus.Text = "✔  Codex AI engine found. Sign in from AI worker > Sign in."; codexStatus.ForeColor = Look.Good; }
                else { codexStatus.Text = "ⓘ  Codex AI engine not found. agenticPower installs it automatically; then sign in once."; codexStatus.ForeColor = Look.Muted; }
            });
        });
    }

    private static bool CodexInstalled()
    {
        try
        {
            string npm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "codex.cmd");
            if (File.Exists(npm)) return true;
            string extensions = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".vscode", "extensions");
            return Directory.Exists(extensions) && Directory.GetDirectories(extensions, "openai.chatgpt-*").Length > 0;
        }
        catch { return false; }
    }

    private static string Run(string file, string arguments)
    {
        try
        {
            using (var process = Process.Start(new ProcessStartInfo(file, arguments) {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
            }))
            {
                string output = process.StandardOutput.ReadToEnd();
                if (!process.WaitForExit(5000)) { try { process.Kill(); } catch { } return null; }
                return process.ExitCode == 0 ? output.Trim() : null;
            }
        }
        catch { return null; }
    }

    private void Start()
    {
        if (Installer.WorkerRunning(destination))
        {
            Dialog.Show(this, "An AI worker is still building a website. Open agenticPower and stop it (or let it finish), then select Install again.", "AI worker is busy", true, "OK");
            return;
        }
        if (Installer.IsAppRunning(destination))
        {
            if (Dialog.Show(this, "agenticPower is open. Close it now so Setup can continue?\n\nSave any edits in open windows first.", "Close agenticPower", false, "Close it and continue", "Cancel") != 0)
                return;
            Installer.CloseApp(destination, false);
            if (Installer.IsAppRunning(destination))
            {
                if (Dialog.Show(this, "agenticPower did not close (a window may be asking a question). Force it to close?", "Close agenticPower", true, "Force close", "Cancel") != 0)
                    return;
                Installer.CloseApp(destination, true);
            }
        }
        busy = true;
        install.Enabled = cancel.Enabled = desktop.Enabled = open.Enabled = false;
        bar.Visible = true; bar.Value = 0; status.ForeColor = Look.Muted;
        bool shortcut = desktop.Checked;
        Task.Run(() =>
        {
            try
            {
                Installer.Install(destination, shortcut, (percent, message) =>
                    BeginInvoke((Action)delegate { bar.Value = Math.Min(100, percent); status.Text = message; }));
                BeginInvoke((Action)Done);
            }
            catch (Exception error)
            {
                Installer.Log(error);
                BeginInvoke((Action)delegate { Failed(error); });
            }
        });
    }

    private void Done()
    {
        busy = false; finished = true;
        bar.Value = 100;
        if (Installer.DependencyProblems.Count == 0)
        {
            status.ForeColor = Look.Good;
            status.Text = "✔  agenticPower and everything it needs are installed. Sign in to your AI account once when the app opens.";
        }
        else
        {
            status.ForeColor = Look.Warn;
            status.Text = "agenticPower is installed, but " + Installer.DependencyProblems.Count + " tool(s) could not be installed (" +
                Installer.DependencyProblems[0] + "). Check the internet connection; the app tries again when it opens.";
        }
        install.Text = open.Checked ? "Open agenticPower" : "Finish";
        install.Enabled = true;
        cancel.Visible = false;
    }

    private void Failed(Exception error)
    {
        busy = false;
        bar.Visible = false;
        status.ForeColor = Look.Bad;
        status.Text = "Setup did not finish. Nothing you made was lost.";
        install.Text = "Try again";
        install.Enabled = cancel.Enabled = desktop.Enabled = open.Enabled = true;
        Dialog.Show(this, Installer.Friendly(error), "agenticPower Setup", true, "OK");
    }

    private void Finish()
    {
        if (open.Checked)
            try { Installer.OpenApp(destination); } catch (Exception error) { Installer.Log(error); }
        Close();
    }
}

// ---------- Uninstall window ----------

internal sealed class UninstallWindow : Form
{
    private readonly string destination;
    private readonly CheckBox keep;
    private readonly Button remove, cancel;
    private readonly ProgressBar bar;
    private readonly Label status;
    private bool busy, finished;
    public int ExitCode = 0;

    public UninstallWindow(string destination)
    {
        this.destination = destination;
        var shell = Look.Window("Uninstall agenticPower", 560, 360);
        Text = shell.Text; ClientSize = shell.ClientSize; BackColor = shell.BackColor; ForeColor = shell.ForeColor;
        Font = shell.Font; FormBorderStyle = shell.FormBorderStyle; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi; Icon = shell.Icon; shell.Dispose();

        Look.Header(this, "Uninstall agenticPower", "Remove the app from this PC");
        Look.Label(this, "This removes agenticPower, its shortcuts and its entry in Windows Installed apps. Websites you already published on Vercel stay online.", 24, 88, 512, 44, Look.Text);
        keep = Look.Check(this, "Keep my websites and tasks (they come back if I install again)", 24, 142, 512, true);
        Look.Label(this, "Kept in: " + destination + "\\jobs and \\sites", 44, 168, 492, 20, Look.Muted, 9f);
        bar = new ProgressBar { Location = new Point(24, 220), Size = new Size(512, 10), Visible = false, Style = ProgressBarStyle.Continuous };
        Controls.Add(bar);
        status = Look.Label(this, "", 24, 238, 512, 60, Look.Muted, 9.5f);
        remove = Look.Button(this, "Uninstall", 376, 306, 160, true);
        cancel = Look.Button(this, "Cancel", 264, 306, 100, false);
        ActiveControl = cancel;
        Look.DarkTitle(this);
        remove.Click += delegate { if (finished) Close(); else Start(); };
        cancel.Click += delegate { ExitCode = 1; Close(); };
        FormClosing += (s, e) => { if (busy) e.Cancel = true; };
    }

    private void Start()
    {
        bool keepData = keep.Checked;
        if (!keepData && Dialog.Show(this, "Your websites, tasks and saved sign-ins on this PC will be deleted permanently. Published websites stay online.\n\nDelete everything?", "Delete everything", true, "Delete everything", "Cancel") != 0)
            return;
        if (Installer.WorkerRunning(destination))
        {
            Dialog.Show(this, "An AI worker is still building a website. Open agenticPower and stop it (or let it finish), then uninstall.", "AI worker is busy", true, "OK");
            return;
        }
        if (Installer.IsAppRunning(destination))
        {
            if (Dialog.Show(this, "agenticPower is open. Close it now and uninstall?", "Close agenticPower", false, "Close it and continue", "Cancel") != 0)
                return;
            Installer.CloseApp(destination, false);
            if (Installer.IsAppRunning(destination)) Installer.CloseApp(destination, true);
        }
        busy = true;
        remove.Enabled = cancel.Enabled = keep.Enabled = false;
        bar.Visible = true;
        Task.Run(() =>
        {
            try
            {
                var left = Installer.Uninstall(destination, keepData, (percent, message) =>
                    BeginInvoke((Action)delegate { bar.Value = Math.Min(100, percent); status.Text = message; }));
                BeginInvoke((Action)delegate { Done(keepData, left); });
            }
            catch (Exception error)
            {
                Installer.Log(error);
                BeginInvoke((Action)delegate
                {
                    busy = false; bar.Visible = false;
                    remove.Enabled = cancel.Enabled = keep.Enabled = true;
                    status.ForeColor = Look.Bad; status.Text = "Uninstall did not finish.";
                    Dialog.Show(this, Installer.Friendly(error), "Uninstall agenticPower", true, "OK");
                });
            }
        });
    }

    private void Done(bool keepData, List<string> left)
    {
        busy = false; finished = true;
        status.ForeColor = left.Count == 0 ? Look.Good : Look.Warn;
        status.Text = left.Count == 0
            ? "✔  agenticPower was removed." + (keepData ? " Your websites and tasks are kept in " + destination + "." : "")
            : "agenticPower was removed, but " + left.Count + " item(s) were in use and could not be deleted. You can delete them later from " + destination + ".";
        remove.Text = "Close";
        remove.Enabled = true;
        cancel.Visible = false;
        if (left.Count > 0)
        {
            var folder = Look.Button(this, "Open folder", 24, 306, 140, false);
            folder.Click += delegate { try { Process.Start("explorer.exe", "\"" + destination + "\""); } catch { } };
        }
    }
}
