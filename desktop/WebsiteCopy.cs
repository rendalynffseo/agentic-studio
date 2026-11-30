using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AgenticStudio {
    // One shared website folder per domain. Every task for the domain edits and deploys this folder,
    // and a finished task only brings in the files it actually added or changed.
    internal static class WebsiteCopy {
        internal const string BaselineFile = "website-baseline.json";
        internal const string AppliedFile = "website-applied.json";

        internal sealed class Change {
            internal string Path, Kind, Note;
            internal bool Apply;
        }

        internal static string Folder(string root, string domain) {
            return System.IO.Path.Combine(root, "sites", Regex.Replace(domain.ToLowerInvariant(), @"[^a-z0-9.-]", "-") + "-website");
        }

        static string Relative(string root, string file) {
            return file.Substring(root.Length + 1).Replace('\\', '/');
        }

        static string Hash(string file) {
            using (var sha = SHA1.Create())
            using (var stream = File.OpenRead(file))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        internal static Dictionary<string, string> Manifest(string folder) {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (folder == null || !Directory.Exists(folder)) return result;
            foreach (string file in SiteEditor.SiteFiles(folder)) result[Relative(folder, file)] = Hash(file);
            return result;
        }

        internal static string Fingerprint(Dictionary<string, string> manifest) {
            string joined = String.Join("\n", manifest.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase).Select(pair => pair.Key + "=" + pair.Value));
            using (var sha = SHA1.Create())
                return BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(joined))).Replace("-", "").ToLowerInvariant();
        }

        // Create the shared folder from every existing copy of the website: for each file the most recently
        // changed version wins, so edits made in any task are kept. Returns file -> source folder.
        internal static Dictionary<string, string> Seed(string folder, IEnumerable<string> sources) {
            var newest = new Dictionary<string, Tuple<string, DateTime, string>>(StringComparer.OrdinalIgnoreCase);
            foreach (string source in sources.Where(s => s != null && File.Exists(System.IO.Path.Combine(s, "index.html"))).Distinct(StringComparer.OrdinalIgnoreCase))
                foreach (string file in SiteEditor.SiteFiles(source)) {
                    string relative = Relative(source, file);
                    DateTime changed = File.GetLastWriteTimeUtc(file);
                    Tuple<string, DateTime, string> current;
                    if (!newest.TryGetValue(relative, out current) || changed > current.Item2)
                        newest[relative] = Tuple.Create(file, changed, source);
                }
            if (!newest.ContainsKey("index.html")) throw new IOException("No existing copy of this website has an index.html.");
            string parent = System.IO.Path.GetDirectoryName(folder);
            Directory.CreateDirectory(parent);
            string staging = System.IO.Path.Combine(parent, ".website-" + Guid.NewGuid().ToString("N"));
            try {
                foreach (var pair in newest) {
                    string output = System.IO.Path.Combine(staging, pair.Key.Replace('/', '\\'));
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(output));
                    File.Copy(pair.Value.Item1, output);
                }
                Directory.Move(staging, folder);
            } finally {
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
            }
            return newest.ToDictionary(pair => pair.Key, pair => pair.Value.Item3, StringComparer.OrdinalIgnoreCase);
        }

        // Files a task normally owns: blog pages, sitemaps, feeds and crawler files.
        internal static bool TaskOwned(string relative, string blogPath) {
            string blog = (blogPath ?? "").Trim('/').Trim();
            if (blog == "") blog = "blog";
            return relative.StartsWith(blog + "/", StringComparison.OrdinalIgnoreCase) ||
                Regex.IsMatch(relative, @"^(sitemap[^/]*\.xml|robots\.txt|rss\.xml|feed\.xml|atom\.xml|llms[^/]*\.txt|[0-9a-f]{32}\.txt|google[0-9a-f]+\.html)$", RegexOptions.IgnoreCase);
        }

        // What a finished task would change on the shared website.
        internal static List<Change> Changes(string build, string website, Dictionary<string, string> baseline, string blogPath, bool fullBuild) {
            var changes = new List<Change>();
            var current = Manifest(website);
            foreach (var pair in Manifest(build).OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase)) {
                string relative = pair.Key, hash = pair.Value, live, before;
                if (!current.TryGetValue(relative, out live)) {
                    changes.Add(new Change { Path = relative, Kind = "New", Apply = true, Note = "New in this task" });
                    continue;
                }
                if (live == hash) continue;
                if (baseline != null) {
                    if (!baseline.TryGetValue(relative, out before))
                        changes.Add(new Change { Path = relative, Kind = "Conflict", Apply = false, Note = "Also added on your website after this task started" });
                    else if (before == hash) continue;
                    else if (before == live)
                        changes.Add(new Change { Path = relative, Kind = "Updated", Apply = true, Note = "Changed by this task" });
                    else
                        changes.Add(new Change { Path = relative, Kind = "Conflict", Apply = false, Note = "Changed by this task, and you also edited it since. Your version is kept unless you tick it" });
                    continue;
                }
                bool owned = fullBuild || TaskOwned(relative, blogPath);
                changes.Add(new Change { Path = relative, Kind = owned ? "Updated" : "Different", Apply = owned,
                    Note = owned ? "Updated by this task" : "Different from your current website. Your version is kept unless you tick it" });
            }
            return changes;
        }

        // Copy the chosen files into the website. Replaced files are backed up first.
        internal static int Apply(string build, string website, IEnumerable<string> paths, string backupRoot) {
            int count = 0;
            string backup = System.IO.Path.Combine(backupRoot, DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            foreach (string relative in paths) {
                if (relative.Contains("..")) continue;
                string source = System.IO.Path.Combine(build, relative.Replace('/', '\\'));
                string target = System.IO.Path.Combine(website, relative.Replace('/', '\\'));
                if (!File.Exists(source)) continue;
                if (File.Exists(target)) {
                    string saved = System.IO.Path.Combine(backup, relative.Replace('/', '\\'));
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(saved));
                    File.Copy(target, saved, true);
                }
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target));
                File.Copy(source, target, true);
                count++;
            }
            return count;
        }

        internal static Dictionary<string, string> ReadManifest(string file) {
            if (!File.Exists(file)) return null;
            var data = Data.Read(file);
            object files;
            if (!data.TryGetValue("files", out files) || !(files is Dictionary<string, object>)) return null;
            return ((Dictionary<string, object>)files).ToDictionary(pair => pair.Key, pair => Convert.ToString(pair.Value), StringComparer.OrdinalIgnoreCase);
        }

        internal static void SaveBaseline(string jobDirectory, string website) {
            Directory.CreateDirectory(System.IO.Path.Combine(jobDirectory, "artifacts"));
            Data.Save(System.IO.Path.Combine(jobDirectory, "artifacts", BaselineFile), new Dictionary<string, object> {
                {"website", website}, {"saved_at", DateTime.UtcNow.ToString("o")},
                {"files", Manifest(website).ToDictionary(pair => pair.Key, pair => (object)pair.Value)}
            });
        }

        internal static bool AlreadyApplied(string jobDirectory, string build) {
            string file = System.IO.Path.Combine(jobDirectory, "artifacts", AppliedFile);
            return File.Exists(file) && Data.Get(Data.Read(file), "build_fingerprint") == Fingerprint(Manifest(build));
        }

        internal static void MarkApplied(string jobDirectory, string build, string decision, IEnumerable<string> files) {
            Directory.CreateDirectory(System.IO.Path.Combine(jobDirectory, "artifacts"));
            Data.Save(System.IO.Path.Combine(jobDirectory, "artifacts", AppliedFile), new Dictionary<string, object> {
                {"build_fingerprint", Fingerprint(Manifest(build))}, {"decision", decision},
                {"at", DateTime.UtcNow.ToString("o")}, {"files", files.ToArray()}
            });
        }

        // Review dialog: returns true when the user applied (or skipped) the task's changes, false when cancelled.
        internal static bool Review(Window owner, string taskName, string domain, List<Change> changes,
            Func<string, Action, Button> button, Brush panel, Brush ink, Brush muted, out List<string> chosen) {
            chosen = new List<string>();
            var picked = new List<string>();
            var window = new Window { Title = "Update " + domain, Owner = owner, Width = 680, Height = 620, MinHeight = 360,
                MaxHeight = SystemParameters.WorkArea.Height - 35, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = panel, Foreground = ink };
            var layout = new DockPanel { Margin = new Thickness(22) };
            window.Content = layout;
            var top = new StackPanel();
            DockPanel.SetDock(top, Dock.Top);
            layout.Children.Add(top);
            top.Children.Add(new TextBlock { Text = "Bring this task's changes into " + domain, FontSize = 21, Foreground = ink, TextWrapping = TextWrapping.Wrap });
            top.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = muted, Margin = new Thickness(0, 8, 0, 12),
                Text = "\"" + taskName + "\" is finished. All tasks for " + domain + " share one website, so only the ticked files are copied in. " +
                    "Everything else, including your own edits, stays as it is. Replaced files are backed up first." });
            var bottom = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
            DockPanel.SetDock(bottom, Dock.Bottom);
            layout.Children.Add(bottom);
            var list = new StackPanel();
            layout.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var boxes = new List<Tuple<CheckBox, Change>>();
            foreach (var group in changes.GroupBy(c => c.Apply).OrderBy(g => g.Key ? 0 : 1)) {
                list.Children.Add(new TextBlock { Text = group.Key ? "Will be updated" : "Kept as on your website (tick to replace)", FontWeight = FontWeights.SemiBold,
                    Foreground = ink, Margin = new Thickness(0, 8, 0, 6) });
                foreach (var change in group) {
                    var box = new CheckBox { IsChecked = change.Apply, Foreground = ink, Margin = new Thickness(0, 0, 0, 6),
                        Content = new TextBlock { TextWrapping = TextWrapping.Wrap, Inlines = {
                            new System.Windows.Documents.Run(PageName(change.Path)) { FontWeight = FontWeights.SemiBold },
                            new System.Windows.Documents.Run("  " + change.Note) { Foreground = muted } } } };
                    boxes.Add(Tuple.Create(box, change));
                    list.Children.Add(box);
                }
            }
            if (changes.Count == 0) list.Children.Add(new TextBlock { Text = "Nothing to update: your website already has everything from this task.", Foreground = muted, TextWrapping = TextWrapping.Wrap });
            bool? result = null;
            var row = new WrapPanel();
            var apply = button(changes.Count == 0 ? "Continue" : "Update website", delegate {
                picked.AddRange(boxes.Where(b => b.Item1.IsChecked == true).Select(b => b.Item2.Path));
                result = true; window.Close();
            });
            var skip = button("Keep website as it is", delegate { result = true; window.Close(); });
            var cancel = button("Cancel", delegate { result = false; window.Close(); });
            foreach (var b in new[] { apply, skip, cancel }) { b.Margin = new Thickness(0, 0, 8, 0); row.Children.Add(b); }
            if (changes.Count == 0) skip.Visibility = Visibility.Collapsed;
            bottom.Children.Add(row);
            window.ShowDialog();
            chosen = picked;
            return result == true;
        }

        static string PageName(string relative) {
            if (String.Equals(relative, "index.html", StringComparison.OrdinalIgnoreCase)) return "Homepage";
            if (relative.EndsWith("/index.html", StringComparison.OrdinalIgnoreCase)) return "/" + relative.Substring(0, relative.Length - 10) + "/";
            return "/" + relative;
        }
    }
}
