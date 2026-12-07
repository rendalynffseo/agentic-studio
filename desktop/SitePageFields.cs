using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace AgenticStudio {
    internal sealed class CtaWidget {
        internal string Title, Text, Label, Destination, Image, Alt;
        internal int Layout, Position, Design;
    }

    internal sealed class FooterColumn {
        internal string Heading, Text;
        internal List<KeyValuePair<string,string>> Links = new List<KeyValuePair<string,string>>();
    }

    internal sealed class FooterLayout {
        internal string MapAddress;
        internal List<FooterColumn> Columns = new List<FooterColumn>();
    }

    // A button added to every page: in the navigation menu (place "menu") or on the right of the site header (place "header").
    public sealed class SiteButton {
        public string text { get; set; }
        public string link { get; set; }
        public string color { get; set; }
        public bool outline { get; set; }
        public bool newTab { get; set; }
        public bool sponsored { get; set; }
    }

    public sealed class FooterNotice {
        public string badge { get; set; }
        public string notice { get; set; }
        public string heading { get; set; }
        public string text { get; set; }
    }

    internal sealed class SitePageField {
        internal string Label, Group, Value, Attribute;
        internal bool MainContent;
        internal int Start, Length, ElementStart;
        internal int LinkStart=-1;
        internal bool Responsive; // img with srcset or inside <picture>: replacing src must drop the old size list
        internal char Quote;

        static readonly Regex Tokens = new Regex(
            @"<!--[\s\S]*?(?:-->|$)|<(?<raw>script|style|template|textarea|noscript|svg)\b(?:[^>""']|""[^""]*""|'[^']*')*>(?:[\s\S]*?</\k<raw>\s*>|[\s\S]*$)|</?(?<tag>[a-z][a-z0-9:-]*)\b(?:[^>""']|""[^""]*""|'[^']*')*>|<![^>]*>|[^<]+|<",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex AttributeToken = new Regex(
            @"(?<name>[^\s=/>]+)(?:\s*=\s*(?:""(?<double>[^""]*)""|'(?<single>[^']*)'|(?<bare>[^\s>]+)))?");
        static readonly HashSet<string> VoidTags = new HashSet<string> {
            "area","base","br","col","embed","hr","img","input","link","meta","param","source","track","wbr"
        };
        sealed class Element {
            internal string Tag, Section;
            internal int Start;
        }

        static bool IsBanner(Match token) {
            string identity=AttributeValue(FindAttribute(token,"class"))+" "+AttributeValue(FindAttribute(token,"id"));
            return Regex.IsMatch(identity,@"(?:^|\s)(?:hero|page-hero|page-banner|header-banner|hero-banner|masthead|agentic-banner)(?:\s|$)",RegexOptions.IgnoreCase);
        }

        internal static List<SitePageField> Read(string html) {
            var fields = new List<SitePageField>();
            var parents = new List<Element>();
            foreach (Match token in Tokens.Matches(html)) {
                if (token.Groups["raw"].Success || token.Value.StartsWith("<!")) continue;
                string tag = token.Groups["tag"].Value.ToLowerInvariant();
                var parent=parents.LastOrDefault();
                string section=parent==null?null:parent.Section;
                bool inBody=parents.Any(element=>element.Tag=="body");
                if (tag == "") {
                    if (parent!=null && parent.Tag=="title") AddText(fields, token, "Page head", "Page title");
                    else if (inBody) {
                        string heading=parents.Select(element=>element.Tag).LastOrDefault(name =>
                            name.Length==2&&name[0]=='h'&&name[1]>='1'&&name[1]<='6');
                        var link=parents.LastOrDefault(element=>element.Tag=="a");
                        bool isLink=link!=null;
                        string label = isLink ? (section=="Menu"?"Menu label":section=="Header banner"?"Banner link text":"Link text") :
                            heading=="h1" ? "Main heading" : heading!=null ? "Section heading" :
                            parents.Any(element=>element.Tag=="p") ? (section=="Header banner"?"Banner text":"Paragraph") :
                            parents.Any(element=>element.Tag=="button") ? "Button text" :
                            parents.Any(element=>element.Tag=="li") ? "List item" : "Page text";
                        AddText(fields, token, section??(isLink?"Links":"Page content"), label,
                            parents.Any(element=>element.Tag=="main") && !parents.Any(element=>element.Tag=="nav"),
                            isLink?link.Start:-1);
                    }
                    continue;
                }
                if (token.Value.StartsWith("</")) {
                    int index = parents.FindLastIndex(element=>element.Tag==tag);
                    if (index>=0) parents.RemoveRange(index,parents.Count-index);
                    continue;
                }
                if (tag=="a" && inBody)
                    AddAttribute(fields,token,"href",section??"Links",section=="Menu"?"Menu destination":
                        section=="Header banner"?"Banner link destination":"Link destination");
                if (tag=="img" && inBody) {
                    AddAttribute(fields,token,"src",section??"Images",section=="Header banner"?"Banner image":"Image address",
                        parents.Any(element=>element.Tag=="main"));
                    if (parents.Any(element=>element.Tag=="picture") || FindAttribute(token,"srcset")!=null) {
                        var added=fields.LastOrDefault();
                        if (added!=null && added.Attribute=="src" && added.ElementStart==token.Index) added.Responsive=true;
                    }
                    AddAttribute(fields,token,"alt",section??"Images",section=="Header banner"?"Banner image description":"Image description");
                }
                if (tag=="meta" && parents.Any(element=>element.Tag=="head")) {
                    string name=AttributeValue(FindAttribute(token,"name")).ToLowerInvariant();
                    string property=AttributeValue(FindAttribute(token,"property")).ToLowerInvariant();
                    if(name=="description")AddAttribute(fields,token,"content","Page head","Search description");
                    else if(property=="og:title")AddAttribute(fields,token,"content","Page head","Social share title");
                    else if(property=="og:description")AddAttribute(fields,token,"content","Page head","Social share description");
                }
                if(!VoidTags.Contains(tag)&&!token.Value.EndsWith("/>")) {
                    if(tag=="footer")section="Footer";
                    else if(tag=="nav"&&section!="Footer")section="Menu";
                    else if(inBody && section!="Footer" && section!="Menu" && IsBanner(token))section="Header banner";
                    else if(inBody && section==null && AttributeValue(FindAttribute(token,"class"))=="agentic-content-block")section="Page content";
                    else if(tag=="aside") {
                        string className=AttributeValue(FindAttribute(token,"class"));
                        if(className=="agentic-shared-header-banner")section="Shared header banner";
                        else if(className=="agentic-shared-footer-banner")section="Shared footer banner";
                        else if(className=="agentic-cta-widget")section="CTA widget";
                    }
                    else if(section=="Footer"&&FindAttribute(token,"data-agentic-footer-layout")!=null)
                        section="Footer layout";
                    else if(tag=="header"&&section==null&&!parents.Any(element=>element.Tag=="main"))section="Header";
                    parents.Add(new Element {Tag=tag,Section=section,Start=token.Index});
                }
            }
            // Buttons/links with no text are invisible in the editor; offer an empty text field so a label can be typed in.
            int mainStart=html.IndexOf("<main",StringComparison.OrdinalIgnoreCase), mainEnd=html.LastIndexOf("</main",StringComparison.OrdinalIgnoreCase);
            foreach (Match empty in Regex.Matches(html,@"(<a\b(?![^>]*\b(?:aria-label|title)\s*=)[^>]*>)(\s*)</a\s*>",RegexOptions.IgnoreCase)) {
                int start=empty.Index+empty.Groups[1].Length;
                int body=html.IndexOf("<body",StringComparison.OrdinalIgnoreCase);
                if (body<0||empty.Index<body) continue;
                var field=new SitePageField { Group="Page content", Label=EmptyButtonLabel, Value="", Start=start, Length=empty.Groups[2].Length,
                    MainContent=mainStart>=0&&empty.Index>mainStart&&empty.Index<mainEnd, LinkStart=empty.Index };
                int at=fields.FindIndex(f=>f.Start>start);
                if (at<0) fields.Add(field); else fields.Insert(at,field);
            }
            return fields;
        }
        internal const string EmptyButtonLabel="Empty button text";

        // Image areas (<figure>) left empty, e.g. after an image was removed.
        internal static List<int> EmptyFigures(string html) {
            return Regex.Matches(html,@"<figure\b[^>]*>\s*</figure\s*>",RegexOptions.IgnoreCase).Cast<Match>().Select(m=>m.Index).ToList();
        }
        internal static string FillFigure(string html,int figureIndex,string src,string alt) {
            var m=Regex.Match(html.Substring(figureIndex),@"^(<figure\b[^>]*>)\s*</figure\s*>",RegexOptions.IgnoreCase);
            if (!m.Success) throw new InvalidOperationException("That image area changed. Select the page again and try once more.");
            string img="<img src=\""+WebUtility.HtmlEncode(src)+"\" alt=\""+WebUtility.HtmlEncode(alt??"")+"\" style=\"display:block;width:100%;height:auto\">";
            return html.Remove(figureIndex,m.Length).Insert(figureIndex,m.Groups[1].Value+img+"</figure>");
        }

        static Match FindAttribute(Match token,string name) {
            int start=token.Groups["tag"].Index-token.Index+token.Groups["tag"].Length;
            return AttributeToken.Matches(token.Value,start).Cast<Match>()
                .FirstOrDefault(value=>String.Equals(value.Groups["name"].Value,name,StringComparison.OrdinalIgnoreCase));
        }

        static Group ValueGroup(Match attribute) {
            if (attribute==null) return null;
            foreach (string kind in new[]{"double","single","bare"})
                if (attribute.Groups[kind].Success) return attribute.Groups[kind];
            return null;
        }

        static string AttributeValue(Match attribute) {
            var value=ValueGroup(attribute);
            return value==null ? "" : WebUtility.HtmlDecode(value.Value);
        }

        static void AddAttribute(List<SitePageField> fields,Match token,string name,string group,string label,bool mainContent=false) {
            var value=ValueGroup(FindAttribute(token,name));
            if (value==null) return;
            char quote=token.Value[value.Index-1];
            fields.Add(new SitePageField { Group=group, Label=label, Value=WebUtility.HtmlDecode(value.Value),
                Start=token.Index+value.Index, Length=value.Length, Attribute=name, Quote=quote=='"'||quote=='\''?quote:'\0',
                LinkStart=Tag(token,"a")?token.Index:-1, MainContent=mainContent, ElementStart=token.Index });
        }

        static void AddText(List<SitePageField> fields,Match token,string group,string label,bool mainContent=false,int linkStart=-1) {
            string trimmed=token.Value.Trim();
            if (trimmed==""||trimmed=="<"||String.IsNullOrWhiteSpace(WebUtility.HtmlDecode(trimmed))) return;
            fields.Add(new SitePageField { Group=group, Label=label, Value=WebUtility.HtmlDecode(trimmed),
                Start=token.Index+token.Value.IndexOf(trimmed,StringComparison.Ordinal), Length=trimmed.Length, MainContent=mainContent,
                LinkStart=linkStart });
        }

        internal string Encode(string value) {
            if (Attribute=="href"||Attribute=="src") {
                value=value.Trim();
                if (value.Any(Char.IsControl) || Regex.IsMatch(value,@"^[a-z][a-z0-9+.-]*:",RegexOptions.IgnoreCase) &&
                    !Regex.IsMatch(value,Attribute=="href"?@"^(https?://|mailto:|tel:)":@"^https?://",RegexOptions.IgnoreCase))
                    throw new InvalidOperationException("Use a website address or a path on this site for "+Label.ToLowerInvariant()+".");
            }
            string escaped=WebUtility.HtmlEncode(value);
            return Attribute!=null && Quote=='\0' ? "\"" + escaped + "\"" : escaped;
        }

        internal static string Apply(string html,IEnumerable<KeyValuePair<SitePageField,string>> changes) {
            var output=new StringBuilder(html);
            var replacedImages=new List<string>();
            foreach (var change in changes.Where(pair=>pair.Key.Value!=pair.Value).OrderByDescending(pair=>pair.Key.Start)) {
                output.Remove(change.Key.Start,change.Key.Length);
                string encoded=change.Key.Encode(change.Value);
                output.Insert(change.Key.Start,encoded);
                if (change.Key.Attribute=="src" && change.Key.Responsive) replacedImages.Add(encoded.Trim('"'));
            }
            string result=output.ToString();
            foreach (string src in replacedImages) result=DropOldImageSizes(result,src);
            return result;
        }

        // After an image is replaced, remove its srcset/sizes and any <source> in its <picture>,
        // otherwise browsers keep showing the old image files.
        internal static string DropOldImageSizes(string html,string encodedSrc) {
            foreach (Match img in Regex.Matches(html,@"<img\b[^>]*>",RegexOptions.IgnoreCase).Cast<Match>().Reverse()) {
                if (!Regex.IsMatch(img.Value,@"\ssrc\s*=\s*(?:""|')?"+Regex.Escape(encodedSrc)+@"(?:""|'|\s|>)",RegexOptions.IgnoreCase)) continue;
                string tag=Regex.Replace(img.Value,@"\s(?:srcset|sizes)\s*=\s*(?:""[^""]*""|'[^']*'|[^\s>]+)","",RegexOptions.IgnoreCase);
                html=html.Remove(img.Index,img.Length).Insert(img.Index,tag);
                int open=html.LastIndexOf("<picture",img.Index,StringComparison.OrdinalIgnoreCase);
                int closeBefore=html.LastIndexOf("</picture",img.Index,StringComparison.OrdinalIgnoreCase);
                if (open>=0 && open>closeBefore) {
                    string between=html.Substring(open,img.Index-open);
                    string cleaned=Regex.Replace(between,@"<source\b[^>]*>\s*","",RegexOptions.IgnoreCase);
                    html=html.Remove(open,between.Length).Insert(open,cleaned);
                }
                break; // each replacement uses a new, unique file name
            }
            return html;
        }

        sealed class Region {
            internal Match Open, Close;
        }

        static Region FindRegion(string html,Func<Match,bool> choose,int start=0,int end=Int32.MaxValue) {
            Match opening=null;
            int depth=0;
            foreach(Match token in Tokens.Matches(html,start)) {
                if(token.Index>=end)break;
                string tag=token.Groups["tag"].Value;
                if(tag=="")continue;
                bool closing=token.Value.StartsWith("</");
                if(opening==null) {
                    if(!closing&&!VoidTags.Contains(tag.ToLowerInvariant())&&!token.Value.EndsWith("/>")&&choose(token)) {
                        opening=token;
                        depth=1;
                    }
                    continue;
                }
                if(!String.Equals(tag,opening.Groups["tag"].Value,StringComparison.OrdinalIgnoreCase))continue;
                if(closing) {
                    if(--depth==0)return new Region {Open=opening,Close=token};
                } else if(!token.Value.EndsWith("/>"))depth++;
            }
            return null;
        }

        static bool Tag(Match token,string value) {
            return String.Equals(token.Groups["tag"].Value,value,StringComparison.OrdinalIgnoreCase);
        }

        internal static string SetSiteLogo(string html,string url,string name) {
            var body=FindRegion(html,token=>Tag(token,"body"));
            if(body==null)throw new InvalidOperationException("This page has no body for the site logo.");
            var main=FindRegion(html,token=>Tag(token,"main"),body.Open.Index+body.Open.Length,body.Close.Index);
            var header=FindRegion(html,token=>Tag(token,"header"),body.Open.Index+body.Open.Length,
                main==null?body.Close.Index:main.Open.Index);
            var brand=header==null?null:FindRegion(html,token=>Tag(token,"a")&&
                Regex.IsMatch(AttributeValue(FindAttribute(token,"class")),@"(?:^|\s)(?:brand|logo|site-logo)(?:\s|$)",RegexOptions.IgnoreCase),
                header.Open.Index+header.Open.Length,header.Close.Index);
            string image="<img src=\""+WebUtility.HtmlEncode(url)+"\" alt=\""+WebUtility.HtmlEncode(name)+
                "\" style=\"display:block;height:32px;width:auto;max-width:min(150px,38vw);object-fit:contain\">";
            if(brand!=null) {
                int index=brand.Open.Index+brand.Open.Length;
                return html.Remove(index,brand.Close.Index-index).Insert(index,image);
            }
            string link="<a class=\"brand\" href=\"/\">"+image+"</a>";
            int insertion=header==null?body.Open.Index+body.Open.Length:header.Open.Index+header.Open.Length;
            return html.Insert(insertion,Environment.NewLine+(header==null?"<header class=\"site-header\">"+link+"</header>":link)+Environment.NewLine);
        }

        internal static string SetSiteFavicon(string html,string url) {
            var head=FindRegion(html,token=>Tag(token,"head"));
            if(head==null)throw new InvalidOperationException("This page has no head for its favicon.");
            var icons=Tokens.Matches(html,head.Open.Index+head.Open.Length).Cast<Match>().TakeWhile(token=>token.Index<head.Close.Index)
                .Where(token=>Tag(token,"link")&&Regex.IsMatch(AttributeValue(FindAttribute(token,"rel")),
                    @"^(?:shortcut\s+)?icon$",RegexOptions.IgnoreCase)).ToArray();
            string link="<link rel=\"icon\" href=\""+WebUtility.HtmlEncode(url)+"\">";
            if(icons.Length==0)return html.Insert(head.Close.Index,"  "+link+Environment.NewLine);
            var output=new StringBuilder(html);
            for(int i=icons.Length-1;i>=0;i--)output.Remove(icons[i].Index,icons[i].Length);
            return output.Insert(icons[0].Index,link).ToString();
        }

        const string MenuColorStart="<!-- agentic:menu-color:start -->", MenuColorEnd="<!-- agentic:menu-color:end -->";
        static readonly Regex MenuColorAttr=new Regex(@"\s+data-agentic-menu-color\s*=\s*""(#[0-9a-f]{6})""",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);

        internal static string MenuColor(string html) {
            var marker=Tokens.Matches(html).Cast<Match>().FirstOrDefault(token=>token.Groups["tag"].Success&&
                MenuColorAttr.IsMatch(token.Value));
            return marker==null?"":MenuColorAttr.Match(marker.Value).Groups[1].Value;
        }

        internal static bool IsMenuColor(string value) {
            return Regex.IsMatch(value??"",@"\A#[0-9a-fA-F]{6}\z");
        }

        internal static string MenuInk(string color) {
            if(!IsMenuColor(color))throw new InvalidOperationException("Use a color like #173D7A.");
            double luminance=0;
            double[] weights={.2126,.7152,.0722};
            for(int channel=0;channel<3;channel++) {
                double value=Convert.ToInt32(color.Substring(1+channel*2,2),16)/255.0;
                luminance+=weights[channel]*(value<=.04045?value/12.92:Math.Pow((value+.055)/1.055,2.4));
            }
            return luminance>=.179?"#000000":"#FFFFFF";
        }

        internal static string SetMenuColor(string html,string color) {
            if(color!=""&&!IsMenuColor(color))throw new InvalidOperationException("Use a color like #173D7A.");
            string existing=ManagedBlock(html,MenuColorStart,MenuColorEnd);
            if(existing!=null)html=html.Replace(existing,"");
            var oldMarkers=Tokens.Matches(html).Cast<Match>().Where(token=>token.Groups["tag"].Success&&
                MenuColorAttr.IsMatch(token.Value)).Reverse();
            foreach(var token in oldMarkers)html=html.Remove(token.Index,token.Length).Insert(token.Index,MenuColorAttr.Replace(token.Value,""));
            if(color=="")return html;
            var body=FindRegion(html,token=>Tag(token,"body"));
            var head=FindRegion(html,token=>Tag(token,"head"));
            if(body==null||head==null)return html;
            var main=FindRegion(html,token=>Tag(token,"main"),body.Open.Index+body.Open.Length,body.Close.Index);
            int limit=main==null?body.Close.Index:main.Open.Index;
            var nav=FindRegion(html,token=>Tag(token,"nav"),body.Open.Index+body.Open.Length,limit);
            if(nav==null)return html;
            var header=FindRegion(html,token=>Tag(token,"header"),body.Open.Index+body.Open.Length,limit);
            var target=header!=null&&header.Open.Index<nav.Open.Index&&header.Close.Index>nav.Close.Index?header:nav;
            string ink=MenuInk(color);
            const string selector="[data-agentic-menu-color]";
            // Limit the override to the top menu and retain other styles on the page.
            string style=MenuColorStart+"<style>"+selector+"{background:"+color+"!important;color:"+ink+"!important}"+
                selector+" a,"+selector+" button{color:"+ink+"!important}"+
                selector+" a:hover,"+selector+" a[aria-current=page]{background:"+color+"!important;text-decoration:underline}"+
                selector+" a:focus-visible,"+selector+" button:focus-visible{outline:2px solid "+ink+";outline-offset:2px}"+
                "</style>"+MenuColorEnd;
            html=html.Insert(target.Open.Index+target.Open.Length-1," data-agentic-menu-color=\""+color+"\"");
            return html.Insert(head.Close.Index,style);
        }

        internal static string AddMenuLink(string html,string label,string destination) {
            var body=FindRegion(html,token=>Tag(token,"body"));
            if(body==null)throw new InvalidOperationException("This page needs a body section before adding a menu link.");
            if(String.IsNullOrWhiteSpace(label)||String.IsNullOrWhiteSpace(destination))
                throw new InvalidOperationException("Enter a menu label and destination.");
            string address=new SitePageField { Attribute="href", Quote='"', Label="Menu destination" }.Encode(destination);
            string markup="<a href=\""+address+"\">"+WebUtility.HtmlEncode(label.Trim())+"</a>";
            var header=FindRegion(html,token=>Tag(token,"header"),body.Open.Index+body.Open.Length,body.Close.Index);
            var footer=FindRegion(html,token=>Tag(token,"footer"),body.Open.Index+body.Open.Length,body.Close.Index);
            Region nav=header==null?null:FindRegion(html,token=>Tag(token,"nav"),header.Open.Index+header.Open.Length,header.Close.Index);
            if(nav==null)nav=FindRegion(html,token=>Tag(token,"nav"),body.Open.Index+body.Open.Length,
                footer==null?body.Close.Index:footer.Open.Index);
            if(nav==null) {
                int index=header==null?body.Open.Index+body.Open.Length:header.Close.Index;
                return html.Insert(index,Environment.NewLine+"<nav class=\"menu\" aria-label=\"Primary\">"+markup+"</nav>"+Environment.NewLine);
            }
            var list=FindRegion(html,token=>Tag(token,"ul")||Tag(token,"ol"),nav.Open.Index+nav.Open.Length,nav.Close.Index);
            return html.Insert(list==null?nav.Close.Index:list.Close.Index,Environment.NewLine+
                (list==null?markup:"<li>"+markup+"</li>")+Environment.NewLine);
        }

        // A new page based on another page's layout: page-specific content, schema and managed blocks are removed.
        internal static string NewPageFrom(string template,string title,string route,string description) {
            string html=template;
            foreach(string marker in new[]{"faq","faq-schema","webpage-schema","homepage-draft","products","product-schema","author-schema","byline","auto-schema","latest-posts","post-body","breadcrumbs"}) {
                string start="<!-- agentic:"+marker+":start -->", end="<!-- agentic:"+marker+":end -->";
                int a, b;
                while((a=html.IndexOf(start,StringComparison.Ordinal))>=0&&(b=html.IndexOf(end,a,StringComparison.Ordinal))>a)html=html.Remove(a,b+end.Length-a);
            }
            html=Regex.Replace(html,@"<script\b[^>]*application/ld\+json[^>]*>[\s\S]*?</script>\s*","",RegexOptions.IgnoreCase);
            string encodedTitle=WebUtility.HtmlEncode(title.Trim());
            var oldTitle=Regex.Match(html,@"<title\b[^>]*>([\s\S]*?)</title\s*>",RegexOptions.IgnoreCase);
            if(oldTitle.Success) {
                var parts=WebUtility.HtmlDecode(oldTitle.Groups[1].Value).Split(new[]{" | "," – "," — "},StringSplitOptions.None);
                string suffix=parts.Length>1?" | "+WebUtility.HtmlEncode(parts[parts.Length-1].Trim()):"";
                html=html.Remove(oldTitle.Index,oldTitle.Length).Insert(oldTitle.Index,"<title>"+encodedTitle+suffix+"</title>");
            }
            Func<string,string,string> setMeta=(key,value)=>{
                var m=Regex.Match(html,@"<meta\b[^>]*(?:name|property)=[""']"+Regex.Escape(key)+@"[""'][^>]*>",RegexOptions.IgnoreCase);
                if(!m.Success)return html;
                if(String.IsNullOrEmpty(value))return html.Remove(m.Index,m.Length);
                return html.Remove(m.Index,m.Length).Insert(m.Index,Regex.Replace(m.Value,@"content=(""[^""]*""|'[^']*')","content=\""+WebUtility.HtmlEncode(value)+"\"",RegexOptions.IgnoreCase));
            };
            html=setMeta("description",description); html=setMeta("og:description",description); html=setMeta("og:title",title.Trim());
            var canonical=Regex.Match(html,@"<link\b[^>]*rel=[""']canonical[""'][^>]*href=[""']([^""']+)[""'][^>]*>|<link\b[^>]*href=[""']([^""']+)[""'][^>]*rel=[""']canonical[""'][^>]*>",RegexOptions.IgnoreCase);
            if(canonical.Success) {
                Uri old;
                string href=canonical.Groups[1].Success&&canonical.Groups[1].Value!=""?canonical.Groups[1].Value:canonical.Groups[2].Value;
                if(Uri.TryCreate(href,UriKind.Absolute,out old)){string url=old.GetLeftPart(UriPartial.Authority)+route;html=html.Remove(canonical.Index,canonical.Length).Insert(canonical.Index,"<link rel=\"canonical\" href=\""+url+"\">");html=setMeta("og:url",url);}
                else html=html.Remove(canonical.Index,canonical.Length);
            }
            string content=Environment.NewLine+"<div class=\"agentic-new-page\" style=\"width:calc(100% - 2rem);max-width:65ch;margin:2rem auto 3rem\">"+
                "<h1>"+encodedTitle+"</h1></div>"+Environment.NewLine;
            var main=FindRegion(html,token=>Tag(token,"main"));
            if(main!=null) {
                int start=main.Open.Index+main.Open.Length;
                return html.Remove(start,main.Close.Index-start).Insert(start,content);
            }
            var body=FindRegion(html,token=>Tag(token,"body"));
            if(body==null)throw new InvalidOperationException("The chosen page has no body to copy its design from.");
            return html.Insert(body.Open.Index+body.Open.Length,"<main>"+content+"</main>");
        }

        internal static IEnumerable<string> PrimaryMenuLinks(string html) {
            var header=FindRegion(html,token=>Tag(token,"header"));
            var nav=FindRegion(html,token=>Tag(token,"nav")&&
                String.Equals(AttributeValue(FindAttribute(token,"aria-label")),"Primary",StringComparison.OrdinalIgnoreCase));
            if(nav==null&&header!=null)
                nav=FindRegion(html,token=>Tag(token,"nav"),header.Open.Index+header.Open.Length,header.Close.Index);
            if(nav==null)return Enumerable.Empty<string>();
            return Tokens.Matches(html,nav.Open.Index+nav.Open.Length).Cast<Match>()
                .TakeWhile(token=>token.Index<nav.Close.Index)
                .Where(token=>Tag(token,"a")&&FindAttribute(token,"href")!=null)
                .Select(token=>AttributeValue(FindAttribute(token,"href")));
        }

        internal static string AddFooterText(string html,string text) {
            var body=FindRegion(html,token=>Tag(token,"body"));
            if(body==null)throw new InvalidOperationException("This page needs a body section before adding footer text.");
            if(String.IsNullOrWhiteSpace(text))throw new InvalidOperationException("Enter the footer text first.");
            string paragraph="<p>"+WebUtility.HtmlEncode(text.Trim())+"</p>";
            var footer=FindRegion(html,token=>Tag(token,"footer"),body.Open.Index+body.Open.Length,body.Close.Index);
            var wrap=footer==null?null:FindRegion(html,token=>Tag(token,"div")&&
                Regex.IsMatch(AttributeValue(FindAttribute(token,"class")),@"(?:^|\s)(?:wrap|container)(?:\s|$)"),
                footer.Open.Index+footer.Open.Length,footer.Close.Index);
            int insert=wrap!=null?wrap.Close.Index:footer!=null?footer.Close.Index:body.Close.Index;
            return html.Insert(insert,Environment.NewLine+
                (footer==null?"<footer class=\"site-footer\">"+paragraph+"</footer>":paragraph)+Environment.NewLine);
        }

        const string FooterStart="<!-- agentic:footer-layout:start -->";
        const string FooterEnd="<!-- agentic:footer-layout:end -->";

        internal static FooterLayout ReadFooterLayout(string html) {
            string block=ManagedBlock(html,FooterStart,FooterEnd);
            if(block==null)return null;
            var result=new FooterLayout();
            foreach(Match token in Tokens.Matches(block)) {
                if(Tag(token,"div")&&FindAttribute(token,"data-agentic-footer-layout")!=null)
                    result.MapAddress=AttributeValue(FindAttribute(token,"data-map-address"));
                if(!Tag(token,"section")||FindAttribute(token,"data-footer-column")==null)continue;
                var column=FindRegion(block,item=>Tag(item,"section"),token.Index);
                if(column==null)continue;
                var fields=Read("<body>"+block.Substring(token.Index,column.Close.Index-token.Index)+"</section></body>");
                var heading=fields.FirstOrDefault(field=>field.Label=="Section heading");
                var text=fields.FirstOrDefault(field=>field.Label=="Paragraph");
                var data=new FooterColumn {Heading=heading==null?"":heading.Value,Text=text==null?"":text.Value};
                foreach(var link in fields.Where(field=>field.Attribute=="href")) {
                    var label=fields.FirstOrDefault(field=>field.LinkStart==link.LinkStart&&field.Attribute==null);
                    data.Links.Add(new KeyValuePair<string,string>(label==null?"":label.Value,link.Value));
                }
                result.Columns.Add(data);
            }
            return result;
        }

        internal static string SetFooterLayout(string html,FooterLayout layout) {
            string previous=ManagedBlock(html,FooterStart,FooterEnd);
            if(layout==null) {
                if(previous==null)return html;
                string generated="<footer class=\"site-footer\" data-agentic-footer=\"true\">"+previous+"</footer>";
                return html.Contains(generated)?html.Replace(generated,""):html.Replace(previous,"");
            }
            string map=(layout.MapAddress??"").Trim();
            if(layout.Columns.Count==0&&map=="")
                throw new InvalidOperationException("Add a column or enter a location for the map.");
            Func<string,string> encode=value=>WebUtility.HtmlEncode((value??"").Trim());
            var markup=new StringBuilder(FooterStart).Append("<div data-agentic-footer-layout=\"true\" data-map-address=\"")
                .Append(encode(map)).Append("\" style=\"box-sizing:border-box;width:100%;max-width:72rem;margin:0 auto;padding:1.5rem 20px;")
                .Append("display:grid;grid-template-columns:repeat(auto-fit,minmax(min(100%,14rem),1fr));gap:1.5rem;overflow-wrap:anywhere\">");
            foreach(var column in layout.Columns) {
                if(String.IsNullOrWhiteSpace(column.Heading)&&String.IsNullOrWhiteSpace(column.Text)&&column.Links.Count==0)
                    throw new InvalidOperationException("Fill in each footer column or remove the empty column.");
                markup.Append("<section data-footer-column=\"true\">");
                if(!String.IsNullOrWhiteSpace(column.Heading))
                    markup.Append("<h2 style=\"font-size:1.15rem;margin:0 0 .65rem\">").Append(encode(column.Heading)).Append("</h2>");
                if(!String.IsNullOrWhiteSpace(column.Text))
                    markup.Append("<p style=\"white-space:pre-line;margin:0 0 .75rem\">").Append(encode(column.Text)).Append("</p>");
                if(column.Links.Count>0)markup.Append("<ul style=\"list-style:none;margin:0;padding:0\">");
                foreach(var link in column.Links) {
                    if(String.IsNullOrWhiteSpace(link.Key)||String.IsNullOrWhiteSpace(link.Value))
                        throw new InvalidOperationException("Enter both the text and address for each footer link.");
                    var address=new SitePageField {Attribute="href",Quote='"',Label="Footer link address"}.Encode(link.Value);
                    markup.Append("<li style=\"margin:.35rem 0\"><a href=\"").Append(address).Append("\">").Append(encode(link.Key)).Append("</a></li>");
                }
                if(column.Links.Count>0)markup.Append("</ul>");
                markup.Append("</section>");
            }
            if(map!="") {
                string query=Uri.EscapeDataString(map);
                markup.Append("<section><h2 style=\"font-size:1.15rem;margin:0 0 .65rem\">Location</h2>")
                    .Append("<iframe title=\"Map of ").Append(encode(map)).Append("\" loading=\"lazy\" height=\"200\" ")
                    .Append("referrerpolicy=\"no-referrer\" style=\"width:100%;border:0;border-radius:.5rem\" src=\"https://www.google.com/maps?q=")
                    .Append(query).Append("&amp;output=embed\"></iframe><p><a href=\"https://www.google.com/maps/search/?api=1&amp;query=")
                    .Append(query).Append("\">Open in Google Maps</a></p></section>");
            }
            markup.Append("</div>").Append(FooterEnd);
            if(previous!=null)return html.Replace(previous,markup.ToString());
            var body=FindRegion(html,token=>Tag(token,"body"));
            if(body==null)throw new InvalidOperationException("This page needs a body section before adding a footer.");
            var footer=FindRegion(html,token=>Tag(token,"footer"),body.Open.Index+body.Open.Length,body.Close.Index);
            return footer==null?html.Insert(body.Close.Index,"<footer class=\"site-footer\" data-agentic-footer=\"true\">"+markup+"</footer>"):
                html.Insert(footer.Open.Index+footer.Open.Length,markup.ToString());
        }

        internal static bool HasBannerImage(string html) {
            var banner=FindRegion(html,IsBanner);
            if(banner==null)return false;
            return Tokens.Matches(html,banner.Open.Index+banner.Open.Length).Cast<Match>()
                .TakeWhile(token=>token.Index<banner.Close.Index)
                .Any(token=>Tag(token,"img")&&!token.Value.StartsWith("</"));
        }

        internal static string AddBannerImage(string html,string address) {
            var banner=FindRegion(html,IsBanner);
            var main=FindRegion(html,token=>Tag(token,"main"));
            if(banner==null&&main==null)throw new InvalidOperationException("This page needs a main content section before adding a banner image.");
            string markup="<figure class=\"agentic-banner\" style=\"max-width:72rem;margin:1.25rem auto;padding:0 1rem\">"+
                "<img src=\""+WebUtility.HtmlEncode(address)+"\" alt=\"\" style=\"display:block;width:100%;height:auto;max-height:32rem;object-fit:contain\">"+
                "</figure>";
            int index=main!=null?main.Open.Index+main.Open.Length:banner.Open.Index;
            return html.Insert(index,Environment.NewLine+markup+Environment.NewLine);
        }

        internal static string SetSharedBanner(string html,bool atTop,string address,string description,int alignment=0,string destination=null) {
            string position=atTop?"header":"footer";
            string start="<!-- agentic:shared-"+position+"-banner:start -->";
            string end="<!-- agentic:shared-"+position+"-banner:end -->";
            string margin=alignment==1?"1.25rem auto 1.25rem 0":alignment==2?"1.25rem 0 1.25rem auto":"1.25rem auto";
            string image="<img src=\""+WebUtility.HtmlEncode(address)+"\" alt=\""+WebUtility.HtmlEncode(description)+
                "\" style=\"display:block;"+(alignment==0?"width:100%;":"width:auto;max-width:100%;")+(alignment==2?"margin-left:auto;":"")+
                "height:auto;max-height:30rem;object-fit:contain\">";
            if(!String.IsNullOrWhiteSpace(destination)) {
                string link=new SitePageField {Attribute="href",Quote='"',Label="Banner link address"}.Encode(destination);
                string linkStyle="display:block;"+(alignment==0?"":"width:fit-content;max-width:100%;")+
                    (alignment==2?"margin-left:auto;":"");
                image="<a href=\""+link+"\" style=\""+linkStyle+"\">"+image+"</a>";
            }
            string markup=start+"<aside class=\"agentic-shared-"+position+"-banner\" data-banner-align=\""+alignment+
                "\" style=\"max-width:72rem;margin:"+margin+";padding:0 1rem\">"+image+"</aside>"+end;
            int existing=html.IndexOf(start,StringComparison.Ordinal),last=html.IndexOf(end,StringComparison.Ordinal);
            if(existing>=0||last>=0) {
                if(existing<0||last<existing||html.IndexOf(start,existing+start.Length,StringComparison.Ordinal)>=0||
                    html.IndexOf(end,last+end.Length,StringComparison.Ordinal)>=0)
                    throw new InvalidOperationException("The existing shared "+position+" banner could not be identified safely.");
                return html.Remove(existing,last+end.Length-existing).Insert(existing,markup);
            }
            var body=FindRegion(html,token=>Tag(token,"body"));
            if(body==null)throw new InvalidOperationException("This page has no body for the shared banner.");
            var main=FindRegion(html,token=>Tag(token,"main"),body.Open.Index+body.Open.Length,body.Close.Index);
            int insert;
            if(atTop) {
                var header=FindRegion(html,token=>Tag(token,"header"),body.Open.Index+body.Open.Length,main==null?body.Close.Index:main.Open.Index);
                insert=header!=null?header.Close.Index+header.Close.Length:main!=null?main.Open.Index:body.Open.Index+body.Open.Length;
            } else {
                var footer=FindRegion(html,token=>Tag(token,"footer"),main==null?body.Open.Index+body.Open.Length:
                    main.Close.Index+main.Close.Length,body.Close.Index);
                insert=footer==null?body.Close.Index:footer.Open.Index;
            }
            return html.Insert(insert,Environment.NewLine+markup+Environment.NewLine);
        }

        internal static string RemoveSharedBanner(string html,bool atTop) {
            string prefix="<!-- agentic:shared-"+(atTop?"header":"footer")+"-banner:";
            string block=ManagedBlock(html,prefix+"start -->",prefix+"end -->");
            return block==null?html:html.Replace(block,"");
        }

        internal static int BannerAlignment(string html,bool atTop) {
            string prefix="<!-- agentic:shared-"+(atTop?"header":"footer")+"-banner:";
            string block=ManagedBlock(html,prefix+"start -->",prefix+"end -->");
            return block==null?0:ReadChoice(block,"data-banner-align",2);
        }

        const string CtaStart="<!-- agentic:cta-widget:start -->", CtaEnd="<!-- agentic:cta-widget:end -->";

        internal static CtaWidget ReadCta(string html) {
            string block=ManagedBlock(html,CtaStart,CtaEnd);
            if(block==null)return null;
            var fields=Read("<body><main>"+block+"</main></body>");
            Func<string,string> get=label=>fields.Where(field=>field.Label==label).Select(field=>field.Value).FirstOrDefault()??"";
            return new CtaWidget { Title=get("Section heading"),Text=get("Paragraph"),Label=get("Link text"),Destination=get("Link destination"),
                Image=get("Image address"),Alt=get("Image description"),Layout=ReadChoice(block,"data-cta-layout",2),
                Position=ReadChoice(block,"data-cta-position",1),Design=ReadChoice(block,"data-cta-design",2) };
        }

        static int ReadChoice(string block,string key,int maximum) {
            var token=Tokens.Matches(block).Cast<Match>().FirstOrDefault(item=>Tag(item,"aside"));
            int value;
            return token!=null&&Int32.TryParse(AttributeValue(FindAttribute(token,key)),out value)&&value>=0&&value<=maximum?value:0;
        }

        internal static string SetCta(string html,CtaWidget value) {
            string previous=ManagedBlock(html,CtaStart,CtaEnd);
            if(previous!=null)html=html.Replace(previous,"");
            if(value==null)return html;
            if(String.IsNullOrWhiteSpace(value.Title)||String.IsNullOrWhiteSpace(value.Label)||String.IsNullOrWhiteSpace(value.Destination))
                throw new InvalidOperationException("Enter the CTA heading, button text, and link address.");
            if(value.Layout<0||value.Layout>2||value.Position<0||value.Position>1||value.Design<0||value.Design>2)
                throw new InvalidOperationException("Choose a supported CTA layout and design.");
            if(!String.IsNullOrWhiteSpace(value.Image)&&String.IsNullOrWhiteSpace(value.Alt))
                throw new InvalidOperationException("Describe the CTA image before saving.");
            var main=FindRegion(html,token=>Tag(token,"main"));
            if(main==null)throw new InvalidOperationException("This page needs a main content area for its CTA.");
            string address=new SitePageField {Attribute="href",Quote='"',Label="CTA link address"}.Encode(value.Destination);
            Func<string,string> escape=input=>WebUtility.HtmlEncode(input??"");
            string[] backgrounds={"#f3f6ff","#18244a","#fff0bc"}, colors={"#18244a","#ffffff","#352709"};
            string layout=value.Layout==0?"width:100%;min-width:0":"flex:1 1 16rem;min-width:0";
            string text="<div style=\""+layout+"\"><h2 style=\"margin-top:0;color:inherit\">"+escape(value.Title)+
                "</h2>"+(String.IsNullOrWhiteSpace(value.Text)?"":"<p style=\"color:inherit\">"+escape(value.Text)+"</p>")+
                "<a href=\""+address+"\" style=\"display:inline-block;padding:.65em 1.1em;border-radius:.4em;background:"+
                colors[value.Design]+";color:"+backgrounds[value.Design]+";font-weight:700\">"+escape(value.Label)+"</a></div>";
            string image=String.IsNullOrWhiteSpace(value.Image)?"":
                "<div style=\""+layout+"\"><a href=\""+address+"\" style=\"display:block\"><img src=\""+
                new SitePageField {Attribute="src",Quote='"',Label="CTA image address"}.Encode(value.Image)+"\" alt=\""+escape(value.Alt)+
                "\" style=\"display:block;width:100%;height:auto;border-radius:.4em\"></a></div>";
            string block=CtaStart+"<aside class=\"agentic-cta-widget\" data-cta-layout=\""+value.Layout+
                "\" data-cta-position=\""+value.Position+"\" data-cta-design=\""+value.Design+
                "\" style=\"max-width:68rem;margin:1.5rem auto;padding:1.25rem;border-radius:.7em;background:"+
                backgrounds[value.Design]+";color:"+colors[value.Design]+
                ";display:flex;flex-wrap:wrap;align-items:center;gap:1rem;"+(value.Layout==0?"flex-direction:column;align-items:stretch;":"")+"\">"+
                (value.Layout==2?text+image:image+text)+"</aside>"+CtaEnd;
            int index=value.Position==0?main.Open.Index+main.Open.Length:main.Close.Index;
            return html.Insert(index,block);
        }

        // The link around an image (empty when it is not clickable).
        internal static string ImageLink(string html,int imageStart) {
            var before=Regex.Match(html.Substring(0,imageStart),@"<a\b[^>]*\bhref=[""']([^""']*)[""'][^>]*>\s*$",RegexOptions.IgnoreCase);
            return before.Success?WebUtility.HtmlDecode(before.Groups[1].Value):"";
        }

        // Make an image clickable, change where it goes, or (empty link) make it a plain image again.
        internal static string SetImageLink(string html,int imageStart,string link) {
            var img=Regex.Match(html.Substring(imageStart),@"^<img\b[^>]*>",RegexOptions.IgnoreCase);
            if(!img.Success)throw new InvalidOperationException("This image changed. Select the page again and try once more.");
            int imgEnd=imageStart+img.Length;
            var before=Regex.Match(html.Substring(0,imageStart),@"<a\b[^>]*>\s*$",RegexOptions.IgnoreCase);
            var after=Regex.Match(html.Substring(imgEnd),@"^\s*</a\s*>",RegexOptions.IgnoreCase);
            bool wrapped=before.Success&&after.Success;
            string encoded=String.IsNullOrWhiteSpace(link)?null:new SitePageField {Attribute="href",Quote='"',Label="Image link"}.Encode(link);
            if(wrapped) {
                if(encoded==null) return html.Remove(imgEnd,after.Length).Remove(before.Index,before.Length);
                string tag=Regex.IsMatch(before.Value,@"\bhref=",RegexOptions.IgnoreCase)
                    ?Regex.Replace(before.Value,@"\bhref=(""[^""]*""|'[^']*'|[^\s>]+)","href=\""+encoded+"\"",RegexOptions.IgnoreCase)
                    :before.Value.Insert(2," href=\""+encoded+"\"");
                return html.Remove(before.Index,before.Length).Insert(before.Index,tag);
            }
            if(encoded==null)return html;
            return html.Insert(imgEnd,"</a>").Insert(imageStart,"<a href=\""+encoded+"\" style=\"display:block\">");
        }

        // After a page is deleted: remove links to it. Menu items and list/card entries (li, article) are removed;
        // links inside normal text become plain text, so no broken links remain.
        internal static string RemoveLinksTo(string html,string route) {
            string path=route.TrimEnd('/');
            var link=new Regex(@"<a\b[^>]*\bhref=[""'](?:https?://[^/""']+)?"+Regex.Escape(path)+@"/?(?:[#?][^""']*)?[""'][^>]*>([\s\S]*?)</a\s*>",RegexOptions.IgnoreCase);
            for(int guard=0;guard<200;guard++) {
                var m=link.Match(html);
                if(!m.Success)break;
                string tag; int start;
                var chain=EnclosingTags(html,m.Index);
                tag=chain.Count>0?chain[0].Item1:""; start=chain.Count>0?chain[0].Item2:-1;
                // A link in a card's heading (or a list item's paragraph) removes the whole card or item;
                // a link in normal text (even inside a blog article) just becomes plain text.
                if(chain.Count>1&&Regex.IsMatch(tag,"^h[1-6]$")&&(chain[1].Item1=="article"||chain[1].Item1=="li")){tag=chain[1].Item1;start=chain[1].Item2;}
                else if(chain.Count>1&&tag=="p"&&chain[1].Item1=="li"){tag="li";start=chain[1].Item2;}
                if(tag=="li"||tag=="article") {
                    var region=FindRegion(html,token=>token.Index==start&&Tag(token,tag),start);
                    if(region!=null){html=html.Remove(region.Open.Index,region.Close.Index+region.Close.Length-region.Open.Index);continue;}
                }
                html=(tag=="nav"||tag=="header"||tag=="footer")?html.Remove(m.Index,m.Length):html.Remove(m.Index,m.Length).Insert(m.Index,m.Groups[1].Value);
            }
            return html;
        }

        // Innermost meaningful element that contains a position (li, article, nav, header, footer, p, headings, td, section, div, main).
        static List<Tuple<string,int>> EnclosingTags(string html,int index) {
            var stack=new List<Tuple<string,int>>();
            foreach(Match token in Tokens.Matches(html)) {
                if(token.Index>=index)break;
                string name=token.Groups["tag"].Value.ToLowerInvariant();
                if(name==""||VoidTags.Contains(name)||token.Value.EndsWith("/>"))continue;
                if(token.Value.StartsWith("</")) { int at=stack.FindLastIndex(t=>t.Item1==name); if(at>=0)stack.RemoveRange(at,stack.Count-at); }
                else stack.Add(Tuple.Create(name,token.Index));
            }
            var wanted=new HashSet<string>{"li","article","nav","header","footer","p","h1","h2","h3","h4","h5","h6","td","section","div","main","body"};
            var chain=new List<Tuple<string,int>>();
            for(int i=stack.Count-1;i>=0;i--) if(wanted.Contains(stack[i].Item1)) chain.Add(stack[i]);
            return chain;
        }
        static void EnclosingTag(string html,int index,out string tag,out int start) {
            var stack=new List<Tuple<string,int>>();
            foreach(Match token in Tokens.Matches(html)) {
                if(token.Index>=index)break;
                string name=token.Groups["tag"].Value.ToLowerInvariant();
                if(name==""||VoidTags.Contains(name)||token.Value.EndsWith("/>"))continue;
                if(token.Value.StartsWith("</")) { int at=stack.FindLastIndex(t=>t.Item1==name); if(at>=0)stack.RemoveRange(at,stack.Count-at); }
                else stack.Add(Tuple.Create(name,token.Index));
            }
            var wanted=new HashSet<string>{"li","article","nav","header","footer","p","h1","h2","h3","h4","h5","h6","td","section","div","main","body"};
            for(int i=stack.Count-1;i>=0;i--) if(wanted.Contains(stack[i].Item1)) { tag=stack[i].Item1; start=stack[i].Item2; return; }
            tag=""; start=-1;
        }

        internal static int RefreshCtas(string folder) {
            int changed=0;
            foreach(string path in SiteEditor.SiteFiles(folder).Where(p=>Regex.IsMatch(p,@"\.html?$",RegexOptions.IgnoreCase))) {
                string html=System.IO.File.ReadAllText(path);
                string block=ManagedBlock(html,CtaStart,CtaEnd);
                if(block==null||!Regex.IsMatch(block,@"<img\b",RegexOptions.IgnoreCase)||Regex.IsMatch(block,@"<a\b[^>]*>\s*<img\b",RegexOptions.IgnoreCase))continue;
                string updated;
                try { updated=SetCta(html,ReadCta(html)); } catch { continue; }
                if(updated==html)continue;
                var time=System.IO.File.GetLastWriteTimeUtc(path);
                System.IO.File.WriteAllText(path,updated);
                System.IO.File.SetLastWriteTimeUtc(path,time);
                changed++;
            }
            return changed;
        }

        // Site-wide footer notices: an age / responsible-gambling line and a content disclosure, at the top of the footer.
        const string NoticeStart="<!-- agentic:footer-notice:start -->", NoticeEnd="<!-- agentic:footer-notice:end -->";
        internal static FooterNotice ReadFooterNotice(string html) {
            string block=ManagedBlock(html,NoticeStart,NoticeEnd);
            if(block==null)return null;
            var m=Regex.Match(block,@"data-agentic-notice=""([^""]*)""");
            try { return m.Success?new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<FooterNotice>(WebUtility.HtmlDecode(m.Groups[1].Value)):null; } catch { return null; }
        }
        internal static string SetFooterNotice(string html,FooterNotice notice) {
            string previous=ManagedBlock(html,NoticeStart,NoticeEnd);
            if(previous!=null)html=html.Replace(previous,"");
            if(notice==null)return html;
            Func<string,string> e=v=>WebUtility.HtmlEncode((v??"").Trim());
            bool age=!String.IsNullOrWhiteSpace(notice.notice), disclosure=!String.IsNullOrWhiteSpace(notice.text);
            if(!age&&!disclosure)return html;
            var block=new StringBuilder(NoticeStart);
            block.Append("<div class=\"agentic-footer-notice\" data-agentic-notice=\""+e(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(notice))+"\" style=\"max-width:72rem;margin:0 auto;padding:1.25rem 1rem .25rem;font-size:.95rem;line-height:1.65\">");
            if(age) {
                block.Append("<p style=\"display:flex;align-items:center;gap:.65rem;margin:0 0 1rem\">");
                if(!String.IsNullOrWhiteSpace(notice.badge))block.Append("<span style=\"display:inline-block;flex:none;border:2px solid #c0262d;color:#c0262d;font-weight:800;border-radius:.4rem;padding:.05rem .45rem;line-height:1.5\">"+e(notice.badge)+"</span>");
                block.Append("<span>"+e(notice.notice)+"</span></p>");
            }
            if(age&&disclosure)block.Append("<hr style=\"border:0;border-top:1px solid rgba(127,127,127,.35);margin:0 0 1rem\">");
            if(disclosure) {
                if(!String.IsNullOrWhiteSpace(notice.heading))block.Append("<p style=\"margin:0 0 .35rem\"><strong>"+e(notice.heading)+"</strong></p>");
                block.Append("<p style=\"margin:0 0 1rem;opacity:.85\">"+e(notice.text)+"</p>");
            }
            block.Append("<hr style=\"border:0;border-top:1px solid rgba(127,127,127,.35);margin:0\"></div>"+NoticeEnd);
            var body=FindRegion(html,token=>Tag(token,"body"));
            if(body==null)throw new InvalidOperationException("This page has no body for the footer notices.");
            var footer=FindRegion(html,token=>Tag(token,"footer"),body.Open.Index+body.Open.Length,body.Close.Index);
            int at=footer!=null?footer.Open.Index+footer.Open.Length:body.Close.Index;
            return html.Insert(at,block.ToString());
        }

        // ---- Site buttons: one managed button in the navigation menu and one in the header, the same on every page.
        static string ButtonStart(string place){return "<!-- agentic:"+place+"-button:start -->";}
        static string ButtonEnd(string place){return "<!-- agentic:"+place+"-button:end -->";}
        internal static SiteButton ReadSiteButton(string html,string place) {
            string block=ManagedBlock(html,ButtonStart(place),ButtonEnd(place));
            if(block==null)return null;
            var m=Regex.Match(block,@"data-agentic-button=""([^""]*)""");
            try { return m.Success?new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<SiteButton>(WebUtility.HtmlDecode(m.Groups[1].Value)):null; } catch { return null; }
        }
        internal static string SiteButtonMarkup(SiteButton button,string place) {
            if(button==null||String.IsNullOrWhiteSpace(button.text)||String.IsNullOrWhiteSpace(button.link))throw new InvalidOperationException("Enter the button text and where it goes.");
            string color=IsMenuColor(button.color)?button.color.ToUpperInvariant():"#F3C34B";
            string address=new SitePageField { Attribute="href", Quote='"', Label="Button link" }.Encode(button.link.Trim());
            var rel=new List<string>();
            if(button.newTab)rel.Add("noopener");
            if(button.sponsored){rel.Add("sponsored");rel.Add("nofollow");}
            string style="display:inline-block;padding:.5rem 1.1rem;border-radius:999px;font-weight:700;line-height:1.25;text-decoration:none;white-space:nowrap;"+
                (place=="header"?"margin-left:.75rem;align-self:center;":"")+
                (button.outline?"background:transparent;border:2px solid "+color+";color:"+color+";":"background:"+color+";border:2px solid "+color+";color:"+MenuInk(color)+";");
            string json=WebUtility.HtmlEncode(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(button));
            return "<a class=\"agentic-"+place+"-button\" href=\""+address+"\""+(button.newTab?" target=\"_blank\"":"")+(rel.Count>0?" rel=\""+String.Join(" ",rel)+"\"":"")+
                " data-agentic-button=\""+json+"\" style=\""+style+"\">"+WebUtility.HtmlEncode(button.text.Trim())+"</a>";
        }
        internal static string SetSiteButton(string html,string place,SiteButton button) {
            if(place!="menu"&&place!="header")throw new ArgumentException("place");
            string previous=ManagedBlock(html,ButtonStart(place),ButtonEnd(place));
            if(previous!=null)html=html.Replace(previous,"");
            if(button==null)return html;
            string link=SiteButtonMarkup(button,place);
            var body=FindRegion(html,token=>Tag(token,"body"));
            if(body==null)throw new InvalidOperationException("This page has no body for the button.");
            var main=FindRegion(html,token=>Tag(token,"main"),body.Open.Index+body.Open.Length,body.Close.Index);
            int limit=main==null?body.Close.Index:main.Open.Index;
            var header=FindRegion(html,token=>Tag(token,"header"),body.Open.Index+body.Open.Length,limit);
            Region nav=header==null?null:FindRegion(html,token=>Tag(token,"nav"),header.Open.Index+header.Open.Length,header.Close.Index);
            if(nav==null)nav=FindRegion(html,token=>Tag(token,"nav"),body.Open.Index+body.Open.Length,limit);
            if(place=="menu") {
                if(nav==null)throw new InvalidOperationException("This page has no navigation menu.");
                var list=FindRegion(html,token=>Tag(token,"ul")||Tag(token,"ol"),nav.Open.Index+nav.Open.Length,nav.Close.Index);
                string item=list==null?link:"<li class=\"agentic-menu-button-item\" style=\"display:flex;align-items:center\">"+link+"</li>";
                return html.Insert(list==null?nav.Close.Index:list.Close.Index,ButtonStart(place)+item+ButtonEnd(place));
            }
            // Header: after the navigation inside the header, so it sits on the right and stays visible on phones.
            if(header==null&&nav==null)throw new InvalidOperationException("This page has no site header.");
            int at=header!=null?(nav!=null&&nav.Close.Index<header.Close.Index?nav.Close.Index+nav.Close.Length:header.Close.Index):nav.Close.Index+nav.Close.Length;
            return html.Insert(at,ButtonStart(place)+link+ButtonEnd(place));
        }

        internal static string RemovePageImage(string html,int ordinal) {
            var fields=Read(html).Where(field=>field.Attribute=="src").ToList();
            if(ordinal<0||ordinal>=fields.Count)throw new InvalidOperationException("This image could not be identified.");
            var fieldToRemove=fields[ordinal];
            var token=Tokens.Match(html,fieldToRemove.ElementStart);
            if(!Tag(token,"img")||token.Index!=fieldToRemove.ElementStart)
                throw new InvalidOperationException("This image could not be identified.");
            if(fieldToRemove.Group=="CTA widget") {
                var cta=ReadCta(html);
                if(cta==null)throw new InvalidOperationException("This CTA image could not be identified.");
                cta.Image="";cta.Alt="";cta.Layout=0;
                return SetCta(html,cta);
            }
            var figure=FindRegion(html,item=>Tag(item,"figure")&&IsBanner(item));
            if(figure!=null&&figure.Open.Index<token.Index&&figure.Close.Index>token.Index) {
                int body=figure.Open.Index+figure.Open.Length;
                if(html.Substring(body,token.Index-body).Trim()==""&&
                    html.Substring(token.Index+token.Length,figure.Close.Index-token.Index-token.Length).Trim()=="")
                    return html.Remove(figure.Open.Index,figure.Close.Index+figure.Close.Length-figure.Open.Index);
            }
            return html.Remove(token.Index,token.Length);
        }

        internal static string AddPageBlock(string html,string kind,string text,string address=null,string link=null) {
            var main=FindRegion(html,token=>Tag(token,"main"));
            if(main==null)throw new InvalidOperationException("This page needs a main content area before adding a block.");
            if(String.IsNullOrWhiteSpace(text))throw new InvalidOperationException("Enter some text for the block.");
            string encoded=WebUtility.HtmlEncode(text.Trim());
            string block;
            switch(kind) {
                case "heading": block="<h2>"+encoded+"</h2>";break;
                case "paragraph": block="<p>"+encoded+"</p>";break;
                case "image":
                    block="<img src=\""+new SitePageField {Attribute="src",Quote='"',Label="Image address"}.Encode(address)+
                        "\" alt=\""+encoded+"\" style=\"display:block;max-width:100%;height:auto\">";
                    if(!String.IsNullOrWhiteSpace(link))
                        block="<a href=\""+new SitePageField {Attribute="href",Quote='"',Label="Image link"}.Encode(link)+"\" style=\"display:block\">"+block+"</a>";
                    break;
                case "button":
                    if(String.IsNullOrWhiteSpace(address))throw new InvalidOperationException("Enter a link address.");
                    block="<a class=\"btn\" href=\""+new SitePageField {Attribute="href",Quote='"',Label="Link address"}.Encode(address)+
                        "\" style=\"display:inline-block;padding:.65em 1em;border:1px solid currentColor;border-radius:.35em\">"+encoded+"</a>";
                    break;
                default: throw new InvalidOperationException("Choose a supported block type.");
            }
            return html.Insert(main.Close.Index,Environment.NewLine+
                "<div class=\"agentic-content-block\" style=\"width:calc(100% - 2rem);max-width:65ch;margin:1rem auto;overflow-wrap:anywhere\">"+
                block+"</div>"+Environment.NewLine);
        }

        const string DraftStart="<!-- agentic:homepage-draft:start -->";
        const string DraftEnd="<!-- agentic:homepage-draft:end -->";

        internal static string WithoutHomepageDraft(string html) {
            int start=html.IndexOf(DraftStart,StringComparison.Ordinal);
            int end=html.IndexOf(DraftEnd,StringComparison.Ordinal);
            if(start<0 && end<0)return html;
            if(start<0 || end<start || html.IndexOf(DraftStart,start+DraftStart.Length,StringComparison.Ordinal)>=0 ||
                html.IndexOf(DraftEnd,end+DraftEnd.Length,StringComparison.Ordinal)>=0)
                throw new InvalidOperationException("The previous homepage draft could not be identified safely.");
            return html.Remove(start,end+DraftEnd.Length-start);
        }

        internal static string MainCopy(string html) {
            return String.Join(" ",Read(html).Where(field=>field.MainContent&&field.Attribute==null).Select(field=>field.Value));
        }

        internal static int WordCount(string content) {
            return Regex.Matches(content,@"\S+").Count;
        }

        internal static string AddHomepageDraft(string html,HomepageDraft draft,int minimum=0,int maximum=5000,bool post=false) {
            html=WithoutHomepageDraft(html);
            int insertAt;
            if(post) {
                var body=PostRegion(html);
                if(body==null)throw new InvalidOperationException("This post has no article area for new sections.");
                insertAt=body.Close.Index;
            } else {
                var mainEnd=Tokens.Matches(html).Cast<Match>().LastOrDefault(token=>
                    token.Value.StartsWith("</") && String.Equals(token.Groups["tag"].Value,"main",StringComparison.OrdinalIgnoreCase));
                if(mainEnd==null)throw new InvalidOperationException("This homepage has no main content area for a draft.");
                insertAt=mainEnd.Index;
            }
            var content=new StringBuilder(DraftStart).AppendLine();
            content.AppendLine(post?"<div class=\"agentic-post-content\">":"<div class=\"agentic-homepage-content\" style=\"width:calc(100% - 2rem);max-width:65ch;margin:2rem auto 3rem;overflow-wrap:anywhere\">");
            content.Append(DraftSectionsHtml(draft));
            content.AppendLine("</div>").Append(DraftEnd);
            string result=html.Insert(insertAt,content.ToString());
            int total=post?WordCount(PostText(result)):WordCount(MainCopy(result));
            if(total<minimum||total>maximum)
                throw new InvalidOperationException("The finished "+(post?"post":"homepage")+" has "+total.ToString("N0")+" words. Choose a draft within the selected range.");
            return result;
        }

        static string DraftSectionsHtml(HomepageDraft draft) {
            var content=new StringBuilder();
            foreach(var section in draft.sections) {
                content.AppendLine("<section>");
                content.Append("<h2>").Append(WebUtility.HtmlEncode(section.heading)).AppendLine("</h2>");
                foreach(string paragraph in section.paragraphs)
                    content.Append("<p>").Append(WebUtility.HtmlEncode(paragraph)).AppendLine("</p>");
                if(section.link!=null) {
                    string destination=section.link.destination;
                    if(!Regex.IsMatch(destination??"",@"^/(?!/)[a-zA-Z0-9_/%.-]+$"))
                        throw new InvalidOperationException("The draft returned an invalid internal link.");
                    content.Append("<p><a href=\"").Append(WebUtility.HtmlEncode(destination)).Append("\">")
                        .Append(WebUtility.HtmlEncode(section.link.label)).AppendLine("</a></p>");
                }
                content.AppendLine("</section>");
            }
            return content.ToString();
        }

        // ---- Blog posts: the article body is the first <article> inside <main> (or <main> itself). ----
        const string PostStart="<!-- agentic:post-body:start -->", PostEnd="<!-- agentic:post-body:end -->";
        static readonly Regex KeepBefore=new Regex(@"byline|meta|crumb|breadcrumb|date|hero|featured|post-header|article-header",RegexOptions.IgnoreCase);
        static readonly Regex KeepAfter=new Regex(@"source|reference|related|callout|cta|faq|author|share|disclosure|affiliate|next|prev",RegexOptions.IgnoreCase);

        static Region PostRegion(string html) {
            var main=FindRegion(html,token=>Tag(token,"main"));
            int start=main==null?0:main.Open.Index+main.Open.Length, end=main==null?Int32.MaxValue:main.Close.Index;
            return FindRegion(html,token=>Tag(token,"article"),start,end)??main;
        }

        // Top-level elements inside a region as (start, end, opening tag). Throws when the markup cannot be followed safely.
        static List<Tuple<int,int,Match>> TopLevel(string html,Region region) {
            var list=new List<Tuple<int,int,Match>>();
            int depth=0, childStart=-1; Match opening=null;
            foreach(Match token in Tokens.Matches(html,region.Open.Index+region.Open.Length)) {
                if(token.Index>=region.Close.Index)break;
                string tag=token.Groups["tag"].Value;
                if(tag=="") {
                    if(depth==0&&token.Groups["raw"].Success)list.Add(Tuple.Create(token.Index,token.Index+token.Length,token));
                    continue;
                }
                bool closing=token.Value.StartsWith("</"), isVoid=VoidTags.Contains(tag.ToLowerInvariant())||token.Value.EndsWith("/>");
                if(depth==0) {
                    if(closing)throw new InvalidOperationException("The post body could not be identified safely. Edit it directly instead.");
                    if(isVoid){list.Add(Tuple.Create(token.Index,token.Index+token.Length,token));continue;}
                    childStart=token.Index;opening=token;depth=1;continue;
                }
                if(closing){if(--depth==0)list.Add(Tuple.Create(childStart,token.Index+token.Length,opening));}
                else if(!isVoid)depth++;
            }
            if(depth!=0)throw new InvalidOperationException("The post body could not be identified safely. Edit it directly instead.");
            return list;
        }

        static string Identity(Match opening) {
            string value=opening.Value;
            var all=Regex.Matches(value,@"\b(?:class|id)\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))",RegexOptions.IgnoreCase).Cast<Match>()
                .Select(x=>x.Groups[1].Value+x.Groups[2].Value+x.Groups[3].Value);
            return String.Join(" ",all);
        }

        // Plain text of the post's article body (used as reference for AI drafts and for word counts).
        internal static string PostText(string html) {
            var body=PostRegion(html);
            if(body==null)return "";
            string inner=html.Substring(body.Open.Index+body.Open.Length,body.Close.Index-body.Open.Index-body.Open.Length);
            inner=Regex.Replace(inner,@"<(script|style|svg|template|noscript)\b[\s\S]*?</\1\s*>|<!--[\s\S]*?-->","",RegexOptions.IgnoreCase);
            return WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(inner,@"<[^>]+>"," "),@"\s+"," ")).Trim();
        }

        // Replace the post's body with the draft. Keeps the heading, byline, images and dates at the top,
        // and sources, related posts, CTAs, FAQs and disclosures at the bottom.
        internal static string RewritePost(string html,HomepageDraft draft,int minimum,int maximum) {
            html=WithoutHomepageDraft(html);
            var body=PostRegion(html);
            if(body==null)throw new InvalidOperationException("This post has no article area to rewrite.");
            var before=new StringBuilder(); var after=new StringBuilder();
            foreach(var child in TopLevel(html,body)) {
                string tag=child.Item3.Groups["tag"].Success&&child.Item3.Groups["tag"].Value!=""?child.Item3.Groups["tag"].Value.ToLowerInvariant():child.Item3.Groups["raw"].Value.ToLowerInvariant();
                string id=Identity(child.Item3);
                string block=html.Substring(child.Item1,child.Item2-child.Item1);
                if(tag=="h1"||tag=="header"||tag=="figure"||tag=="img"||tag=="picture"||tag=="time"||KeepBefore.IsMatch(id))before.AppendLine(block);
                else if(tag=="script"||tag=="style"||tag=="template"||KeepAfter.IsMatch(id)||(tag=="aside"))after.AppendLine(block);
            }
            string draftHtml=DraftSectionsHtml(draft);
            int words=WordCount(WebUtility.HtmlDecode(Regex.Replace(draftHtml,@"<[^>]+>"," ")));
            if(words<minimum||words>maximum)
                throw new InvalidOperationException("The new post body has "+words.ToString("N0")+" words. Choose a draft within the selected range.");
            string inner=Environment.NewLine+before+PostStart+Environment.NewLine+draftHtml+PostEnd+Environment.NewLine+after;
            int start=body.Open.Index+body.Open.Length;
            return html.Remove(start,body.Close.Index-start).Insert(start,inner);
        }

        internal static string ApplyHomepageSeo(string html,HomepageSeo seo) {
            var head=FindRegion(html,token=>Tag(token,"head"));
            if(head==null)throw new InvalidOperationException("The homepage has no page head for SEO settings.");
            var title=FindRegion(html,token=>Tag(token,"title"),head.Open.Index+head.Open.Length,head.Close.Index);
            string encoded=WebUtility.HtmlEncode(seo.title);
            if(title==null)html=html.Insert(head.Close.Index,"<title>"+encoded+"</title>"+Environment.NewLine);
            else {
                int start=title.Open.Index+title.Open.Length;
                html=html.Remove(start,title.Close.Index-start).Insert(start,encoded);
            }
            var description=Read(html).FirstOrDefault(field=>field.Group=="Page head"&&field.Label=="Search description");
            if(description!=null)return Apply(html,new Dictionary<SitePageField,string>{{description,seo.description}});
            head=FindRegion(html,token=>Tag(token,"head"));
            return html.Insert(head.Close.Index,"<meta name=\"description\" content=\""+
                WebUtility.HtmlEncode(seo.description)+"\">"+Environment.NewLine);
        }

        const string FaqStart="<!-- agentic:faq:start -->", FaqEnd="<!-- agentic:faq:end -->";
        const string FaqSchemaStart="<!-- agentic:faq-schema:start -->", FaqSchemaEnd="<!-- agentic:faq-schema:end -->";

        static string ManagedBlock(string html,string start,string end) {
            int a=html.IndexOf(start,StringComparison.Ordinal), b=html.IndexOf(end,StringComparison.Ordinal);
            if(a<0&&b<0)return null;
            if(a<0||b<a||html.IndexOf(start,a+start.Length,StringComparison.Ordinal)>=0||
                html.IndexOf(end,b+end.Length,StringComparison.Ordinal)>=0)
                throw new InvalidOperationException("An existing SEO block could not be identified safely.");
            return html.Substring(a,b+end.Length-a);
        }

        static string JsonScript(object value) {
            string json=new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(value)
                .Replace("<","\\u003c").Replace(">","\\u003e").Replace("&","\\u0026");
            return "<script type=\"application/ld+json\">"+json+"</script>";
        }

        internal static string AddFaq(string html,string question,string answer,bool includeSchema) {
            if(String.IsNullOrWhiteSpace(question)||String.IsNullOrWhiteSpace(answer))
                throw new InvalidOperationException("Enter a question and an answer.");
            string item="<details><summary>"+WebUtility.HtmlEncode(question.Trim())+"</summary><p>"+
                WebUtility.HtmlEncode(answer.Trim())+"</p></details>"+Environment.NewLine;
            string block=ManagedBlock(html,FaqStart,FaqEnd);
            if(block==null) {
                var main=FindRegion(html,token=>Tag(token,"main"));
                if(main==null)throw new InvalidOperationException("This page needs a main content area for its FAQ.");
                html=html.Insert(main.Close.Index,Environment.NewLine+FaqStart+
                    "<section aria-label=\"Frequently asked questions\" style=\"width:calc(100% - 2rem);max-width:65ch;margin:2rem auto\">"+
                    "<h2>Frequently asked questions</h2>"+item+"</section>"+FaqEnd+Environment.NewLine);
            } else {
                int end=block.LastIndexOf("</section>",StringComparison.OrdinalIgnoreCase);
                if(end<0)throw new InvalidOperationException("The existing FAQ section is incomplete.");
                html=html.Replace(block,block.Insert(end,item));
            }
            return SyncFaqSchema(html,includeSchema);
        }

        internal static bool HasManagedFaqSchema(string html) {
            return ManagedBlock(html,FaqSchemaStart,FaqSchemaEnd)!=null;
        }

        internal static string SyncFaqSchema(string html,bool includeSchema) {
            string old=ManagedBlock(html,FaqSchemaStart,FaqSchemaEnd);
            if(!includeSchema)return old==null?html:html.Replace(old,"");
            string section=ManagedBlock(html,FaqStart,FaqEnd);
            if(section==null)throw new InvalidOperationException("Add a visible FAQ before enabling FAQ schema.");
            var pairs=Regex.Matches(section,@"<details><summary>(?<question>[^<]*)</summary><p>(?<answer>[^<]*)</p></details>",
                RegexOptions.CultureInvariant).Cast<Match>().Select(item=>new {
                    question=WebUtility.HtmlDecode(item.Groups["question"].Value),
                    answer=WebUtility.HtmlDecode(item.Groups["answer"].Value)
                }).ToArray();
            if(pairs.Length==0||pairs.Length!=Regex.Matches(section,@"<details\b",RegexOptions.IgnoreCase).Count||
                pairs.Any(item=>String.IsNullOrWhiteSpace(item.question)||String.IsNullOrWhiteSpace(item.answer)))
                throw new InvalidOperationException("The visible FAQ needs a question and answer before saving schema.");
            var items=pairs.Select(item=>new Dictionary<string,object>{
                {"@type","Question"},{"name",item.question},
                {"acceptedAnswer",new Dictionary<string,object>{{"@type","Answer"},{"text",item.answer}}}
            }).ToArray();
            string without=old==null?html:html.Replace(old,"");
            if(Regex.IsMatch(without,@"[""']@type[""']\s*:\s*[""']FAQPage[""']",RegexOptions.IgnoreCase))
                throw new InvalidOperationException("This page already has FAQ schema. Turn off the optional FAQ schema to keep the existing markup.");
            string script=FaqSchemaStart+JsonScript(new Dictionary<string,object>{
                {"@context","https://schema.org"},{"@type","FAQPage"},{"mainEntity",items}
            })+FaqSchemaEnd;
            if(old!=null)return html.Replace(old,script);
            var head=FindRegion(html,token=>Tag(token,"head"));
            if(head==null)throw new InvalidOperationException("This page has no page head for its FAQ schema.");
            return html.Insert(head.Close.Index,script+Environment.NewLine);
        }

        internal static string PageCanonical(string html) {
            var token=Tokens.Matches(html).Cast<Match>().FirstOrDefault(item=>Tag(item,"link")&&
                String.Equals(AttributeValue(FindAttribute(item,"rel")),"canonical",StringComparison.OrdinalIgnoreCase));
            return token==null?"":AttributeValue(FindAttribute(token,"href"));
        }

        internal static string AddGoogleVerification(string html,string input) {
            string code=input.Trim();
            var meta=Tokens.Match(code);
            if(meta.Success&&meta.Length==code.Length&&Tag(meta,"meta")&&
                String.Equals(AttributeValue(FindAttribute(meta,"name")),"google-site-verification",StringComparison.OrdinalIgnoreCase))
                code=AttributeValue(FindAttribute(meta,"content"));
            if(!Regex.IsMatch(code,@"\A[A-Za-z0-9_\-]{10,256}\z"))
                throw new InvalidOperationException("Paste the HTML verification tag or its code from Google Search Console.");
            var head=FindRegion(html,token=>Tag(token,"head"));
            if(head==null)throw new InvalidOperationException("The homepage needs a head section for the verification tag.");
            if(Tokens.Matches(html,head.Open.Index+head.Open.Length).Cast<Match>().TakeWhile(token=>token.Index<head.Close.Index)
                .Any(token=>Tag(token,"meta")&&String.Equals(AttributeValue(FindAttribute(token,"name")),
                    "google-site-verification",StringComparison.OrdinalIgnoreCase)&&AttributeValue(FindAttribute(token,"content"))==code))
                return html;
            return html.Insert(head.Close.Index,"<meta name=\"google-site-verification\" content=\""+code+"\">"+Environment.NewLine);
        }

        internal static bool DiscouragesIndexing(string html) {
            return Tokens.Matches(html).Cast<Match>().Any(item=>Tag(item,"meta")&&
                Regex.IsMatch(AttributeValue(FindAttribute(item,"name")),@"^(?:robots|googlebot)$",RegexOptions.IgnoreCase)&&
                Regex.IsMatch(AttributeValue(FindAttribute(item,"content")),@"\b(?:noindex|none)\b",RegexOptions.IgnoreCase));
        }

        internal static string AddWebPageSchema(string html) {
            var fields=Read(html);
            var title=fields.FirstOrDefault(field=>field.Label=="Page title");
            if(title==null)throw new InvalidOperationException("Add a page title in Search & browser first.");
            string canonical=PageCanonical(html);
            Uri url;
            if(!Uri.TryCreate(canonical,UriKind.Absolute,out url)||(url.Scheme!="http"&&url.Scheme!="https")||url.UserInfo!="")
                throw new InvalidOperationException("A canonical website address is required for WebPage schema.");
            const string start="<!-- agentic:webpage-schema:start -->", end="<!-- agentic:webpage-schema:end -->";
            string old=ManagedBlock(html,start,end);
            string without=old==null?html:html.Replace(old,"");
            if(Regex.IsMatch(without,@"[""']@type[""']\s*:\s*[""']WebPage[""']",RegexOptions.IgnoreCase))
                throw new InvalidOperationException("This page already has WebPage schema.");
            var schema=new Dictionary<string,object>{{"@context","https://schema.org"},{"@type","WebPage"},{"name",title.Value},{"url",canonical}};
            var description=fields.FirstOrDefault(field=>field.Label=="Search description");
            if(description!=null&&!String.IsNullOrWhiteSpace(description.Value))schema.Add("description",description.Value);
            string script=start+JsonScript(schema)+end;
            if(old!=null)return html.Replace(old,script);
            var head=FindRegion(html,token=>Tag(token,"head"));
            if(head==null)throw new InvalidOperationException("This page has no page head for its schema.");
            return html.Insert(head.Close.Index,script+Environment.NewLine);
        }

        internal static string RefreshManagedSchemas(string html) {
            if(HasManagedFaqSchema(html))html=SyncFaqSchema(html,true);
            if(html.Contains("<!-- agentic:webpage-schema:start -->"))html=AddWebPageSchema(html);
            return html;
        }

        internal static string SelfCheck() {
            const string html="<title>Page</title><body><script>\"<h1>Do not expose</h1>\"</script><!-- hidden --><main><h1>Hello <em>world</em></h1><a href=/old>Go</a><img src='/a.webp' alt='Old'><picture><img src='/responsive.webp' alt='Example'></picture></main></body>";
            var fields=Read(html);
            var heading=fields.Single(field=>field.Value=="Hello");
            var destination=fields.Single(field=>field.Attribute=="href");
            var changed=Apply(html,new Dictionary<SitePageField,string>{{heading,"New < heading"},{destination,"/new?q=one&x=two"}});
            if (!changed.Contains("<h1>New &lt; heading <em>world</em></h1>") ||
                !changed.Contains("href=\"/new?q=one&amp;x=two\"") || fields.Count(field=>field.Attribute=="src")!=2 ||
                fields.Where(field=>field.Attribute=="src").Select(field=>field.Responsive).SequenceEqual(new[]{false,true})==false ||
                fields.Any(field=>field.Value.Contains("Do not expose"))) throw new Exception("Friendly website editing did not preserve markup.");
            const string regions="<head><title>Example</title><meta name='description' content='Search copy'></head>"+
                "<body><header><a href='/'>Brand</a><nav><ul><li><a href='/'>Home</a></li></ul></nav></header>"+
                "<main><section class='hero'><div><h1>Banner heading</h1><p>Welcome.</p></div></section></main>"+
                "<footer><div class='wrap'>Copyright</div></footer></body>";
            var groups=Read(regions);
            if(!groups.Any(field=>field.Group=="Page head"&&field.Value=="Search copy") ||
                !groups.Any(field=>field.Group=="Header"&&field.Value=="Brand") ||
                !groups.Any(field=>field.Group=="Menu"&&field.Value=="Home") ||
                !groups.Any(field=>field.Group=="Header banner"&&field.Value=="Banner heading") ||
                !groups.Any(field=>field.Group=="Footer"&&field.Value=="Copyright"))
                throw new Exception("The page editor did not identify each page region.");
            string updated=AddMenuLink(regions,"News & help","/news?q=1&x=2");
            updated=AddFooterText(updated,"Footer <note>");
            updated=AddBannerImage(updated,"/manual-assets/banner.webp");
            if(updated.IndexOf("class=\"agentic-banner\"",StringComparison.Ordinal)>=updated.IndexOf("Banner heading",StringComparison.Ordinal) ||
                !updated.Contains("<li><a href=\"/news?q=1&amp;x=2\">News &amp; help</a></li>") ||
                !updated.Contains("<p>Footer &lt;note&gt;</p>") || !HasBannerImage(updated) ||
                !Read(updated).Any(field=>field.Group=="Header banner"&&field.Attribute=="src"&&field.Value=="/manual-assets/banner.webp"))
                throw new Exception("Adding a menu link, footer text, or banner did not preserve valid plain fields.");
            string blocks=AddPageBlock(updated,"heading","New & clear");
            blocks=AddPageBlock(blocks,"paragraph","Another paragraph");
            blocks=AddPageBlock(blocks,"image","Example photo","/manual-assets/example.webp");
            blocks=AddPageBlock(blocks,"button","Open guide","/guide/");
            if(!blocks.Contains("<h2>New &amp; clear</h2>")||!blocks.Contains("alt=\"Example photo\"")||
                !Read(blocks).Any(field=>field.Group=="Page content"&&field.Value=="/guide/"))
                throw new Exception("The editor could not add or edit a page block.");
            var cta=new CtaWidget {Title="Start here",Text="Read first.",Label="Open guide",Destination="/guide/",
                Image="/cta.png",Alt="Guide illustration",Layout=2,Position=1,Design=1};
            string withCta=SetCta(updated,cta);
            if(ReadCta(withCta).Layout!=2||withCta.IndexOf(CtaStart,StringComparison.Ordinal)<withCta.IndexOf("Banner heading",StringComparison.Ordinal))
                throw new Exception("The CTA widget did not preserve its layout and bottom placement.");
            cta.Position=0;
            withCta=SetCta(withCta,cta);
            if(withCta.IndexOf(CtaStart,StringComparison.Ordinal)>withCta.IndexOf("Banner heading",StringComparison.Ordinal))
                throw new Exception("The CTA widget could not move to the beginning.");
            int ctaImage=Read(withCta).Where(field=>field.Attribute=="src").ToList().FindIndex(field=>field.Value=="/cta.png");
            string withoutImage=RemovePageImage(withCta,ctaImage);
            if(ReadCta(withoutImage).Image!=""||!withoutImage.Contains("/manual-assets/banner.webp")||ReadCta(withoutImage).Label!="Open guide")
                throw new Exception("Removing the CTA image changed its button or the page banner.");
            string withShared=SetSharedBanner(withCta,true,"/header.png","Header",2);
            const string bannerLink="/offers/?from=banner&region=ph";
            string linked=SetSharedBanner(withShared,true,"/header.png","Header",2,bannerLink);
            linked=SetSharedBanner(linked,false,"/footer.png","Footer",1,"/contact/");
            var linkedFields=Read(linked);
            if(!linkedFields.Any(field=>field.Group=="Shared header banner"&&field.Attribute=="href"&&field.Value==bannerLink)||
                !linkedFields.Any(field=>field.Group=="Shared footer banner"&&field.Attribute=="href"&&field.Value=="/contact/")||
                Read(SetSharedBanner(linked,true,"/header.png","Header",2,"")).Any(field=>
                    field.Group=="Shared header banner"&&field.Attribute=="href"))
                throw new Exception("Shared banner links could not be saved, reopened or cleared independently.");
            if(BannerAlignment(withShared,true)!=2||RemoveSharedBanner(withShared,true).Contains("/header.png")||
                !RemoveSharedBanner(withShared,true).Contains("/cta.png"))
                throw new Exception("Changing the shared header banner affected the CTA.");
            string seoPage=ApplyHomepageSeo(regions,new HomepageSeo {title="Better & clearer",description="A concise search description."});
            if(!seoPage.Contains("<title>Better &amp; clearer</title>")||
                !seoPage.Contains("name='description' content='A concise search description.'")||
                !seoPage.Contains("<h1>Banner heading</h1>"))
                throw new Exception("Applying SEO metadata changed page content or failed to save the search description.");
            string faq=AddFaq(regions,"How does it work?","A < B",true);
            if(!faq.Contains("<summary>How does it work?</summary>")||!HasManagedFaqSchema(faq))
                throw new Exception("FAQ or its optional schema is missing.");
            faq=RefreshManagedSchemas(faq.Replace("<p>A &lt; B</p>","<p>Updated answer</p>"));
            if(!faq.Contains("\"text\":\"Updated answer\"")||HasManagedFaqSchema(SyncFaqSchema(faq,false)))
                throw new Exception("FAQ schema did not follow the visible answer or could not be disabled.");
            string webPage=AddWebPageSchema(regions.Replace("</head>","<link rel='canonical' href='https://example.test/'> </head>"));
            if(!webPage.Contains("\"@type\":\"WebPage\"")||!webPage.Contains("https://example.test/"))
                throw new Exception("WebPage schema was not created from page metadata.");
            string branded=SetSiteLogo(regions.Replace("<a href='/'>Brand","<a class='brand' href='/'>Brand"),"/logo.webp","Brand name");
            branded=SetSiteFavicon(SetSiteFavicon(branded,"/old.ico"),"/new.ico");
            if(!branded.Contains("<a class='brand' href='/'><img src=\"/logo.webp\"")||
                !branded.Contains("height:32px")||!branded.Contains("href=\"/new.ico\"")||branded.Contains("/old.ico")||
                !branded.Contains("<a href='/'>Home</a>"))
                throw new Exception("Site branding did not preserve navigation or replace the favicon.");
            string colored=SetMenuColor(regions,"#173D7A");
            string light=SetMenuColor(colored,"#FFFFFF");
            if(MenuColor(colored)!="#173D7A"||MenuInk("#173D7A")!="#FFFFFF"||
                MenuInk("#FFFFFF")!="#000000"||light.Contains("#173D7A")||SetMenuColor(light,"")!=regions)
                throw new Exception("Menu color or restoration did not preserve the rest of the page.");
            var footerLayout=new FooterLayout {MapAddress="Manila & Quezon City"};
            footerLayout.Columns.Add(new FooterColumn {Heading="About <us>",Text="First line\nSecond line"});
            var resources=new FooterColumn {Heading="Resources"};
            resources.Links.Add(new KeyValuePair<string,string>("Contact & support","/contact/?from=footer&lang=en"));
            footerLayout.Columns.Add(resources);
            string footerPage=SetFooterLayout(regions,footerLayout);
            var reopened=ReadFooterLayout(footerPage);
            if(reopened==null||reopened.Columns.Count!=2||reopened.Columns[0].Heading!="About <us>"||
                reopened.Columns[0].Text!="First line\nSecond line"||!reopened.Columns[1].Links.SequenceEqual(resources.Links)||
                reopened.MapAddress!=footerLayout.MapAddress||!footerPage.Contains("Manila%20%26%20Quezon%20City")||
                !footerPage.Contains("loading=\"lazy\"")||SetFooterLayout(footerPage,null)!=regions)
                throw new Exception("Footer columns, links, map or existing footer did not survive editing.");
            reopened.MapAddress="";
            reopened.Columns.RemoveAt(0);
            string editedFooter=SetFooterLayout(footerPage,reopened);
            const string withoutFooter="<body><main>Page</main></body>";
            if(editedFooter.Contains("<iframe")||ReadFooterLayout(editedFooter).Columns.Count!=1||
                SetFooterLayout(SetFooterLayout(withoutFooter,reopened),null)!=withoutFooter)
                throw new Exception("Footer removal left the old layout, map or an empty footer.");
            const string googleTag="<meta name='google-site-verification' content='test_code-123456789'>";
            string verified=AddGoogleVerification(regions,googleTag);
            if(verified==regions||verified.IndexOf("test_code-123456789",StringComparison.Ordinal)>=
                verified.IndexOf("</head>",StringComparison.Ordinal)||AddGoogleVerification(verified,"test_code-123456789")!=verified)
                throw new Exception("Google verification tag was not inserted into the head or was duplicated.");
            const string buttonPage="<html><head></head><body><header><a class='brand' href='/'>B</a><nav><ul><li><a href='/'>Home</a></li></ul></nav></header><main><p>x</p></main></body></html>";
            var signup=new SiteButton{text="Sign up",link="/signup/",color="#173D7A"};
            string withButtons=SetSiteButton(SetSiteButton(buttonPage,"menu",signup),"header",new SiteButton{text="Play now",link="https://example.com/go",outline=true,newTab=true,sponsored=true});
            int listEnd=withButtons.IndexOf("</ul>",StringComparison.Ordinal),navEnd=withButtons.IndexOf("</nav>",StringComparison.Ordinal);
            if(withButtons.IndexOf(">Sign up</a></li>",StringComparison.Ordinal)<0||withButtons.IndexOf(">Sign up<",StringComparison.Ordinal)>listEnd||
                withButtons.IndexOf(">Play now<",StringComparison.Ordinal)<navEnd||withButtons.IndexOf(">Play now<",StringComparison.Ordinal)>withButtons.IndexOf("</header>",StringComparison.Ordinal)||
                !withButtons.Contains("rel=\"noopener sponsored nofollow\"")||!withButtons.Contains("target=\"_blank\"")||!withButtons.Contains("color:#FFFFFF")||
                ReadSiteButton(withButtons,"menu").text!="Sign up"||!ReadSiteButton(withButtons,"header").outline)
                throw new Exception("Menu or header buttons were not placed or read back correctly.");
            string replaced=SetSiteButton(withButtons,"menu",new SiteButton{text="Join",link="/join/"});
            if(replaced.Contains(">Sign up<")||!replaced.Contains(">Join<")||SetSiteButton(SetSiteButton(replaced,"menu",null),"header",null)!=buttonPage)
                throw new Exception("Menu or header buttons were not replaced or removed cleanly.");
            try { SetSiteButton(buttonPage,"menu",new SiteButton{text="Bad",link="javascript:alert(1)"}); throw new Exception("A button accepted an unsafe link."); } catch (InvalidOperationException) { }
            try { destination.Encode("javascript:alert(1)"); }
            catch (InvalidOperationException) { return "PASS: friendly fields, page head, header banner, menu, menu and header buttons, footer layouts and maps, safe links, and markup preservation."; }
            throw new Exception("The friendly editor accepted an unsafe address.");
        }
    }
}
