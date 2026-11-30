using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AgenticStudio {
    // Site-wide colors and fonts. Websites built from the template library keep their palette and fonts in
    // CSS custom properties (:root { --gold: #F5B301 }). A theme overrides those values in one managed file,
    // assets/agentic-theme.css, linked from every page, so it can be changed or reset at any time.
    internal static class SiteTheme {
        internal const string File = "assets/agentic-theme.css";
        internal sealed class Var { internal string Name, Value; internal bool IsColor, IsFont; }
        internal sealed class Preset { internal string Name; internal Dictionary<string,string> Roles; }
        internal sealed class FontChoice { internal string Name, Family, Google; }

        internal static readonly FontChoice[] Fonts = {
            new FontChoice { Name="Keep the current font" },
            new FontChoice { Name="Inter (clean, modern)", Family="\"Inter\", system-ui, sans-serif", Google="Inter:wght@400;500;600;700;800" },
            new FontChoice { Name="Poppins (rounded, friendly)", Family="\"Poppins\", system-ui, sans-serif", Google="Poppins:wght@400;500;600;700;800" },
            new FontChoice { Name="Montserrat (bold, geometric)", Family="\"Montserrat\", system-ui, sans-serif", Google="Montserrat:wght@400;500;600;700;800" },
            new FontChoice { Name="Nunito (soft, easy to read)", Family="\"Nunito\", system-ui, sans-serif", Google="Nunito:wght@400;600;700;800" },
            new FontChoice { Name="Roboto (neutral, familiar)", Family="\"Roboto\", system-ui, sans-serif", Google="Roboto:wght@400;500;700;900" },
            new FontChoice { Name="Lora (classic serif)", Family="\"Lora\", Georgia, serif", Google="Lora:wght@400;500;600;700" },
            new FontChoice { Name="Playfair Display (elegant serif)", Family="\"Playfair Display\", Georgia, serif", Google="Playfair+Display:wght@400;600;700;800" },
        };

        static Dictionary<string,string> R(string bg,string surface,string text,string muted,string border,string accent,string accent2) {
            return new Dictionary<string,string>{{"bg",bg},{"surface",surface},{"text",text},{"muted",muted},{"border",border},{"accent",accent},{"accent2",accent2}};
        }
        internal static readonly Preset[] Presets = {
            new Preset { Name="Black & gold", Roles=R("#0B0D12","#161A22","#F1F3F7","#9AA3B2","#2A3140","#F5B301","#E0483E") },
            new Preset { Name="Red & gold", Roles=R("#0C0C0C","#1C1917","#F7F5F2","#BDB5AE","#3A3330","#C8262F","#F0C94B") },
            new Preset { Name="Royal purple", Roles=R("#120B1F","#1E1433","#F4EFFC","#B6A8CC","#35284D","#8B5CF6","#F5C451") },
            new Preset { Name="Teal glow", Roles=R("#061417","#0D2328","#E9F7F7","#93B4B6","#1D3B40","#14B8A6","#FACC15") },
            new Preset { Name="Emerald lobby", Roles=R("#07130D","#0F2218","#ECF8F1","#97B5A4","#1E3A2B","#22C55E","#F5B301") },
            new Preset { Name="Rose lounge", Roles=R("#170B10","#26131B","#FBEFF3","#C7A3AF","#432430","#F43F5E","#FBBF24") },
            new Preset { Name="Ocean blue", Roles=R("#07101F","#0F1C33","#EEF4FF","#9DB0CC","#22324F","#3B82F6","#22D3EE") },
            new Preset { Name="Light & clean", Roles=R("#F8F7F4","#FFFFFF","#1C1F26","#5E6573","#E2E0DA","#C2410C","#0E7490") },
            new Preset { Name="Light sky", Roles=R("#F2F7FD","#FFFFFF","#10213A","#55657E","#D6E2F0","#2563EB","#F59E0B") },
        };

        static readonly Regex ColorValue = new Regex(@"^\s*(#[0-9a-fA-F]{3,8}|rgba?\([^)]*\))\s*$");

        // Stylesheets linked from the homepage, in order (local files only).
        internal static List<string> Stylesheets(string root) {
            var list = new List<string>();
            string home = Path.Combine(root, "index.html");
            if (!System.IO.File.Exists(home)) return list;
            foreach (Match m in Regex.Matches(System.IO.File.ReadAllText(home), @"<link\b[^>]*rel=[""']?stylesheet[^>]*>", RegexOptions.IgnoreCase)) {
                var href = Regex.Match(m.Value, @"href=[""']([^""']+)[""']", RegexOptions.IgnoreCase);
                if (!href.Success) continue;
                string path = href.Groups[1].Value.Split('?', '#')[0];
                if (!path.StartsWith("/") || path.StartsWith("//") || path.TrimStart('/') == File) continue;
                string full = Path.GetFullPath(Path.Combine(root, path.TrimStart('/').Replace('/', '\\')));
                if (full.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(full)) list.Add(full);
            }
            return list;
        }

        // The site's own :root variables (first definition wins), with the current theme's values applied on top.
        internal static List<Var> Variables(string root) {
            var vars = new List<Var>();
            foreach (string css in Stylesheets(root)) {
                string text = Regex.Replace(System.IO.File.ReadAllText(css), @"/\*[\s\S]*?\*/", "");
                foreach (Match block in Regex.Matches(text, @":root\s*\{([^}]*)\}"))
                    foreach (Match d in Regex.Matches(block.Groups[1].Value, @"(--[A-Za-z0-9_-]+)\s*:\s*([^;]+);?")) {
                        string name = d.Groups[1].Value, value = d.Groups[2].Value.Trim();
                        if (vars.Any(v => v.Name == name)) continue;
                        vars.Add(new Var { Name = name, Value = value, IsColor = ColorValue.IsMatch(value),
                            IsFont = !name.Contains("mono") && Regex.IsMatch(value, @"(sans-serif|serif|system-ui|var\(--(font|display|body)\))", RegexOptions.IgnoreCase) && !value.StartsWith("var(") });
                    }
            }
            return vars;
        }

        internal sealed class Saved { public Dictionary<string,string> vars { get; set; } public string font { get; set; } public string preset { get; set; } }
        internal static Saved Current(string root) {
            string path = Path.Combine(root, File.Replace('/', '\\'));
            if (!System.IO.File.Exists(path)) return new Saved { vars = new Dictionary<string,string>(), font = "" };
            var m = Regex.Match(System.IO.File.ReadAllText(path), @"/\* agentic-theme (\{.*?\}) \*/");
            try { var saved = new JavaScriptSerializer().Deserialize<Saved>(m.Groups[1].Value); if (saved.vars == null) saved.vars = new Dictionary<string,string>(); return saved; }
            catch { return new Saved { vars = new Dictionary<string,string>(), font = "" }; }
        }

        // ---- Colors ----
        internal static bool TryColor(string value, out Color color) {
            color = Colors.Transparent;
            value = (value ?? "").Trim();
            var rgb = Regex.Match(value, @"^rgba?\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)");
            if (rgb.Success) { color = Color.FromRgb((byte)Math.Min(255, int.Parse(rgb.Groups[1].Value)), (byte)Math.Min(255, int.Parse(rgb.Groups[2].Value)), (byte)Math.Min(255, int.Parse(rgb.Groups[3].Value))); return true; }
            if (!Regex.IsMatch(value, @"^#([0-9a-fA-F]{3}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$")) return false;
            try { color = (Color)ColorConverter.ConvertFromString(value.Length == 9 ? "#" + value.Substring(7, 2) + value.Substring(1, 6) : value); return true; } catch { return false; }
        }
        internal static string Hex(Color c) { return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2"); }
        static Color Mix(Color a, Color b, double t) {
            return Color.FromRgb((byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));
        }
        static double Luminance(Color c) { return (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255; }

        static string Family(string name) {
            string n = name.TrimStart('-').ToLowerInvariant();
            return Regex.Replace(n, @"-(soft|light|lighter|deep|dark|darker|hover|active|2|3|rgb|grad|glow|muted|strong|weak|alt|on)$", "");
        }
        static readonly Regex Status = new Regex(@"^(green|red|success|danger|error|warning|warn|info|ok|bad)$");
        static string Role(string name, List<string> accentFamilies) {
            string n = name.TrimStart('-').ToLowerInvariant(), f = Family(name);
            if (Regex.IsMatch(n, @"^on-|-on$|^on$")) return "on-accent";
            if (Regex.IsMatch(f, @"^(bg|background|ink|page|base|canvas|body-bg)$")) return "bg";
            if (Regex.IsMatch(f, @"^(panel|surface|card|raised|elevated|bg-2|ink-2)$") || n == "ink-2" || n == "bg-2") return "surface";
            if (Regex.IsMatch(f, @"^(text|body-text|fg|foreground|heading|title|copy)$")) return "text";
            if (Regex.IsMatch(f, @"^(muted|subtle|secondary-text|caption)$")) return "muted";
            if (Regex.IsMatch(f, @"^(line|border|divider|rule|outline|stroke)$")) return "border";
            if (f == "focus") return "accent2";
            int index = accentFamilies.IndexOf(f);
            return index == 0 ? "accent" : index == 1 ? "accent2" : null;
        }

        // Colors a preset gives each variable; shades (-soft, -deep, -hover, -2 ...) follow their base color.
        internal static Dictionary<string,string> PresetValues(List<Var> vars, Preset preset) {
            var families = vars.Where(v => v.IsColor).Select(v => Family(v.Name)).Distinct()
                .Where(f => !f.StartsWith("on-") && !Regex.IsMatch(f, @"^(bg|background|ink|page|base|canvas|body-bg|panel|surface|card|raised|elevated|text|body-text|fg|foreground|heading|title|copy|muted|subtle|line|border|divider|rule|outline|stroke|focus|shadow|overlay|white|black)$")).ToList();
            // A status-like name (red, green ...) is a brand color only when it has shades (hover, dark, gradient ...).
            var accents = families.Where(f => !Status.IsMatch(f) ||
                vars.Any(v => v.Name.TrimStart('-').ToLowerInvariant() != f && Family(v.Name) == f)).ToList();
            var result = new Dictionary<string,string>();
            Color accent; TryColor(preset.Roles["accent"], out accent);
            foreach (var v in vars.Where(v => v.IsColor)) {
                string role = Role(v.Name, accents);
                if (role == null) continue;
                Color baseColor;
                if (role == "on-accent") { result[v.Name] = Luminance(accent) > 0.55 ? "#0B0D12" : "#FFFFFF"; continue; }
                if (!TryColor(preset.Roles[role], out baseColor)) continue;
                string n = v.Name.ToLowerInvariant();
                bool lightBg; Color bg; TryColor(preset.Roles["bg"], out bg); lightBg = Luminance(bg) > 0.5;
                Color c = baseColor;
                if (Regex.IsMatch(n, @"-(soft|light|lighter|glow)$")) c = Mix(baseColor, Colors.White, 0.35);
                else if (Regex.IsMatch(n, @"-(deep|dark|darker|hover|active|strong)$")) c = Mix(baseColor, Colors.Black, 0.2);
                else if (Regex.IsMatch(n, @"-(2|alt)$")) c = Mix(baseColor, lightBg ? Colors.Black : Colors.White, role == "text" || role == "muted" ? -0.0 + 0.12 : 0.04);
                result[v.Name] = Hex(c);
            }
            return result;
        }

        // Write the managed theme file and link it from every page. Empty changes and no font = reset.
        internal static int Apply(string root, Dictionary<string,string> values, FontChoice font, string presetName) {
            var vars = Variables(root);
            var changed = values.Where(p => vars.Any(v => v.Name == p.Key) && !String.IsNullOrWhiteSpace(p.Value)).ToDictionary(p => p.Key, p => p.Value.Trim());
            bool useFont = font != null && font.Family != null;
            string path = Path.Combine(root, File.Replace('/', '\\'));
            if (changed.Count == 0 && !useFont) return Reset(root);
            // Keep dependent values in step: --x-rgb triplets and gradients/other vars that reused an old color.
            var oldToNew = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in changed) {
                var original = vars.First(v => v.Name == p.Key);
                Color oldColor, newColor;
                if (TryColor(original.Value, out oldColor) && TryColor(p.Value, out newColor)) oldToNew[Hex(oldColor)] = Hex(newColor);
            }
            var output = new Dictionary<string,string>(changed);
            foreach (var v in vars.Where(v => !changed.ContainsKey(v.Name))) {
                if (v.Name.EndsWith("-rgb") && changed.ContainsKey(v.Name.Substring(0, v.Name.Length - 4))) {
                    Color c; if (TryColor(changed[v.Name.Substring(0, v.Name.Length - 4)], out c)) output[v.Name] = c.R + "," + c.G + "," + c.B;
                    continue;
                }
                if (v.IsColor || oldToNew.Count == 0) continue;
                string replaced = Regex.Replace(v.Value, @"#[0-9a-fA-F]{6}\b|#[0-9a-fA-F]{3}\b", m => {
                    Color c; string mapped;
                    return TryColor(m.Value, out c) && oldToNew.TryGetValue(Hex(c), out mapped) ? mapped : m.Value; });
                if (replaced != v.Value) output[v.Name] = replaced;
            }
            if (useFont) foreach (var v in vars.Where(v => v.IsFont)) output[v.Name] = font.Family;
            var saved = new JavaScriptSerializer().Serialize(new { vars = changed, font = useFont ? font.Name : "", preset = presetName ?? "" });
            var css = new StringBuilder();
            if (useFont) css.Append("@import url(\"https://fonts.googleapis.com/css2?family=" + font.Google + "&display=swap\");\n");
            css.Append("/* agentic-theme " + saved.Replace("*/", "") + " */\n");
            css.Append("/* Managed by Agentic Studio (Change design > Colors & fonts). Overrides the site's own values. */\n:root {\n");
            foreach (var p in output) css.Append("  " + p.Key + ": " + p.Value.Replace(";", "").Replace("}", "") + ";\n");
            css.Append("}\n");
            if (useFont && !vars.Any(v => v.IsFont)) css.Append("body, button, input, select, textarea { font-family: " + font.Family + "; }\n");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            System.IO.File.WriteAllText(path, css.ToString());
            return LinkEverywhere(root, true);
        }

        internal static int Reset(string root) {
            string path = Path.Combine(root, File.Replace('/', '\\'));
            if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
            return LinkEverywhere(root, false);
        }

        const string LinkTag = "<link rel=\"stylesheet\" href=\"/assets/agentic-theme.css\" data-agentic-theme>";
        static int LinkEverywhere(string root, bool add) {
            int changed = 0;
            foreach (string page in SiteEditor.SiteFiles(root).Where(p => Regex.IsMatch(p, @"\.html?$", RegexOptions.IgnoreCase))) {
                string html = System.IO.File.ReadAllText(page), updated = html;
                bool has = html.Contains("data-agentic-theme");
                if (add && !has) {
                    int head = html.IndexOf("</head", StringComparison.OrdinalIgnoreCase);
                    if (head < 0) continue;
                    updated = html.Insert(head, LinkTag + "\n");
                } else if (!add && has) updated = Regex.Replace(html, @"<link\b[^>]*data-agentic-theme[^>]*>\s*", "");
                if (updated != html) { System.IO.File.WriteAllText(page, updated); changed++; }
            }
            return changed;
        }

        internal static string Friendly(string name) {
            string n = name.TrimStart('-').Replace('-', ' ').Replace('_', ' ');
            var known = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
                {"bg","Page background"},{"ink","Page background"},{"ink 2","Page background (2)"},{"panel","Panels and cards"},{"panel 2","Panels and cards (2)"},
                {"surface","Panels and cards"},{"raised","Raised panels"},{"text","Main text"},{"body text","Body text"},{"muted","Soft text"},{"muted 2","Soft text (2)"},
                {"line","Lines and borders"},{"line 2","Lines and borders (2)"},{"border","Lines and borders"},{"focus","Keyboard focus ring"},{"on gold","Text on gold buttons"}};
            string label;
            if (known.TryGetValue(n, out label)) return label;
            return CultureInfo.CurrentCulture.TextInfo.ToTitleCase(n);
        }

        internal static string SelfCheck() {
            string dir = Path.Combine(Path.GetTempPath(), "agentic-theme-" + Guid.NewGuid().ToString("N"));
            try {
                Directory.CreateDirectory(Path.Combine(dir, "assets"));
                Directory.CreateDirectory(Path.Combine(dir, "blog"));
                System.IO.File.WriteAllText(Path.Combine(dir, "assets", "style.css"), ":root{--bg:#0B0D12;--text:#EEF1F6;--gold:#F5B301;--gold-rgb:245,179,1;--gold-grad:linear-gradient(#F5B301,#000);--green:#35C08A;--font:system-ui,sans-serif;--mono:ui-monospace,monospace}");
                System.IO.File.WriteAllText(Path.Combine(dir, "index.html"), "<html><head><link rel=\"stylesheet\" href=\"/assets/style.css\"></head><body></body></html>");
                System.IO.File.WriteAllText(Path.Combine(dir, "blog", "index.html"), "<html><head><link rel=\"stylesheet\" href=\"/assets/style.css\"></head><body></body></html>");
                var vars = Variables(dir);
                if (vars.Count != 8 || !vars.First(v => v.Name == "--gold").IsColor || !vars.First(v => v.Name == "--font").IsFont || vars.First(v => v.Name == "--mono").IsFont)
                    throw new Exception("Theme variables were not read correctly.");
                var preset = PresetValues(vars, Presets.First(p => p.Name == "Royal purple"));
                if (preset["--gold"] != "#8B5CF6" || preset["--bg"] != "#120B1F" || preset.ContainsKey("--green"))
                    throw new Exception("Preset roles were not mapped correctly: " + String.Join(",", preset.Select(p => p.Key + "=" + p.Value)));
                if (Apply(dir, preset, Fonts[2], "Royal purple") != 2) throw new Exception("The theme was not linked from every page.");
                string css = System.IO.File.ReadAllText(Path.Combine(dir, "assets", "agentic-theme.css"));
                if (!css.Contains("--gold: #8B5CF6;") || !css.Contains("--gold-rgb: 139,92,246;") || !css.Contains("--gold-grad: linear-gradient(#8B5CF6,#000);") ||
                    !css.Contains("--font: \"Poppins\"") || css.Contains("--mono:") || !css.StartsWith("@import url(\"https://fonts.googleapis.com/css2?family=Poppins"))
                    throw new Exception("The theme file is wrong: " + css);
                var saved = Current(dir);
                if (saved.vars["--gold"] != "#8B5CF6" || saved.font != Fonts[2].Name || saved.preset != "Royal purple") throw new Exception("The saved theme could not be read back.");
                if (Apply(dir, preset, Fonts[2], "Royal purple") != 0) throw new Exception("Applying the same theme twice added duplicate links.");
                if (Reset(dir) != 2 || System.IO.File.Exists(Path.Combine(dir, "assets", "agentic-theme.css")) || System.IO.File.ReadAllText(Path.Combine(dir, "index.html")).Contains("agentic-theme"))
                    throw new Exception("Resetting the theme left changes behind.");
                return "PASS: site theme variables, presets, fonts, linking and reset.";
            } finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }
    }

    // "Colors & fonts" window.
    internal sealed class ThemeWindow : Window {
        readonly string root;
        readonly List<SiteTheme.Var> vars;
        readonly Dictionary<string,TextBox> boxes = new Dictionary<string,TextBox>();
        readonly Dictionary<string,Border> swatches = new Dictionary<string,Border>();
        readonly ComboBox fontPicker = new ComboBox { Margin = new Thickness(0, 6, 0, 0), MinWidth = 300, HorizontalAlignment = HorizontalAlignment.Left };
        readonly TextBlock feedback;
        string presetName = "";
        Process preview;

        internal ThemeWindow(string root, string siteName, Func<string,Action,Button> button, Brush panel, Brush ink, Brush muted, Brush gold) {
            this.root = root;
            vars = SiteTheme.Variables(root);
            var saved = SiteTheme.Current(root);
            Title = "Colors & fonts - " + siteName; Width = 720; Height = 760; MinHeight = 420;
            MaxHeight = SystemParameters.WorkArea.Height - 35;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = panel; Foreground = ink;
            var layout = new DockPanel { Margin = new Thickness(22) };
            Content = layout;
            var bottom = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
            DockPanel.SetDock(bottom, Dock.Bottom);
            layout.Children.Add(bottom);
            var body = new StackPanel();
            layout.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            body.Children.Add(Text("Colors & fonts for " + siteName, 23, ink));
            body.Children.Add(Text("Pick a ready-made theme or change single colors, choose a font, then select Apply to whole website. Preview it, and publish when you like it. Reset brings back the original design.", 12, muted));
            if (vars.Count(v => v.IsColor) == 0) {
                body.Children.Add(Text("This website's design does not use named colors, so colors cannot be changed here. Use New design template instead.", 13, gold));
            } else {
                body.Children.Add(Heading("1. Ready-made themes", ink));
                var presets = new WrapPanel();
                foreach (var preset in SiteTheme.Presets) {
                    var p = preset;
                    var chip = new StackPanel { Orientation = Orientation.Horizontal };
                    foreach (string role in new[] { "bg", "surface", "accent", "accent2", "text" }) {
                        Color c; SiteTheme.TryColor(p.Roles[role], out c);
                        chip.Children.Add(new Border { Width = 14, Height = 14, Background = new SolidColorBrush(c), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(0.5), Margin = new Thickness(0, 0, 2, 0) });
                    }
                    chip.Children.Add(new TextBlock { Text = "  " + p.Name, VerticalAlignment = VerticalAlignment.Center });
                    var b = button("", delegate { UsePreset(p); });
                    b.Content = chip; b.Margin = new Thickness(0, 0, 6, 6);
                    presets.Children.Add(b);
                }
                body.Children.Add(presets);
                body.Children.Add(Heading("2. Colors (type a color like #F5B301)", ink));
                var grid = new Grid { Margin = new Thickness(0, 4, 0, 0) };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
                int row = 0;
                foreach (var v in vars.Where(v => v.IsColor)) {
                    grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    string value = saved.vars.ContainsKey(v.Name) ? saved.vars[v.Name] : v.Value;
                    var swatch = new Border { Width = 18, Height = 18, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Center };
                    var label = new TextBlock { Text = SiteTheme.Friendly(v.Name) + "   (" + v.Name + ")", Foreground = ink, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 4, 8, 4), TextTrimming = TextTrimming.CharacterEllipsis };
                    var box = new TextBox { Text = value, Padding = new Thickness(5, 3, 5, 3), Margin = new Thickness(0, 3, 0, 3), FontFamily = new FontFamily("Consolas") };
                    string name = v.Name;
                    box.TextChanged += delegate { Paint(name); };
                    System.Windows.Automation.AutomationProperties.SetName(box, SiteTheme.Friendly(v.Name));
                    Grid.SetRow(swatch, row); Grid.SetRow(label, row); Grid.SetColumn(label, 1); Grid.SetRow(box, row); Grid.SetColumn(box, 2);
                    grid.Children.Add(swatch); grid.Children.Add(label); grid.Children.Add(box);
                    boxes[v.Name] = box; swatches[v.Name] = swatch; Paint(v.Name);
                    row++;
                }
                body.Children.Add(grid);
            }
            body.Children.Add(Heading("3. Font", ink));
            foreach (var f in SiteTheme.Fonts) fontPicker.Items.Add(f.Name);
            int current = Array.FindIndex(SiteTheme.Fonts, f => f.Name == saved.font);
            fontPicker.SelectedIndex = current < 0 ? 0 : current;
            body.Children.Add(fontPicker);
            body.Children.Add(Text("Fonts load from Google Fonts. Hard-coded colors inside some page sections may not change; check the preview.", 11, muted));
            presetName = saved.preset ?? "";

            feedback = Text("", 12, ink);
            bottom.Children.Add(feedback);
            var row2 = new WrapPanel();
            var apply = button("Apply to whole website", delegate { ApplyTheme(); });
            apply.Background = gold; apply.Foreground = panel;
            foreach (var b in new[] { apply, button("Preview in browser", async delegate { await Preview(); }),
                button("Reset to original design", delegate { ResetTheme(); }), button("Close", delegate { Close(); }) }) {
                b.Margin = new Thickness(0, 0, 8, 6); row2.Children.Add(b);
            }
            bottom.Children.Add(row2);
            Closed += delegate { StopPreview(); };
        }

        TextBlock Text(string value, double size, Brush color) { return new TextBlock { Text = value, FontSize = size, Foreground = color, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 6) }; }
        TextBlock Heading(string value, Brush color) { var t = Text(value, 15, color); t.FontWeight = FontWeights.SemiBold; t.Margin = new Thickness(0, 14, 0, 6); return t; }

        void Paint(string name) {
            Color c;
            swatches[name].Background = SiteTheme.TryColor(boxes[name].Text, out c) ? new SolidColorBrush(c) : Brushes.Transparent;
        }

        void UsePreset(SiteTheme.Preset preset) {
            foreach (var p in SiteTheme.PresetValues(vars, preset)) if (boxes.ContainsKey(p.Key)) boxes[p.Key].Text = p.Value;
            presetName = preset.Name;
            feedback.Text = "\"" + preset.Name + "\" filled in. Select Apply to whole website to use it.";
        }

        void ApplyTheme() {
            var values = new Dictionary<string,string>();
            foreach (var v in vars.Where(v => v.IsColor)) {
                string text = boxes[v.Name].Text.Trim();
                Color c;
                if (!SiteTheme.TryColor(text, out c)) { feedback.Text = "\"" + text + "\" is not a color. Use a code like #F5B301."; boxes[v.Name].Focus(); return; }
                if (!String.Equals(text, v.Value, StringComparison.OrdinalIgnoreCase)) values[v.Name] = text;
            }
            int pages = SiteTheme.Apply(root, values, SiteTheme.Fonts[Math.Max(0, fontPicker.SelectedIndex)], presetName);
            feedback.Text = "Applied to the whole website" + (pages > 0 ? " (" + pages + " pages linked)" : "") + ". Select Preview in browser to check it, then publish your changes.";
        }

        void ResetTheme() {
            SiteTheme.Reset(root);
            foreach (var v in vars.Where(v => v.IsColor)) boxes[v.Name].Text = v.Value;
            fontPicker.SelectedIndex = 0; presetName = "";
            feedback.Text = "Back to the original colors and font.";
        }

        async Task Preview() {
            try {
                StopPreview();
                var info = new ProcessStartInfo("node.exe", Data.Quote(Path.Combine(Data.Root, "scripts", "desktop-worker.mjs")) + " preview-site " + Data.Quote(root) + " index.html") {
                    WorkingDirectory = Data.Root, UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                    RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
                preview = Process.Start(info);
                var output = preview.StandardOutput.ReadLineAsync();
                byte[] data = Encoding.UTF8.GetBytes(System.IO.File.ReadAllText(Path.Combine(root, "index.html")));
                await preview.StandardInput.BaseStream.WriteAsync(data, 0, data.Length);
                preview.StandardInput.Close();
                if (await Task.WhenAny(output, Task.Delay(6000)) != output || String.IsNullOrWhiteSpace(output.Result))
                    throw new InvalidOperationException("The local preview did not start. Check that Node.js is installed.");
                var result = new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(output.Result);
                Uri url;
                if (!Uri.TryCreate(Data.Get(result, "url"), UriKind.Absolute, out url) || url.Scheme != "http" || url.Host != "127.0.0.1")
                    throw new InvalidOperationException(Data.Get(result, "message") == "" ? "The local preview link was invalid." : Data.Get(result, "message"));
                Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });
                feedback.Text = "Preview opened in your browser. Apply first if you changed something.";
            } catch (Exception error) { StopPreview(); feedback.Text = error.Message; }
        }

        void StopPreview() {
            if (preview == null) return;
            try { if (!preview.HasExited) preview.Kill(); } catch (InvalidOperationException) { }
            finally { preview.Dispose(); preview = null; }
        }
    }
}
