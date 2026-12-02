using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AgenticStudio {
    // Authorship and product/review structured data for one page. Every value comes from the owner;
    // nothing is invented. Marked-up facts are always shown visibly on the page too (Google requires it).
    internal static class SchemaTools {
        internal sealed class Author { public string name { get; set; } public string job_title { get; set; } public string url { get; set; } public string bio { get; set; } }
        internal sealed class Item {
            public string kind { get; set; }          // "product" or "app"
            public string name { get; set; }
            public string image { get; set; }
            public string brand { get; set; }
            public string description { get; set; }
            public string price { get; set; }         // "0" for free
            public string currency { get; set; }
            public string availability { get; set; }  // InStock, OutOfStock, PreOrder
            public string url { get; set; }
            public string os { get; set; }            // apps
            public string category { get; set; }      // apps: e.g. GameApplication
            public string rating { get; set; }        // editorial rating 1-5, empty = none
            public string review { get; set; }
            public string pros { get; set; }          // one per line
            public string cons { get; set; }
        }

        const string BylineStart = "<!-- agentic:byline:start -->", BylineEnd = "<!-- agentic:byline:end -->";
        const string AuthorSchemaStart = "<!-- agentic:author-schema:start -->", AuthorSchemaEnd = "<!-- agentic:author-schema:end -->";
        const string ProductsStart = "<!-- agentic:products:start -->", ProductsEnd = "<!-- agentic:products:end -->";
        const string ProductSchemaStart = "<!-- agentic:product-schema:start -->", ProductSchemaEnd = "<!-- agentic:product-schema:end -->";
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        static string E(string s) { return WebUtility.HtmlEncode(s ?? ""); }

        static string WithoutBlock(string html, string start, string end) {
            int a = html.IndexOf(start, StringComparison.Ordinal), b = html.IndexOf(end, StringComparison.Ordinal);
            if (a < 0 || b < a) return html;
            int stop = b + end.Length;
            if (stop < html.Length && html[stop] == '\n') stop++; // the line break added after head blocks
            return html.Remove(a, stop - a);
        }
        static string Script(object data) {
            return "<script type=\"application/ld+json\">" + Json.Serialize(data).Replace("</", "<\\/") + "</script>";
        }
        static string InsertInHead(string html, string block) {
            int head = html.IndexOf("</head", StringComparison.OrdinalIgnoreCase);
            if (head < 0) throw new InvalidOperationException("This page has no page head for its schema.");
            return html.Insert(head, block + "\n");
        }
        static string Canonical(string html) {
            var m = Regex.Match(html, @"<link\b[^>]*rel=[""']?canonical[""']?[^>]*>", RegexOptions.IgnoreCase);
            var href = m.Success ? Regex.Match(m.Value, @"href=[""']([^""']+)[""']", RegexOptions.IgnoreCase) : null;
            return href != null && href.Success ? WebUtility.HtmlDecode(href.Groups[1].Value) : "";
        }
        static string Absolute(string html, string url) {
            if (String.IsNullOrWhiteSpace(url)) return null;
            Uri b, u;
            if (Uri.TryCreate(url, UriKind.Absolute, out u)) return u.AbsoluteUri;
            return Uri.TryCreate(Canonical(html), UriKind.Absolute, out b) && Uri.TryCreate(b, url, out u) ? u.AbsoluteUri : null;
        }
        static string Text(string html) { return WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(html, "<[^>]+>", " "), @"\s+", " ")).Trim(); }

        static Dictionary<string, object> Person(string html, Author a) {
            var p = new Dictionary<string, object> { { "@type", "Person" }, { "name", a.name } };
            string url = Absolute(html, a.url);
            if (url != null) p["url"] = url;
            if (!String.IsNullOrWhiteSpace(a.job_title)) p["jobTitle"] = a.job_title;
            if (!String.IsNullOrWhiteSpace(a.bio)) p["description"] = a.bio;
            return p;
        }

        // ---- Authorship ----
        internal static Author PageAuthor(string html) {
            int a = html.IndexOf(BylineStart, StringComparison.Ordinal), b = html.IndexOf(BylineEnd, StringComparison.Ordinal);
            if (a < 0 || b < a) return null;
            var m = Regex.Match(html.Substring(a, b - a), @"data-agentic-author=""([^""]*)""");
            try { return m.Success ? Json.Deserialize<Author>(WebUtility.HtmlDecode(m.Groups[1].Value)) : null; } catch { return null; }
        }

        internal static string ApplyAuthor(string html, Author author, bool post, DateTime today) {
            if (author == null || String.IsNullOrWhiteSpace(author.name)) throw new InvalidOperationException("Enter the author's name.");
            html = WithoutBlock(WithoutBlock(html, BylineStart, BylineEnd), AuthorSchemaStart, AuthorSchemaEnd);
            string date = today.ToString("yyyy-MM-dd"), shown = today.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);
            string link = String.IsNullOrWhiteSpace(author.url) ? E(author.name) : "<a href=\"" + E(author.url) + "\" rel=\"author\">" + E(author.name) + "</a>";
            string data = E(Json.Serialize(author));
            // Visible byline: inside an existing template byline if there is one, otherwise right after the main heading.
            var existing = Regex.Match(html, @"<(p|div|span)\b[^>]*class=[""'][^""']*\bbyline\b[^""']*[""'][^>]*>", RegexOptions.IgnoreCase);
            if (existing.Success) {
                string inner = BylineStart + "<span class=\"agentic-byline\" data-agentic-author=\"" + data + "\">By " + link +
                    (String.IsNullOrWhiteSpace(author.job_title) ? "" : ", " + E(author.job_title)) + " · </span>" + BylineEnd;
                html = html.Insert(existing.Index + existing.Length, inner);
            } else {
                var h1 = Regex.Match(html, @"</h1\s*>", RegexOptions.IgnoreCase);
                if (!h1.Success) throw new InvalidOperationException("This page has no main heading (h1) to put the byline under.");
                string line = BylineStart + "\n<p class=\"agentic-byline\" data-agentic-author=\"" + data + "\" style=\"margin:.5rem 0 1rem;opacity:.85;font-size:.95em\">By " + link +
                    (String.IsNullOrWhiteSpace(author.job_title) ? "" : ", " + E(author.job_title)) + " · Updated <time datetime=\"" + date + "\">" + shown + "</time></p>\n" + BylineEnd;
                html = html.Insert(h1.Index + h1.Length, line);
            }
            // Structured data: add the author to the page's existing Article/BlogPosting/WebPage schema, or add one.
            var person = Person(html, author);
            bool updated = false;
            html = Regex.Replace(html, @"(<script\b[^>]*application/ld\+json[^>]*>)([\s\S]*?)(</script>)", m => {
                if (m.Value.Contains("agentic:")) return m.Value;
                object data2;
                try { data2 = Json.DeserializeObject(m.Groups[2].Value); } catch { return m.Value; }
                bool changed = false;
                foreach (var node in Nodes(data2)) {
                    string type = Convert.ToString(node.ContainsKey("@type") ? node["@type"] : "");
                    if (!Regex.IsMatch(type, @"^(BlogPosting|Article|NewsArticle|WebPage|AboutPage|TechArticle)$")) continue;
                    node["author"] = person; node["dateModified"] = date; changed = true;
                }
                if (!changed) return m.Value;
                updated = true;
                return m.Groups[1].Value + Json.Serialize(data2).Replace("</", "<\\/") + m.Groups[3].Value;
            }, RegexOptions.IgnoreCase);
            if (updated) return html;
            var title = Regex.Match(html, @"<h1\b[^>]*>([\s\S]*?)</h1\s*>", RegexOptions.IgnoreCase);
            var schema = new Dictionary<string, object> { { "@context", "https://schema.org" }, { "@type", post ? "BlogPosting" : "WebPage" } };
            if (title.Success) schema[post ? "headline" : "name"] = Text(title.Groups[1].Value);
            string canonical = Canonical(html);
            if (canonical != "") schema["url"] = canonical;
            var description = Regex.Match(html, @"<meta\b[^>]*name=[""']description[""'][^>]*content=[""']([^""']*)[""']", RegexOptions.IgnoreCase);
            if (description.Success) schema["description"] = WebUtility.HtmlDecode(description.Groups[1].Value);
            var image = Regex.Match(html, @"<main\b[\s\S]*?<img\b[^>]*src=[""']([^""']+)[""']", RegexOptions.IgnoreCase);
            if (post && image.Success && Absolute(html, WebUtility.HtmlDecode(image.Groups[1].Value)) != null) schema["image"] = Absolute(html, WebUtility.HtmlDecode(image.Groups[1].Value));
            schema["author"] = person;
            if (post) schema["datePublished"] = date;
            schema["dateModified"] = date;
            return InsertInHead(html, AuthorSchemaStart + Script(schema) + AuthorSchemaEnd);
        }

        static IEnumerable<Dictionary<string, object>> Nodes(object data) {
            var dict = data as Dictionary<string, object>;
            if (dict != null) {
                yield return dict;
                if (dict.ContainsKey("@graph")) foreach (var n in Nodes(dict["@graph"])) yield return n;
            }
            var list = data as IEnumerable;
            if (list != null && !(data is string) && dict == null) foreach (object o in list) foreach (var n in Nodes(o)) yield return n;
        }

        // ---- Products, apps and editorial reviews ----
        internal static List<Item> PageItems(string html) {
            var m = Regex.Match(html, @"data-agentic-products=""([^""]*)""");
            try { return m.Success ? Json.Deserialize<List<Item>>(WebUtility.HtmlDecode(m.Groups[1].Value)) : new List<Item>(); } catch { return new List<Item>(); }
        }

        static string Availability(string value) {
            return value == "OutOfStock" ? "Out of stock" : value == "PreOrder" ? "Pre-order" : "In stock";
        }
        static string Money(string price, string currency) {
            decimal p;
            if (!Decimal.TryParse(price, NumberStyles.Number, CultureInfo.InvariantCulture, out p)) return price;
            if (p == 0) return "Free";
            string symbol = currency == "PHP" ? "₱" : currency == "USD" ? "$" : currency == "EUR" ? "€" : currency == "GBP" ? "£" : currency + " ";
            return symbol + p.ToString(p % 1 == 0 ? "#,0" : "#,0.00", CultureInfo.InvariantCulture);
        }
        static string[] Lines(string value) { return (value ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim().TrimStart('-', '•', '*').Trim()).Where(l => l != "").ToArray(); }

        internal static void Validate(Item item) {
            if (String.IsNullOrWhiteSpace(item.name)) throw new InvalidOperationException("Every item needs a name.");
            decimal price;
            if (!String.IsNullOrWhiteSpace(item.price) && !Decimal.TryParse(item.price, NumberStyles.Number, CultureInfo.InvariantCulture, out price))
                throw new InvalidOperationException("Price for \"" + item.name + "\" must be a number, for example 499 or 0 for free.");
            if (!String.IsNullOrWhiteSpace(item.price) && !Regex.IsMatch(item.currency ?? "", "^[A-Z]{3}$"))
                throw new InvalidOperationException("Choose a currency for \"" + item.name + "\".");
            double rating;
            if (!String.IsNullOrWhiteSpace(item.rating) && (!Double.TryParse(item.rating, NumberStyles.Float, CultureInfo.InvariantCulture, out rating) || rating < 1 || rating > 5))
                throw new InvalidOperationException("Rating for \"" + item.name + "\" must be between 1 and 5.");
            if (!String.IsNullOrWhiteSpace(item.rating) && String.IsNullOrWhiteSpace(item.review))
                throw new InvalidOperationException("Add a short review for \"" + item.name + "\". A rating must come with the reviewer's own words.");
            if (item.kind == "product" && String.IsNullOrWhiteSpace(item.price) && String.IsNullOrWhiteSpace(item.rating))
                throw new InvalidOperationException("\"" + item.name + "\" needs a price or a review, otherwise Google cannot show it.");
        }

        internal static string ApplyItems(string html, List<Item> items, Author reviewer, bool post) {
            html = WithoutBlock(WithoutBlock(html, ProductsStart, ProductsEnd), ProductSchemaStart, ProductSchemaEnd);
            if (items.Count == 0) return html;
            foreach (var item in items) Validate(item);
            if (items.Any(i => !String.IsNullOrWhiteSpace(i.rating)) && (reviewer == null || String.IsNullOrWhiteSpace(reviewer.name)))
                throw new InvalidOperationException("Choose who wrote the review (the author) before adding ratings.");
            // Visible cards
            var cards = new StringBuilder();
            // Its own section: an H2 for one item, or an H2 with an H3 per item, so it never sits under an unrelated heading.
            bool single = items.Count == 1;
            cards.Append(ProductsStart + "\n<section class=\"agentic-products\" data-agentic-products=\"" + E(Json.Serialize(items)) + "\" aria-label=\"" + E(single ? items[0].name : "Products and apps on this page") + "\" style=\"width:calc(100% - 2rem);max-width:65ch;margin:2rem auto;display:grid;gap:1rem\">\n");
            if (!single) cards.Append("<h2>" + (items.All(i => i.kind == "app") ? "Apps on this page" : items.All(i => i.kind == "product") ? "Products on this page" : "Products and apps on this page") + "</h2>\n");
            string tag = single ? "h2" : "h3";
            foreach (var item in items) {
                cards.Append("<div class=\"agentic-product\" style=\"border:1px solid rgba(127,127,127,.35);border-radius:12px;padding:1rem;display:flex;gap:1rem;flex-wrap:wrap\">");
                if (!String.IsNullOrWhiteSpace(item.image)) cards.Append("<img src=\"" + E(item.image) + "\" alt=\"" + E(item.name) + "\" style=\"width:140px;height:auto;border-radius:8px;object-fit:contain\" loading=\"lazy\">");
                cards.Append("<div style=\"flex:1;min-width:220px\"><" + tag + " style=\"margin:0 0 .4rem\">" + E(item.name) + "</" + tag + ">");
                if (!String.IsNullOrWhiteSpace(item.brand)) cards.Append("<p style=\"margin:0 0 .3rem;opacity:.8\">By " + E(item.brand) + "</p>");
                if (!String.IsNullOrWhiteSpace(item.description)) cards.Append("<p style=\"margin:0 0 .5rem\">" + E(item.description) + "</p>");
                if (!String.IsNullOrWhiteSpace(item.price)) cards.Append("<p style=\"margin:0 0 .5rem\"><strong>" + E(Money(item.price, item.currency)) + "</strong>" + (item.kind == "product" ? " · " + Availability(item.availability) : "") + (item.kind == "app" && !String.IsNullOrWhiteSpace(item.os) ? " · " + E(item.os) : "") + "</p>");
                if (!String.IsNullOrWhiteSpace(item.rating)) {
                    double r = Double.Parse(item.rating, CultureInfo.InvariantCulture);
                    int full = (int)Math.Round(r, MidpointRounding.AwayFromZero);
                    cards.Append("<p style=\"margin:0 0 .4rem\"><span aria-hidden=\"true\">" + new string('★', full) + new string('☆', 5 - full) + "</span> <strong>" + r.ToString("0.#", CultureInfo.InvariantCulture) + "/5</strong> · Reviewed by " + E(reviewer.name) + "</p>");
                    cards.Append("<p style=\"margin:0 0 .5rem\">" + E(item.review) + "</p>");
                }
                var pros = Lines(item.pros); var cons = Lines(item.cons);
                if (pros.Length > 0) cards.Append("<p style=\"margin:.3rem 0 .2rem\"><strong>Pros</strong></p><ul style=\"margin:0 0 .5rem\">" + String.Join("", pros.Select(p => "<li>" + E(p) + "</li>")) + "</ul>");
                if (cons.Length > 0) cards.Append("<p style=\"margin:.3rem 0 .2rem\"><strong>Cons</strong></p><ul style=\"margin:0 0 .5rem\">" + String.Join("", cons.Select(c => "<li>" + E(c) + "</li>")) + "</ul>");
                if (!String.IsNullOrWhiteSpace(item.url)) cards.Append("<p style=\"margin:.4rem 0 0\"><a href=\"" + E(item.url) + "\" rel=\"nofollow noopener\">" + (item.kind == "app" ? "Get the app" : "View product") + "</a></p>");
                cards.Append("</div></div>\n");
            }
            cards.Append("</section>\n" + ProductsEnd);
            int at = -1;
            if (post) { var article = Regex.Matches(html, @"</article\s*>", RegexOptions.IgnoreCase).Cast<Match>().LastOrDefault(); if (article != null) at = article.Index; }
            if (at < 0) { var main = Regex.Match(html, @"</main\s*>", RegexOptions.IgnoreCase); if (main.Success) at = main.Index; }
            if (at < 0) { var body = Regex.Match(html, @"</body\s*>", RegexOptions.IgnoreCase); if (!body.Success) throw new InvalidOperationException("This page has no body."); at = body.Index; }
            html = html.Insert(at, cards.ToString());
            // Structured data
            var list = new List<object>();
            foreach (var item in items) {
                var node = new Dictionary<string, object> { { "@context", "https://schema.org" }, { "@type", item.kind == "app" ? "SoftwareApplication" : "Product" }, { "name", item.name } };
                string image = Absolute(html, item.image);
                if (image != null) node["image"] = image;
                if (!String.IsNullOrWhiteSpace(item.description)) node["description"] = item.description;
                if (!String.IsNullOrWhiteSpace(item.brand)) node[item.kind == "app" ? "author" : "brand"] = new Dictionary<string, object> { { "@type", item.kind == "app" ? "Organization" : "Brand" }, { "name", item.brand } };
                if (item.kind == "app") {
                    if (!String.IsNullOrWhiteSpace(item.os)) node["operatingSystem"] = item.os;
                    node["applicationCategory"] = String.IsNullOrWhiteSpace(item.category) ? "GameApplication" : item.category;
                }
                if (!String.IsNullOrWhiteSpace(item.price)) {
                    var offer = new Dictionary<string, object> { { "@type", "Offer" }, { "price", Decimal.Parse(item.price, NumberStyles.Number, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture) }, { "priceCurrency", item.currency } };
                    if (item.kind == "product") offer["availability"] = "https://schema.org/" + (String.IsNullOrWhiteSpace(item.availability) ? "InStock" : item.availability);
                    string url = Absolute(html, item.url) ?? (Canonical(html) == "" ? null : Canonical(html));
                    if (url != null) offer["url"] = url;
                    node["offers"] = offer;
                }
                if (!String.IsNullOrWhiteSpace(item.rating)) {
                    var review = new Dictionary<string, object> { { "@type", "Review" },
                        { "reviewRating", new Dictionary<string, object> { { "@type", "Rating" }, { "ratingValue", item.rating }, { "bestRating", "5" }, { "worstRating", "1" } } },
                        { "author", Person(html, reviewer) }, { "reviewBody", item.review } };
                    var pros = Lines(item.pros); var cons = Lines(item.cons);
                    if (pros.Length > 0) review["positiveNotes"] = Notes(pros);
                    if (cons.Length > 0) review["negativeNotes"] = Notes(cons);
                    node["review"] = review;
                }
                list.Add(node);
            }
            return InsertInHead(html, ProductSchemaStart + Script(list.Count == 1 ? list[0] : (object)list) + ProductSchemaEnd);
        }

        // Re-draw existing product/app cards in the current format (called before a live publish).
        internal static int RefreshAll(string folder) {
            int changed = 0;
            foreach (string path in SiteEditor.SiteFiles(folder).Where(p => Regex.IsMatch(p, @"\.html?$", RegexOptions.IgnoreCase))) {
                string html = System.IO.File.ReadAllText(path);
                if (!html.Contains(ProductsStart)) continue;
                var items = PageItems(html);
                if (items.Count == 0) continue;
                var reviewer = PageAuthor(html);
                if (reviewer == null) {
                    var m = Regex.Match(html, "\"review\":\\{[^<]*?\"author\":\\{\"@type\":\"Person\",\"name\":\"([^\"]+)\"");
                    if (m.Success) reviewer = new Author { name = m.Groups[1].Value };
                }
                if (items.Any(i => !String.IsNullOrWhiteSpace(i.rating)) && reviewer == null) continue;
                string updated;
                try { updated = ApplyItems(html, items, reviewer, SiteEditor.IsBlogPost(path.Substring(folder.Length + 1))); } catch { continue; }
                if (updated == html) continue;
                var time = System.IO.File.GetLastWriteTimeUtc(path);
                System.IO.File.WriteAllText(path, updated);
                System.IO.File.SetLastWriteTimeUtc(path, time);
                changed++;
            }
            return changed;
        }

        static Dictionary<string, object> Notes(string[] lines) {
            return new Dictionary<string, object> { { "@type", "ItemList" }, { "itemListElement", lines.Select((l, i) => (object)new Dictionary<string, object> { { "@type", "ListItem" }, { "position", i + 1 }, { "name", l } }).ToList() } };
        }

        internal static string SelfCheck() {
            var author = new Author { name = "Ana Cruz", job_title = "Mobile games editor", url = "/about/ana/" };
            string page = "<html><head><title>T</title><link rel=\"canonical\" href=\"https://example.com/blog/post/\"><meta name=\"description\" content=\"Desc\"></head><body><main><h1>Post title</h1><p>Body</p><img src=\"/a.webp\" alt=\"a\"></main></body></html>";
            string withAuthor = ApplyAuthor(page, author, true, new DateTime(2026, 12, 1));
            if (!withAuthor.Contains("By <a href=\"/about/ana/\" rel=\"author\">Ana Cruz</a>, Mobile games editor · Updated <time datetime=\"2026-12-01\">Dec 1, 2026</time>") ||
                !withAuthor.Contains("\"@type\":\"BlogPosting\"") || !withAuthor.Contains("\"url\":\"https://example.com/about/ana/\"") || PageAuthor(withAuthor).name != "Ana Cruz")
                throw new Exception("Authorship byline or schema is wrong: " + withAuthor);
            if (ApplyAuthor(withAuthor, author, true, new DateTime(2026, 12, 1)) != withAuthor) throw new Exception("Applying the same author twice changed the page.");
            string existing = "<html><head><script type=\"application/ld+json\">{\"@context\":\"https://schema.org\",\"@type\":\"BlogPosting\",\"headline\":\"X\"}</script></head><body><main><h1>X</h1><p class=\"byline\">Sources checked</p></main></body></html>";
            string merged = ApplyAuthor(existing, author, true, new DateTime(2026, 12, 1));
            if (merged.Contains(AuthorSchemaStart) || !Regex.IsMatch(merged, "\"headline\":\"X\",\"author\":\\{\"@type\":\"Person\",\"name\":\"Ana Cruz\"") ||
                !merged.Contains("<p class=\"byline\"><!-- agentic:byline:start --><span class=\"agentic-byline\""))
                throw new Exception("Author was not merged into the existing schema and byline: " + merged);
            var items = new List<Item> {
                new Item { kind = "product", name = "Game Pad X", price = "1499", currency = "PHP", availability = "InStock", image = "/pad.webp", brand = "Acme", rating = "4.5", review = "Solid grip and battery.", pros = "Battery\nGrip", cons = "Price" },
                new Item { kind = "app", name = "Lucky App", price = "0", currency = "PHP", os = "Android", rating = "4", review = "Easy to use." } };
            string withItems = ApplyItems(withAuthor, items, author, true);
            if (!withItems.Contains("₱1,499") || !withItems.Contains("★★★★★</span> <strong>4.5/5</strong>") || !withItems.Contains("4.5/5</strong> · Reviewed by Ana Cruz") ||
                !withItems.Contains("\"@type\":\"Product\"") || !withItems.Contains("\"@type\":\"SoftwareApplication\"") || !withItems.Contains("\"priceCurrency\":\"PHP\"") ||
                !withItems.Contains("\"availability\":\"https://schema.org/InStock\"") || !withItems.Contains("\"positiveNotes\"") || !withItems.Contains("\"image\":\"https://example.com/pad.webp\"") ||
                withItems.Contains("aggregateRating") || PageItems(withItems).Count != 2)
                throw new Exception("Product/review cards or schema are wrong: " + withItems);
            if (ApplyItems(withItems, items, author, true) != withItems) throw new Exception("Saving the same products twice changed the page.");
            if (!withItems.Contains("<h2>Products and apps on this page</h2>") || !withItems.Contains("<h3 style=\"margin:0 0 .4rem\">Game Pad X</h3>") || !withItems.Contains("max-width:65ch;margin:2rem auto"))
                throw new Exception("Product cards do not use their own heading section.");
            string one = ApplyItems(page, new List<Item> { items[1] }, author, true);
            if (!one.Contains("<h2 style=\"margin:0 0 .4rem\">Lucky App</h2>") || one.Contains("<h3")) throw new Exception("A single app card should use an H2.");
            if (ApplyItems(withItems, new List<Item>(), author, true).Contains("agentic:product")) throw new Exception("Removing all products left blocks behind.");
            try { ApplyItems(page, new List<Item> { new Item { kind = "product", name = "Fake", rating = "5" } }, author, true); throw new Exception("Accepted a rating without review text."); }
            catch (InvalidOperationException) { }
            return "PASS: authorship byline and schema, product/app cards, editorial review schema, validation.";
        }
    }
}
