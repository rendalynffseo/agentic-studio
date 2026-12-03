using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AgenticStudio {
    // Installs what agenticPower needs when it is missing, without administrator rights:
    // Node.js (portable, into <app>\runtime\node), the Codex AI engine (npm, into <app>\runtime\codex)
    // and a browser for real QA checks (Google Chrome per user via winget) when neither Edge nor Chrome exists.
    internal static class Prerequisites {
        internal static string Root = Data.Root;
        internal static string RuntimeDir { get { return Path.Combine(Root, "runtime"); } }
        internal static string NodeDir { get { return Path.Combine(RuntimeDir, "node"); } }
        internal static string CodexDir { get { return Path.Combine(RuntimeDir, "codex"); } }
        internal static string VercelDir { get { return Path.Combine(RuntimeDir, "vercel"); } }

        // Put the app's own Node.js and Vercel tool first on PATH for this process and everything it starts
        // (workers, the AI engine, publishing), so an old copy elsewhere on the PC is never used by mistake.
        internal static void UseBundledRuntime() {
            foreach (string dir in new[] { NodeDir, VercelDir }) {
                if (!File.Exists(Path.Combine(dir, dir == NodeDir ? "node.exe" : "vercel.cmd"))) continue;
                string path = Environment.GetEnvironmentVariable("PATH") ?? "";
                if (path.Split(';').Any(p => String.Equals(p.Trim().TrimEnd('\\'), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))) continue;
                Environment.SetEnvironmentVariable("PATH", dir + ";" + path);
            }
        }

        internal static bool VercelInstalled() { return File.Exists(Path.Combine(VercelDir, "vercel.cmd")); }

        // The app's own current Vercel publishing tool (npm package "vercel"), separate from any copy on the PC.
        internal static void InstallVercel(Action<string> progress) {
            string node = NodeExe();
            if (node == null) throw new InvalidOperationException("Node.js is needed first.");
            string npm = Path.Combine(Path.GetDirectoryName(node), "node_modules", "npm", "bin", "npm-cli.js");
            if (!File.Exists(npm)) throw new InvalidOperationException("npm was not found next to Node.js.");
            progress("Installing the Vercel publishing tool…");
            string staging = VercelDir + "-new-" + Guid.NewGuid().ToString("N");
            try {
                var info = new ProcessStartInfo(node, Data.Quote(npm) + " install -g vercel@latest --prefix " + Data.Quote(staging) + " --no-audit --no-fund --loglevel=error") {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = RuntimeDir
                };
                Directory.CreateDirectory(RuntimeDir);
                using (var process = Process.Start(info)) {
                    var stdout = process.StandardOutput.ReadToEndAsync();
                    var stderr = process.StandardError.ReadToEndAsync();
                    if (!process.WaitForExit(15 * 60 * 1000)) { try { process.Kill(); } catch { } throw new TimeoutException("Installing the Vercel tool took too long. Check the internet connection."); }
                    if (process.ExitCode != 0) throw new InvalidOperationException("Installing the Vercel tool failed: " + (stderr.Result.Trim() != "" ? stderr.Result.Trim() : stdout.Result.Trim()).Split('\n').Last());
                }
                if (!File.Exists(Path.Combine(staging, "vercel.cmd"))) throw new InvalidOperationException("The Vercel tool was installed but vercel.cmd was not found.");
                if (Directory.Exists(VercelDir)) { string old = VercelDir + "-old-" + Guid.NewGuid().ToString("N"); Directory.Move(VercelDir, old); try { Directory.Delete(old, true); } catch { } }
                Directory.Move(staging, VercelDir);
                UseBundledRuntime();
                progress("Vercel publishing tool installed.");
            } finally { try { if (Directory.Exists(staging)) Directory.Delete(staging, true); } catch { } }
        }

        static string Run(string file, string arguments, int timeoutMs, string workingDirectory = null) {
            try {
                var info = new ProcessStartInfo(file, arguments) {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    WorkingDirectory = workingDirectory ?? Root
                };
                using (var process = Process.Start(info)) {
                    var stdout = process.StandardOutput.ReadToEndAsync();
                    var stderr = process.StandardError.ReadToEndAsync();
                    if (!process.WaitForExit(timeoutMs)) { try { process.Kill(); } catch { } return null; }
                    return process.ExitCode == 0 ? stdout.Result.Trim() : null;
                }
            } catch { return null; }
        }

        internal static string NodeVersion() {
            string output = Run("node.exe", "--version", 5000);
            Version version;
            return output != null && Version.TryParse(output.TrimStart('v'), out version) && version.Major >= 18 ? output : null;
        }

        static string NodeExe() {
            string bundled = Path.Combine(NodeDir, "node.exe");
            if (File.Exists(bundled)) return bundled;
            foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')) {
                try { string file = Path.Combine(dir.Trim().Trim('"'), "node.exe"); if (File.Exists(file)) return file; } catch { }
            }
            return null;
        }

        internal static string FindCodex() {
            try {
                string settings = Path.Combine(Root, "desktop", "worker-settings.json");
                if (File.Exists(settings)) { string chosen = Data.Get(Data.Read(settings), "engine_path"); if (chosen != "" && File.Exists(chosen)) return chosen; }
            } catch { }
            string builtIn = FindFile(CodexDir, "codex.exe", 9);   // shipped inside the installer
            if (builtIn != null) return builtIn;
            foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')) {
                try { string file = Path.Combine(dir.Trim().Trim('"'), "codex.exe"); if (File.Exists(file)) return file; } catch { }
            }
            var places = new List<string> {
                Path.Combine(CodexDir, "node_modules"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "node_modules", "@openai")
            };
            string extensions = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".vscode", "extensions");
            try { if (Directory.Exists(extensions)) places.AddRange(Directory.GetDirectories(extensions, "openai.chatgpt-*").OrderByDescending(d => d)); } catch { }
            foreach (string place in places) { string found = FindFile(place, "codex.exe", 9); if (found != null) return found; }
            return null;
        }

        static string FindFile(string dir, string name, int depth) {
            try {
                if (!Directory.Exists(dir) || depth < 0) return null;
                string file = Path.Combine(dir, name);
                if (File.Exists(file)) return file;
                foreach (string sub in Directory.GetDirectories(dir)) { string found = FindFile(sub, name, depth - 1); if (found != null) return found; }
            } catch { }
            return null;
        }

        internal static string FindBrowser() {
            foreach (string baseDir in new[] { Environment.GetEnvironmentVariable("ProgramFiles(x86)"), Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("LOCALAPPDATA") }) {
                if (String.IsNullOrEmpty(baseDir)) continue;
                foreach (string file in new[] { Path.Combine(baseDir, "Microsoft", "Edge", "Application", "msedge.exe"), Path.Combine(baseDir, "Google", "Chrome", "Application", "chrome.exe") })
                    if (File.Exists(file)) return file;
            }
            return null;
        }

        static WebClient Client() {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var client = new WebClient();
            client.Headers[HttpRequestHeader.UserAgent] = "agenticPower";
            return client;
        }

        // Latest LTS Node.js for this PC, verified against the official SHA-256 list.
        internal static void InstallNode(Action<string> progress) {
            string arch = (Environment.GetEnvironmentVariable("PROCESSOR_ARCHITEW6432") ?? Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE") ?? "").ToUpperInvariant() == "ARM64" ? "arm64" : "x64";
            progress("Finding the current Node.js LTS version…");
            string version;
            using (var client = Client()) {
                var list = (object[])new JavaScriptSerializer { MaxJsonLength = 20000000 }.DeserializeObject(client.DownloadString("https://nodejs.org/dist/index.json"));
                var release = list.Cast<Dictionary<string, object>>().First(r => !(r["lts"] is bool) && ((IEnumerable)r["files"]).Cast<object>().Contains("win-" + arch + "-zip"));
                version = (string)release["version"];
            }
            string name = "node-" + version + "-win-" + arch;
            string expected;
            using (var client = Client()) {
                string sums = client.DownloadString("https://nodejs.org/dist/" + version + "/SHASUMS256.txt");
                expected = sums.Split('\n').Select(l => l.Trim()).First(l => l.EndsWith("  " + name + ".zip")).Split(' ')[0];
            }
            Directory.CreateDirectory(RuntimeDir);
            string zip = Path.Combine(RuntimeDir, name + ".zip.download");
            string staging = Path.Combine(RuntimeDir, "node-" + Guid.NewGuid().ToString("N"));
            try {
                using (var client = Client()) {
                    client.DownloadProgressChanged += (s, e) => progress("Downloading Node.js " + version + "… " + e.ProgressPercentage + "%");
                    client.DownloadFileTaskAsync(new Uri("https://nodejs.org/dist/" + version + "/" + name + ".zip"), zip).Wait();
                }
                progress("Checking the download…");
                string actual;
                using (var sha = SHA256.Create()) using (var stream = File.OpenRead(zip))
                    actual = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                if (actual != expected.ToLowerInvariant()) throw new InvalidDataException("The Node.js download failed its security check. Please try again.");
                progress("Unpacking Node.js…");
                ZipFile.ExtractToDirectory(zip, staging);
                string inner = Path.Combine(staging, name);
                if (!File.Exists(Path.Combine(inner, "node.exe"))) throw new InvalidDataException("The Node.js download is incomplete.");
                if (Directory.Exists(NodeDir)) { string old = NodeDir + "-old-" + Guid.NewGuid().ToString("N"); Directory.Move(NodeDir, old); try { Directory.Delete(old, true); } catch { } }
                Directory.Move(inner, NodeDir);
                UseBundledRuntime();
                progress("Node.js " + version + " installed.");
            } finally {
                try { if (File.Exists(zip)) File.Delete(zip); } catch { }
                try { if (Directory.Exists(staging)) Directory.Delete(staging, true); } catch { }
            }
        }

        internal static void InstallCodex(Action<string> progress) {
            string node = NodeExe();
            if (node == null) throw new InvalidOperationException("Node.js is needed first.");
            string npm = Path.Combine(Path.GetDirectoryName(node), "node_modules", "npm", "bin", "npm-cli.js");
            if (!File.Exists(npm)) throw new InvalidOperationException("npm was not found next to Node.js. Reinstall Node.js and try again.");
            Directory.CreateDirectory(CodexDir);
            progress("Installing the Codex AI engine (this can take a minute)…");
            var info = new ProcessStartInfo(node, Data.Quote(npm) + " install @openai/codex@latest --prefix " + Data.Quote(CodexDir) + " --no-audit --no-fund --loglevel=error") {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = CodexDir
            };
            using (var process = Process.Start(info)) {
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(15 * 60 * 1000)) { try { process.Kill(); } catch { } throw new TimeoutException("Installing the AI engine took too long. Check the internet connection and try again."); }
                if (process.ExitCode != 0) throw new InvalidOperationException("Installing the AI engine failed: " + (stderr.Result.Trim() != "" ? stderr.Result.Trim() : stdout.Result.Trim()).Split('\n').Last());
            }
            if (FindCodex() == null) throw new InvalidOperationException("The AI engine was installed but codex.exe was not found.");
            progress("Codex AI engine installed. Sign in once from AI worker > Sign in.");
        }

        internal static void InstallBrowser(Action<string> progress) {
            progress("Installing Google Chrome for website checks…");
            string result = Run("winget.exe", "install --id Google.Chrome -e --silent --scope user --accept-package-agreements --accept-source-agreements --disable-interactivity", 15 * 60 * 1000);
            if (FindBrowser() == null) throw new InvalidOperationException(result == null ? "Windows could not install a browser automatically. Install Microsoft Edge or Google Chrome." : "A browser was not found after installing.");
            progress("Browser installed.");
        }

        sealed class Item { public string Name, Why; public Func<bool> Present; public Action<Action<string>> Install; public TextBlock Status; }

        static List<Item> Items() {
            return new List<Item> {
                new Item { Name = "Node.js", Why = "runs the AI team and website tools", Present = () => NodeVersion() != null, Install = InstallNode },
                new Item { Name = "Codex AI engine", Why = "the AI that builds your websites", Present = () => FindCodex() != null, Install = InstallCodex },
                new Item { Name = "Vercel publishing tool", Why = "publishing your websites (the app keeps its own up-to-date copy)", Present = VercelInstalled, Install = InstallVercel },
                new Item { Name = "Web browser", Why = "real desktop and mobile checks of your websites", Present = () => FindBrowser() != null, Install = InstallBrowser }
            };
        }

        // Setup runs "Agentic Studio.exe --install-dependencies" before the app is opened for the first time.
        // No window: one line per step on standard output ("STEP …", "OK …", "FAIL …"), exit code 0 when all are ready.
        internal static int InstallAllHeadless() {
            UseBundledRuntime();
            int failed = 0;
            foreach (var item in Items()) {
                try {
                    if (item.Present()) { Console.WriteLine("OK " + item.Name + " is ready"); continue; }
                    Console.WriteLine("STEP Installing " + item.Name + "…");
                    var name = item.Name;
                    item.Install(message => Console.WriteLine("STEP " + message));
                    if (!item.Present()) throw new InvalidOperationException(name + " still was not found after installing.");
                    Console.WriteLine("OK " + item.Name + " installed");
                } catch (Exception error) {
                    failed++;
                    var inner = error is AggregateException && error.InnerException != null ? error.InnerException : error;
                    Console.WriteLine("FAIL " + item.Name + ": " + inner.Message.Replace('\n', ' '));
                    try { File.AppendAllText(Path.Combine(Root, "desktop", "error.log"), DateTime.Now.ToString("s") + " Setup install " + item.Name + ": " + inner + Environment.NewLine); } catch { }
                }
            }
            Console.Out.Flush();
            return failed == 0 ? 0 : 2;
        }

        static bool running;
        // Called when the app opens (a repair backup for Setup) and from Setup in the app. Shows a window only when something is missing.
        internal static async void EnsureAll(Window owner, bool showWhenReady = false, Action done = null) {
            if (running) return;
            running = true;
            try {
                UseBundledRuntime();
                var items = Items();
                var missing = new List<Item>();
                foreach (var item in items) if (!await Task.Run(item.Present)) missing.Add(item);
                if (missing.Count == 0 && !showWhenReady) return;

                var window = Window(owner, items, missing);
                window.Show();
                bool allGood = true;
                foreach (var item in items) {
                    if (!missing.Contains(item)) { item.Status.Text = "✔  Ready"; item.Status.Foreground = Good; continue; }
                    item.Status.Text = "⏳  Installing…"; item.Status.Foreground = Gold;
                    var status = item.Status;
                    try {
                        await Task.Run(() => item.Install(message => status.Dispatcher.BeginInvoke(new Action(() => status.Text = "⏳  " + message))));
                        status.Text = "✔  Installed"; status.Foreground = Good;
                    } catch (Exception error) {
                        allGood = false;
                        var inner = error is AggregateException && error.InnerException != null ? error.InnerException : error;
                        status.Text = "✖  " + inner.Message; status.Foreground = Bad;
                        try { File.AppendAllText(Path.Combine(Root, "desktop", "error.log"), DateTime.Now.ToString("s") + " Install " + item.Name + ": " + inner + Environment.NewLine); } catch { }
                    }
                }
                var summary = (TextBlock)window.Tag;
                summary.Text = allGood ? "Everything is ready. You can close this window." : "Some items could not be installed. Check the internet connection, then select Try again.";
                summary.Foreground = allGood ? Good : Gold;
                if (done != null) done();
            } finally { running = false; }
        }

        static SolidColorBrush B(string value) { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(value)); }
        static readonly Brush Bg = B("#242820"), PanelBrush = B("#343A29"), Line = B("#8C754B"), Muted = B("#E0D4B7"), Ink = B("#FFF0D6"), Gold = B("#F1C277"), Good = B("#99c2a8"), Bad = B("#e8a09a");

        static Window Window(Window owner, List<Item> items, List<Item> missing) {
            var window = new Window {
                Title = "Getting agenticPower ready", Width = 560, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
                Background = Bg, Foreground = Ink, WindowStartupLocation = owner != null && owner.IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen
            };
            if (owner != null && owner.IsVisible) window.Owner = owner;
            var panel = new StackPanel { Margin = new Thickness(24) };
            panel.Children.Add(new TextBlock { Text = "Getting agenticPower ready", FontSize = 22, Foreground = Ink });
            panel.Children.Add(new TextBlock { Text = missing.Count == 0 ? "Everything agenticPower needs is installed." : "agenticPower is installing what it needs. No administrator rights are needed, and your websites are not affected.",
                TextWrapping = TextWrapping.Wrap, Foreground = Muted, Margin = new Thickness(0, 6, 0, 14) });
            foreach (var item in items) {
                var card = new StackPanel();
                card.Children.Add(new TextBlock { Text = item.Name, FontSize = 15, Foreground = Ink });
                card.Children.Add(new TextBlock { Text = "For " + item.Why + ".", Foreground = Muted, FontSize = 12, TextWrapping = TextWrapping.Wrap });
                item.Status = new TextBlock { Text = missing.Contains(item) ? "Waiting…" : "✔  Ready", Foreground = missing.Contains(item) ? Muted : Good, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
                card.Children.Add(item.Status);
                panel.Children.Add(new Border { Child = card, Background = PanelBrush, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(12), Margin = new Thickness(0, 0, 0, 8) });
            }
            var summary = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Muted, Margin = new Thickness(0, 6, 0, 12), Text = "Working on it…" };
            panel.Children.Add(summary);
            var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
            var retry = new Button { Content = "Try again", Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 0) };
            retry.Click += delegate { window.Close(); EnsureAll(owner, true); };
            var close = new Button { Content = "Close", Padding = new Thickness(14, 6, 14, 6), IsCancel = true };
            close.Click += delegate { window.Close(); };
            buttons.Children.Add(retry); buttons.Children.Add(close);
            panel.Children.Add(buttons);
            window.Content = panel;
            window.Tag = summary;
            return window;
        }

        // --prereq-test <folder>: installs Node.js and the Codex engine into <folder>\runtime and reports.
        internal static string SelfTest(string folder) {
            Root = folder;
            var log = new List<string>();
            InstallNode(m => { });
            log.Add("node: " + Run(Path.Combine(NodeDir, "node.exe"), "--version", 10000));
            UseBundledRuntime();
            log.Add("path-node: " + NodeVersion());
            InstallCodex(m => { });
            log.Add("codex: " + FindCodex());
            log.Add("codex-version: " + Run(FindCodex(), "--version", 20000));
            InstallVercel(m => { });
            log.Add("vercel: " + Run(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c vercel.cmd --version", 60000));
            log.Add("vercel-path-first: " + (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';').Take(2).Any(p => p.TrimEnd('\\').Equals(VercelDir, StringComparison.OrdinalIgnoreCase)));
            log.Add("browser: " + FindBrowser());
            return String.Join(Environment.NewLine, log);
        }
    }
}
