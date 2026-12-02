using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace AgenticStudio {
    // Ready-made widgets the owner fills in with a form (no code): popup, announcement bar, floating button
    // (site-wide singletons placed in <body>), info box and video (added to the page content).
    internal static class Widgets {
        internal static readonly string[] Kinds = { "popup", "bar", "floating", "infobox", "video" };
        internal static readonly Dictionary<string, string> Colors = new Dictionary<string, string> {
            {"Red", "#c8262f"}, {"Gold", "#d99a00"}, {"Green", "#16a34a"}, {"Blue", "#2563eb"}, {"Purple", "#7c3aed"}, {"Black", "#111827"} };
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        static string E(string s) { return WebUtility.HtmlEncode((s ?? "").Trim()); }
        static string Start(string kind) { return "<!-- agentic:widget-" + kind + ":start -->"; }
        static string End(string kind) { return "<!-- agentic:widget-" + kind + ":end -->"; }
        internal static bool SiteWide(string kind) { return kind == "popup" || kind == "bar" || kind == "floating"; }
        static string Get(Dictionary<string, string> d, string key, string fallback = "") { string v; return d != null && d.TryGetValue(key, out v) && v != null ? v : fallback; }
        static string Link(string value, string label) {
            string v = (value ?? "").Trim();
            if (v == "") return "";
            if (v.Any(Char.IsControl) || Regex.IsMatch(v, @"^[a-z][a-z0-9+.-]*:", RegexOptions.IgnoreCase) && !Regex.IsMatch(v, @"^(https?://|mailto:|tel:)", RegexOptions.IgnoreCase))
                throw new InvalidOperationException("Use a website address (https://…) or a page on this site (/page/) for " + label + ".");
            return E(v);
        }
        static string Color(Dictionary<string, string> d) { string c = Get(d, "color", "Red"); string hex; return Colors.TryGetValue(c, out hex) ? hex : "#c8262f"; }

        internal static Dictionary<string, string> Read(string html, string kind) {
            int a = html.IndexOf(Start(kind), StringComparison.Ordinal), b = html.IndexOf(End(kind), StringComparison.Ordinal);
            if (a < 0 || b < a) return null;
            var m = Regex.Match(html.Substring(a, b - a), @"data-agentic-widget=""([^""]*)""");
            try { return m.Success ? Json.Deserialize<Dictionary<string, string>>(WebUtility.HtmlDecode(m.Groups[1].Value)) : null; } catch { return null; }
        }

        internal static string Remove(string html, string kind) {
            int a, b;
            while ((a = html.IndexOf(Start(kind), StringComparison.Ordinal)) >= 0 && (b = html.IndexOf(End(kind), a, StringComparison.Ordinal)) > a) {
                int stop = b + End(kind).Length;
                if (stop < html.Length && html[stop] == '\n') stop++;
                html = html.Remove(a, stop - a);
            }
            return html;
        }

        internal static string Build(string kind, Dictionary<string, string> d) {
            string data = E(Json.Serialize(d)), color = Color(d);
            var s = new StringBuilder(Start(kind));
            switch (kind) {
                case "popup": {
                    string title = Get(d, "title"), text = Get(d, "text");
                    if (title.Trim() == "" || text.Trim() == "") throw new InvalidOperationException("A popup needs a title and a message.");
                    int delay; if (!Int32.TryParse(Get(d, "delay", "8"), out delay) || delay < 0 || delay > 120) delay = 8;
                    string key = Math.Abs((title + "|" + text).GetHashCode()).ToString();
                    string image = Get(d, "image").Trim(), cta = Get(d, "button").Trim(), href = Link(Get(d, "link"), "the popup button");
                    s.Append("<div class=\"agentic-popup\" data-agentic-widget=\"" + data + "\" data-agentic-key=\"" + key + "\" data-once=\"" + (Get(d, "once", "1") == "1" ? "1" : "0") + "\" data-delay=\"" + delay +
                        "\" role=\"dialog\" aria-modal=\"true\" aria-labelledby=\"agentic-popup-title\" style=\"position:fixed;inset:0;z-index:9999;display:none;align-items:center;justify-content:center;background:rgba(0,0,0,.55);padding:1rem\">");
                    s.Append("<div style=\"background:#fff;color:#1c1f26;max-width:26rem;width:100%;border-radius:14px;padding:1.4rem;box-shadow:0 20px 60px rgba(0,0,0,.35);position:relative;max-height:90vh;overflow:auto\">");
                    s.Append("<button type=\"button\" class=\"agentic-popup-close\" aria-label=\"Close\" style=\"position:absolute;top:.4rem;right:.6rem;border:0;background:none;font-size:1.7rem;line-height:1;cursor:pointer;color:inherit\">×</button>");
                    if (image != "") s.Append("<img src=\"" + Link(image, "the popup image") + "\" alt=\"" + E(Get(d, "alt", title)) + "\" style=\"display:block;width:100%;height:auto;border-radius:10px;margin:0 0 .9rem\">");
                    s.Append("<h2 id=\"agentic-popup-title\" style=\"margin:.2rem 1.6rem .5rem 0;font-size:1.35rem;line-height:1.25\">" + E(title) + "</h2>");
                    s.Append("<p style=\"margin:0 0 1rem;line-height:1.55\">" + E(text) + "</p>");
                    if (cta != "" && href != "") s.Append("<a href=\"" + href + "\" class=\"agentic-popup-cta\" style=\"display:inline-block;background:" + color + ";color:#fff;padding:.7rem 1.2rem;border-radius:.5rem;font-weight:700;text-decoration:none\">" + E(cta) + "</a>");
                    s.Append("</div></div>");
                    s.Append("<script>(function(){var p=document.querySelector('.agentic-popup');if(!p)return;var key='agentic-popup-'+p.getAttribute('data-agentic-key');var once=p.getAttribute('data-once')==='1';try{if(once&&localStorage.getItem(key))return;}catch(e){}" +
                        "function esc(e){if(e.key==='Escape')close();}function close(){p.style.display='none';document.removeEventListener('keydown',esc);try{localStorage.setItem(key,'1');}catch(e){}}" +
                        "setTimeout(function(){p.style.display='flex';document.addEventListener('keydown',esc);var b=p.querySelector('.agentic-popup-close');if(b)b.focus();},(parseInt(p.getAttribute('data-delay'),10)||0)*1000);" +
                        "p.addEventListener('click',function(e){if(e.target===p||(e.target.closest&&e.target.closest('.agentic-popup-close')))close();});})();</script>");
                    break;
                }
                case "bar": {
                    string text = Get(d, "text");
                    if (text.Trim() == "") throw new InvalidOperationException("The announcement bar needs a message.");
                    string label = Get(d, "button").Trim(), href = Link(Get(d, "link"), "the announcement link");
                    s.Append("<div class=\"agentic-announcement\" data-agentic-widget=\"" + data + "\" role=\"region\" aria-label=\"Announcement\" style=\"background:" + color + ";color:#fff;text-align:center;padding:.55rem 2.6rem .55rem 1rem;font-size:.95rem;line-height:1.45;position:relative;z-index:50\">");
                    s.Append("<span>" + E(text) + "</span>");
                    if (label != "" && href != "") s.Append(" <a href=\"" + href + "\" style=\"color:inherit;font-weight:700;text-decoration:underline;margin-left:.35rem\">" + E(label) + "</a>");
                    s.Append("<button type=\"button\" aria-label=\"Close announcement\" onclick=\"this.parentNode.style.display='none';try{sessionStorage.setItem('agentic-bar','1')}catch(e){}\" style=\"position:absolute;right:.5rem;top:50%;transform:translateY(-50%);border:0;background:none;color:inherit;font-size:1.3rem;cursor:pointer\">×</button></div>");
                    s.Append("<script>try{if(sessionStorage.getItem('agentic-bar')){var b=document.querySelector('.agentic-announcement');if(b)b.style.display='none';}}catch(e){}</script>");
                    break;
                }
                case "floating": {
                    string label = Get(d, "button").Trim(), href = Link(Get(d, "link"), "the floating button");
                    if (label == "" || href == "") throw new InvalidOperationException("The floating button needs a label and a link.");
                    string side = Get(d, "side", "right") == "left" ? "left" : "right";
                    s.Append("<a class=\"agentic-floating\" data-agentic-widget=\"" + data + "\" href=\"" + href + "\" style=\"position:fixed;" + side + ":1rem;bottom:1rem;z-index:9998;background:" + color + ";color:#fff;padding:.8rem 1.2rem;border-radius:999px;font-weight:700;box-shadow:0 8px 24px rgba(0,0,0,.25);text-decoration:none;font-size:1rem\">" + E(label) + "</a>");
                    break;
                }
                case "infobox": {
                    string text = Get(d, "text");
                    if (text.Trim() == "") throw new InvalidOperationException("The info box needs some text.");
                    string style = Get(d, "style", "Tip");
                    string border = style == "Warning" ? "#d97706" : style == "Note" ? "#2563eb" : "#16a34a", icon = style == "Warning" ? "⚠" : style == "Note" ? "ℹ" : "💡";
                    s.Append("<aside class=\"agentic-infobox\" data-agentic-widget=\"" + data + "\" style=\"width:calc(100% - 2rem);max-width:65ch;margin:1.5rem auto;border-left:5px solid " + border + ";background:rgba(127,127,127,.08);padding:.9rem 1.1rem;border-radius:8px\">");
                    string title = Get(d, "title").Trim();
                    if (title != "") s.Append("<p style=\"margin:0 0 .35rem\"><strong>" + icon + " " + E(title) + "</strong></p>");
                    s.Append("<p style=\"margin:0;line-height:1.55\">" + (title == "" ? icon + " " : "") + E(text) + "</p></aside>");
                    break;
                }
                case "video": {
                    var id = Regex.Match(Get(d, "url"), @"(?:youtube\.com/(?:watch\?(?:.*&)?v=|embed/|shorts/)|youtu\.be/)([A-Za-z0-9_-]{11})");
                    if (!id.Success) throw new InvalidOperationException("Paste a YouTube video link, e.g. https://www.youtube.com/watch?v=…");
                    string title = Get(d, "title", "Video").Trim();
                    s.Append("<figure class=\"agentic-video\" data-agentic-widget=\"" + data + "\" style=\"width:calc(100% - 2rem);max-width:65ch;margin:1.5rem auto\"><div style=\"position:relative;padding-top:56.25%;border-radius:10px;overflow:hidden;background:#000\">");
                    s.Append("<iframe src=\"https://www.youtube-nocookie.com/embed/" + id.Groups[1].Value + "\" title=\"" + E(title) + "\" loading=\"lazy\" allow=\"accelerometer; encrypted-media; gyroscope; picture-in-picture\" allowfullscreen style=\"position:absolute;inset:0;width:100%;height:100%;border:0\"></iframe></div>");
                    if (title != "" && title != "Video") s.Append("<figcaption style=\"font-size:.9rem;opacity:.8;margin-top:.4rem\">" + E(title) + "</figcaption>");
                    s.Append("</figure>");
                    break;
                }
                default: throw new InvalidOperationException("Unknown widget.");
            }
            return s.Append(End(kind)).ToString();
        }

        // Site-wide widgets replace their previous copy; content widgets are added after the page content.
        internal static string Apply(string html, string kind, Dictionary<string, string> d) {
            string block = Build(kind, d);
            if (SiteWide(kind)) {
                html = Remove(html, kind);
                if (kind == "bar") {
                    var body = Regex.Match(html, @"<body\b[^>]*>", RegexOptions.IgnoreCase);
                    if (!body.Success) throw new InvalidOperationException("This page has no body for the announcement bar.");
                    return html.Insert(body.Index + body.Length, block + "\n");
                }
                int close = html.LastIndexOf("</body", StringComparison.OrdinalIgnoreCase);
                if (close < 0) throw new InvalidOperationException("This page has no body for the widget.");
                return html.Insert(close, block + "\n");
            }
            int main = html.LastIndexOf("</main", StringComparison.OrdinalIgnoreCase);
            if (main < 0) main = html.LastIndexOf("</body", StringComparison.OrdinalIgnoreCase);
            if (main < 0) throw new InvalidOperationException("This page has no main content area for the widget.");
            // Content widgets can repeat, so give each its own markers.
            string unique = block.Replace(Start(kind), "<!-- agentic:widget-" + kind + "-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ":start -->")
                                 .Replace(End(kind), "<!-- agentic:widget-" + kind + "-x:end -->");
            return html.Insert(main, unique + "\n");
        }

        internal static string SelfCheck() {
            string page = "<html><body><header>H</header><main><h1>T</h1></main><footer>F</footer></body></html>";
            var popup = new Dictionary<string, string> { {"title", "Free GCash"}, {"text", "Claim today & save."}, {"button", "Get it"}, {"link", "/sign-up/"}, {"delay", "5"}, {"once", "1"}, {"color", "Red"} };
            string withPopup = Apply(page, "popup", popup);
            if (!withPopup.Contains("role=\"dialog\" aria-modal=\"true\"") || !withPopup.Contains("Claim today &amp; save.") || !withPopup.Contains("href=\"/sign-up/\"") ||
                !withPopup.Contains("data-delay=\"5\"") || Read(withPopup, "popup")["title"] != "Free GCash" || withPopup.IndexOf("agentic-popup") > withPopup.IndexOf("</body>"))
                throw new Exception("Popup widget is wrong.");
            if (Apply(withPopup, "popup", popup) != withPopup) throw new Exception("Saving the same popup twice changed the page.");
            string withBar = Apply(withPopup, "bar", new Dictionary<string, string> { {"text", "New posts every week"}, {"button", "Read"}, {"link", "/blog/"}, {"color", "Blue"} });
            if (!withBar.Contains("<body><!-- agentic:widget-bar:start --><div class=\"agentic-announcement\"")) throw new Exception("Announcement bar is not at the top.");
            if (Apply(withBar, "bar", Read(withBar, "bar")) != withBar) throw new Exception("Saving the same announcement bar twice changed the page.");
            string withFloat = Apply(withBar, "floating", new Dictionary<string, string> { {"button", "Sign up"}, {"link", "https://example.com/join"}, {"side", "left"} });
            if (!withFloat.Contains("position:fixed;left:1rem;bottom:1rem")) throw new Exception("Floating button is wrong.");
            string withInfo = Apply(withFloat, "infobox", new Dictionary<string, string> { {"style", "Warning"}, {"title", "Play responsibly"}, {"text", "Set a budget."} });
            if (!withInfo.Contains("⚠ Play responsibly") || withInfo.IndexOf("agentic-infobox") > withInfo.IndexOf("</main>")) throw new Exception("Info box is wrong.");
            string withVideo = Apply(withInfo, "video", new Dictionary<string, string> { {"url", "https://youtu.be/dQw4w9WgXcQ"}, {"title", "How to sign up"} });
            if (!withVideo.Contains("youtube-nocookie.com/embed/dQw4w9WgXcQ")) throw new Exception("Video widget is wrong.");
            if (Remove(Remove(Remove(withVideo, "popup"), "bar"), "floating").Contains("agentic-popup") || Remove(withVideo, "bar").Contains("agentic-announcement"))
                throw new Exception("Removing site-wide widgets failed.");
            try { Apply(page, "floating", new Dictionary<string, string> { {"button", "X"}, {"link", "javascript:alert(1)"} }); throw new Exception("Accepted a script link."); }
            catch (InvalidOperationException) { }
            return "PASS: widgets";
        }
    }
}
