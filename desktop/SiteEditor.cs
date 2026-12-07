using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace AgenticStudio
{
    public sealed class HomepageDraft {
        public HomepageSection[] sections { get; set; }
        public HomepageSeo seo { get; set; }
        public string message { get; set; }
        public DraftChecks checks { get; set; }
    }
    public sealed class DraftChecks {
        public KeywordUse[] keywords { get; set; }
        public DraftVoice voice { get; set; }
    }
    public sealed class KeywordUse {
        public string keyword { get; set; }
        public int count { get; set; }
    }
    public sealed class DraftVoice {
        public bool passed { get; set; }
        public DraftIssue[] issues { get; set; }
    }
    public sealed class DraftIssue {
        public string severity { get; set; }
        public string message { get; set; }
        public string example { get; set; }
    }
    public sealed class HomepageSection {
        public string heading { get; set; }
        public string[] paragraphs { get; set; }
        public HomepageLink link { get; set; }
    }
    public sealed class HomepageSeo {
        public string query { get; set; }
        public string intent { get; set; }
        public string title { get; set; }
        public string description { get; set; }
    }
    public sealed class HomepageLink {
        public string label { get; set; }
        public string destination { get; set; }
    }

    internal sealed class SiteEditor : Window
    {
        static readonly string[] Editable = { ".html", ".htm", ".css", ".js", ".mjs", ".txt", ".xml", ".json", ".svg" };
        static readonly string[] Images = { ".png", ".jpg", ".jpeg", ".webp", ".gif", ".svg", ".ico", ".avif" };
        readonly string root;
        readonly ComboBox pages = new ComboBox();
        readonly TextBox source = new TextBox();
        readonly TextBox search = new TextBox { Width = 200, MinHeight = 32, ToolTip = "Find text in this file" };
        readonly TextBlock status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        readonly TabControl modes = new TabControl();
        readonly ScrollViewer formScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        readonly StackPanel form = new StackPanel { Margin = new Thickness(12) };
        readonly StackPanel document = new StackPanel { MaxWidth=760, Margin=new Thickness(24,18,24,24) };
        readonly ScrollViewer documentScroll = new ScrollViewer { VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
        readonly StackPanel sections = new StackPanel { Margin = new Thickness(9) };
        readonly Dictionary<string,StackPanel> sectionPanels = new Dictionary<string,StackPanel>();
        readonly Dictionary<string,Button> sectionButtons = new Dictionary<string,Button>();
        readonly Dictionary<SitePageField,TextBox> fields = new Dictionary<SitePageField,TextBox>();
        readonly List<string> files;
        readonly Func<string, Action, Button> makeButton;
        readonly string siteName, contentMode;
        readonly string keywordSettings;
        readonly Dictionary<string,object> brief;
        readonly Button regenerate;
        readonly Button showPreview;
        readonly Button addContent;
        Process previewProcess;
        bool openingPreview;
        string file, original, activeSection;
        bool changing, advanced;
        int simpleMode;

        internal SiteEditor(string root, string name, Func<string, Action, Button> makeButton, string contentMode="agent",
            Dictionary<string,object> brief=null,string taskDirectory=null)
        {
            this.root = root;
            this.makeButton = makeButton;
            this.contentMode=contentMode;
            this.brief=brief??new Dictionary<string,object>();
            keywordSettings=taskDirectory==null?null:Path.Combine(taskDirectory,"seo-keywords.json");
            siteName=name;
            Title = "Edit website - " + name;
            Width = 1000;
            Height = 740;
            MinWidth = 650;
            MinHeight = 450;
            MaxHeight = SystemParameters.WorkArea.Height - 35;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = new SolidColorBrush(Color.FromRgb(36, 40, 32));
            Foreground = Brushes.WhiteSmoke;

            var layout = new DockPanel { Margin = new Thickness(22) };
            Content = layout;
            var top = new StackPanel();
            DockPanel.SetDock(top, Dock.Top);
            layout.Children.Add(top);
            top.Children.Add(new TextBlock { Text = "Edit " + name, FontSize = 24, FontWeight = FontWeights.SemiBold });
            top.Children.Add(new TextBlock {
                Text = "Pick a page, click any text to change it, then select Save changes. When you are happy, select Publish website to put your changes live.",
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 10)
            });
            var choosePage=new Label { Content="Page to edit (homepage first, then pages, then blog posts)", Foreground=Brushes.Wheat, Target=pages,
                Padding=new Thickness(0,0,0,4) };
            top.Children.Add(choosePage);
            files = SiteFiles(root).Where(path => Editable.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                .Select(path => path.Substring(root.Length + 1)).OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToList();
            var itemTemplate = new DataTemplate();
            var pageLabel = new FrameworkElementFactory(typeof(TextBlock));
            pageLabel.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding {
                Converter = new PageLabelConverter()
            });
            itemTemplate.VisualTree = pageLabel;
            pages.ItemTemplate = itemTemplate;
            RefreshPageList();
            System.Windows.Automation.AutomationProperties.SetName(pages, "Choose a page");
            pages.SelectionChanged += delegate {
                if (changing || pages.SelectedItem == null) return;
                try {
                    if (ConfirmPending()) { LoadFile((string)pages.SelectedItem); return; }
                } catch (Exception error) { status.Text = error.Message; }
                changing = true;
                pages.SelectedItem = file == null ? null : file.Substring(root.Length + 1);
                changing = false;
            };
            var pageRow = new DockPanel();
            var deletePage = makeButton("Delete page", DeletePage);
            deletePage.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(deletePage, Dock.Right);
            pageRow.Children.Add(deletePage);
            var addPage = makeButton("+ Add page", AddPage);
            addPage.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(addPage, Dock.Right);
            pageRow.Children.Add(addPage);
            pageRow.Children.Add(pages);
            top.Children.Add(pageRow);
            var tools = new WrapPanel { Margin = new Thickness(0, 10, 0, 8) };
            System.Windows.Automation.AutomationProperties.SetName(search, "Find in file");
            tools.Children.Add(search);
            tools.Children.Add(makeButton("Find in code", FindText));
            tools.Children.Add(makeButton("Replace text on this page", ReplacePageText));
            tools.Children.Add(makeButton("+ Add widget", OpenWidgetGallery));
            tools.Children.Add(makeButton("Undo my code changes", delegate {
                if(file==null)return;
                if(Popup.Show(this,"Throw away the code changes you have not saved yet on this page?","Undo code changes",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
                string relative=file.Substring(root.Length+1); original=File.ReadAllText(file); source.Text=original; ShowFields(); status.Text="Code changes undone. The page is back to its last saved version.";
            }));

            var footer = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            DockPanel.SetDock(footer, Dock.Bottom);
            layout.Children.Add(footer);
            footer.Children.Add(status);
            var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            footer.Children.Add(actions);
            var save = makeButton("Save changes", Save);
            save.Background = Brushes.Wheat;
            save.Foreground = Brushes.DarkSlateGray;
            actions.Children.Add(save);
            showPreview=makeButton("Preview in browser",async delegate { await PreviewPage(); });
            actions.Children.Add(showPreview);
            regenerate=makeButton("Rewrite homepage with AI",OpenHomepageDraft);
            actions.Children.Add(regenerate);
            actions.Children.Add(makeButton("SEO tools",OpenSeoTools));
            actions.Children.Add(makeButton("Publish website", delegate { Save(); DialogResult = true; }));
            actions.Children.Add(makeButton("Close", Close));
            foreach(Button action in actions.Children)action.Margin=new Thickness(0,0,7,4);

            source.AcceptsReturn = true;
            source.AcceptsTab = true;
            source.FontFamily = new FontFamily("Consolas");
            source.FontSize = 15;
            source.TextWrapping = TextWrapping.Wrap;
            source.Padding = new Thickness(12);
            source.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            source.Background = new SolidColorBrush(Color.FromRgb(11, 16, 19));
            source.Foreground = Brushes.WhiteSmoke;
            source.CaretBrush = Brushes.WhiteSmoke;
            source.SpellCheck.IsEnabled = false;
            System.Windows.Automation.AutomationProperties.SetName(source, "Edit website file");
            var code = new DockPanel { Margin = new Thickness(8) };
            var codeHint = new TextBlock { Text = "For experts: this is the page's HTML code. Most changes are easier in Edit text, and widgets (popup, announcement bar, floating button, info box, video) are added with + Add widget. Type in the search box and select Find in code to jump to text. Nothing changes on your website until you select Save changes; Undo my code changes brings back the last saved version.",
                TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Wheat, Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(codeHint, Dock.Top);
            code.Children.Add(codeHint);
            DockPanel.SetDock(tools,Dock.Top);
            code.Children.Add(tools);
            code.Children.Add(source);
            tools.Children.Add(makeButton("Open site folder", delegate { Process.Start("explorer.exe", Data.Quote(root)); }));
            formScroll.Content=form;
            formScroll.Background=Background;
            var simple = new DockPanel();
            var sectionRail=new Border { Background=new SolidColorBrush(Color.FromRgb(49,53,39)),
                Width=173, Child=new ScrollViewer {Content=sections,VerticalScrollBarVisibility=ScrollBarVisibility.Auto} };
            DockPanel.SetDock(sectionRail,Dock.Left);
            simple.Children.Add(sectionRail);
            simple.Children.Add(formScroll);
            var contentEditor=new DockPanel { Background=Brushes.Snow };
            var bannerTools=new WrapPanel { Margin=new Thickness(12,10,12,6) };
            var headerBanner=makeButton("Header banner · all pages",delegate { ApplySharedBanner(true); });
            var footerBanner=makeButton("Footer banner · all pages",delegate { ApplySharedBanner(false); });
            addContent=makeButton("Add to page",OpenContentMenu);
            headerBanner.Margin=new Thickness(0,0,8,4);
            footerBanner.Margin=new Thickness(0,0,0,4);
            addContent.Margin=new Thickness(0,0,8,4);
            bannerTools.Children.Add(addContent);bannerTools.Children.Add(headerBanner);bannerTools.Children.Add(footerBanner);
            var widgets=makeButton("+ Widgets",OpenWidgetGallery);
            widgets.Margin=new Thickness(8,0,0,4);
            bannerTools.Children.Add(widgets);
            var footerNotices=makeButton("Footer notices · all pages",OpenFooterNotices);
            footerNotices.Margin=new Thickness(8,0,0,4);
            bannerTools.Children.Add(footerNotices);
            var callToAction=makeButton("Call-to-action button",OpenCtaWidget);
            callToAction.Margin=new Thickness(8,0,0,4);
            bannerTools.Children.Add(callToAction);
            var siteButtons=makeButton("Menu & header buttons",OpenSiteButtons);
            siteButtons.Margin=new Thickness(8,0,0,4);
            bannerTools.Children.Add(siteButtons);
            var branding=makeButton("Site logo & favicon",OpenSiteBranding);
            branding.Margin=new Thickness(8,0,0,4);
            bannerTools.Children.Add(branding);
            DockPanel.SetDock(bannerTools,Dock.Top);
            contentEditor.Children.Add(bannerTools);
            documentScroll.Content=document;
            contentEditor.Children.Add(documentScroll);
            modes.Background=Background;
            modes.Margin=new Thickness(0,10,0,0);
            modes.Items.Add(new TabItem { Header = "Edit text", Content = contentEditor, Foreground=Brushes.DarkSlateGray });
            modes.Items.Add(new TabItem { Header = "Page settings", Content = simple, Foreground=Brushes.DarkSlateGray });
            modes.Items.Add(new TabItem { Header = "Advanced (HTML code)", Content = code, Foreground=Brushes.DarkSlateGray });
            modes.SelectedIndex=0;
            modes.SelectionChanged += delegate(object sender,SelectionChangedEventArgs e) {
                if (e.Source!=modes || changing || modes.SelectedIndex<0) return;
                if(modes.SelectedIndex!=2)simpleMode=modes.SelectedIndex;
                if((modes.SelectedIndex==2)!=advanced)SwitchMode(modes.SelectedIndex==2);
                UpdateRegenerate();
            };
            layout.Children.Add(modes);
            Closing += delegate(object sender, System.ComponentModel.CancelEventArgs args) {
                if(openingPreview) { args.Cancel=true;return; }
                try { args.Cancel = !ConfirmPending(); }
                catch (Exception error) { status.Text = error.Message; args.Cancel = true; }
            };
            Closed += delegate { StopPreview(); };
            pages.SelectedItem = "index.html";
            if (pages.SelectedItem == null && pages.Items.Count > 0) pages.SelectedIndex = 0;
        }

        sealed class PageLabelConverter : System.Windows.Data.IValueConverter {
            public object Convert(object value,Type type,object parameter,System.Globalization.CultureInfo culture) {
                string path=value as string;
                if (String.Equals(path,"index.html",StringComparison.OrdinalIgnoreCase)) return "Homepage";
                if (path==null||!IsPage(path)) return path;
                string label=Path.ChangeExtension(path,null);
                if (label.EndsWith("\\index",StringComparison.OrdinalIgnoreCase)) label=Path.GetDirectoryName(label);
                if (String.Equals(label,"blog",StringComparison.OrdinalIgnoreCase)) return "Blog (list of posts)";
                string heading;
                if (!PageHeadings.TryGetValue(path,out heading)||heading=="") {
                    heading=label.Replace('\\','/').Split('/').Last().Replace('-',' ').Replace('_',' ');
                    heading=heading.Length>0?Char.ToUpperInvariant(heading[0])+heading.Substring(1):heading;
                }
                if (heading.Length>70) heading=heading.Substring(0,67).TrimEnd()+"…";
                return (IsBlogPost(path)?"Blog post: ":"Page: ")+heading;
            }
            // Page main headings (h1), so the page list shows real titles.
            internal static readonly Dictionary<string,string> PageHeadings=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            internal static int Order(string path) {
                if (String.Equals(path,"index.html",StringComparison.OrdinalIgnoreCase)) return 0;
                if (IsBlogPost(path)) return 3;
                string label=Path.ChangeExtension(path,null);
                if (label.EndsWith("\\index",StringComparison.OrdinalIgnoreCase)) label=Path.GetDirectoryName(label);
                return String.Equals(label,"blog",StringComparison.OrdinalIgnoreCase)?2:1;
            }
            public object ConvertBack(object value,Type type,object parameter,System.Globalization.CultureInfo culture) {
                return System.Windows.Data.Binding.DoNothing;
            }
        }

        // One website per domain: newest edit wins when seeding; a finished task only brings in what it changed.
        static void WebsiteSelfCheck(string scratch) {
            Action<string,string,string,int> put=(dir,rel,text,minutesAgo)=>{
                string p=Path.Combine(dir,rel);Directory.CreateDirectory(Path.GetDirectoryName(p));File.WriteAllText(p,text);
                File.SetLastWriteTimeUtc(p,DateTime.UtcNow.AddMinutes(-minutesAgo));};
            string homeTask=Path.Combine(scratch,"w-home"), blogTask=Path.Combine(scratch,"w-blog"), website=Path.Combine(scratch,"w-site");
            put(homeTask,"index.html","<main>Edited homepage</main>",1);
            put(homeTask,"about/index.html","<main>About</main>",500);
            put(blogTask,"index.html","<main>Old homepage</main>",300);
            put(blogTask,"about/index.html","<main>About</main>",500);
            put(blogTask,"blog/first/index.html","<main>Post one</main>",200);
            var from=WebsiteCopy.Seed(website,new[]{homeTask,blogTask,null});
            if(File.ReadAllText(Path.Combine(website,"index.html"))!="<main>Edited homepage</main>"||!File.Exists(Path.Combine(website,"blog","first","index.html"))||from["index.html"]!=homeTask)
                throw new Exception("The shared website lost the newest homepage edit or a task's post.");
            // A new blog task started from the shared website (baseline), then the owner edited the homepage again.
            var baseline=WebsiteCopy.Manifest(website);
            string task=Path.Combine(scratch,"w-task");
            foreach(string f in SiteFiles(website)){string rel=f.Substring(website.Length+1);put(task,rel,File.ReadAllText(f),100);}
            put(task,"blog/second/index.html","<main>Post two</main>",5);
            put(task,"blog/index.html","<main>List: one, two</main>",5);
            put(task,"index.html","<main>Task touched homepage</main>",5);
            put(website,"index.html","<main>Owner edit after task started</main>",1);
            var changes=WebsiteCopy.Changes(task,website,baseline,"/blog/",false);
            var auto=changes.Where(c=>c.Apply).Select(c=>c.Path).OrderBy(p=>p).ToArray();
            if(String.Join(",",auto)!="blog/index.html,blog/second/index.html"||!changes.Any(c=>c.Path=="index.html"&&c.Kind=="Conflict"&&!c.Apply))
                throw new Exception("Task changes were not limited to what the task changed: "+String.Join(",",auto));
            WebsiteCopy.Apply(task,website,auto,website+"-backups");
            if(File.ReadAllText(Path.Combine(website,"index.html"))!="<main>Owner edit after task started</main>"||
                File.ReadAllText(Path.Combine(website,"blog","index.html"))!="<main>List: one, two</main>")
                throw new Exception("Applying a task overwrote the owner's homepage or missed the blog index.");
            // Old task without a baseline: only blog/sitemap files are ticked by default.
            var legacy=WebsiteCopy.Changes(blogTask,website,null,"blog",false);
            if(legacy.Any(c=>c.Path=="index.html"&&c.Apply))throw new Exception("A legacy task would overwrite the homepage by default.");
            // Preview-only build -> production ready (real signup link, preview notice removed, indexing allowed).
            string preview=Path.Combine(scratch,"w-preview");
            put(preview,"index.html","<html><head><meta name=\"robots\" content=\"noindex, nofollow\"><link rel=\"canonical\" href=\"https://example.com/\"></head><body><main>"+
                "<a href=\"#signup-preview\" class=\"btn\" data-agentic-signup-preview aria-describedby=\"signup-status\">Sign up</a>"+
                "<p id=\"signup-status\" class=\"hero__note\">The Sign up link opens a preview notice.</p>"+
                "<section id=\"signup-preview\" tabindex=\"-1\"><h2>Preview</h2><p></p></section><p>Real copy.</p></main></body></html>",1);
            put(preview,"sitemap.xml","<urlset></urlset>",1);
            put(preview,"robots.txt","User-agent: *\nDisallow: /\n",1);
            int changed;
            var review=MakeProductionReady(preview,"https://example.com/register?ref=a&b=1",out changed);
            string fixedHome=File.ReadAllText(Path.Combine(preview,"index.html"));
            if(changed!=2||review.Count!=0||fixedHome.Contains("data-agentic-signup-preview")||fixedHome.Contains("noindex")||fixedHome.Contains("signup-preview")||
                fixedHome.Contains("signup-status")||!fixedHome.Contains("<a href=\"https://example.com/register?ref=a&amp;b=1\" class=\"btn\">Sign up</a>")||
                !fixedHome.Contains("Real copy.")||File.ReadAllText(Path.Combine(preview,"robots.txt"))!="User-agent: *\nAllow: /\nSitemap: https://example.com/sitemap.xml\n")
                throw new Exception("Making a preview build production-ready failed: "+fixedHome);
            CheckProduction(preview,"/blog/");
            // Images with srcset or <picture> can be replaced; the old sizes are removed so the new file shows.
            string hero="<html><body><main><h1>T</h1><img src=\"/assets/a-960.webp\" srcset=\"/assets/a-480.webp 480w, /assets/a-960.webp 960w\" sizes=\"50vw\" width=\"960\" alt=\"Old\">"+
                "<picture><source srcset=\"/assets/b.avif\" type=\"image/avif\"><img src=\"/assets/b.jpg\" alt=\"B\"></picture></main></body></html>";
            var heroFields=SitePageField.Read(hero).Where(f=>f.Attribute=="src").ToList();
            if(heroFields.Count!=2||!heroFields.All(f=>f.Responsive))throw new Exception("Responsive images are not editable.");
            string swapped=SitePageField.Apply(hero,new[]{new KeyValuePair<SitePageField,string>(heroFields[0],"/manual-assets/new-1.png"),
                new KeyValuePair<SitePageField,string>(heroFields[1],"/manual-assets/new-2.png")});
            if(swapped.Contains("srcset")||swapped.Contains("sizes=")||swapped.Contains("<source")||!swapped.Contains("<img src=\"/manual-assets/new-1.png\" width=\"960\" alt=\"Old\">")||
                !swapped.Contains("<picture><img src=\"/manual-assets/new-2.png\" alt=\"B\"></picture>"))
                throw new Exception("Replacing a responsive image kept the old image sizes: "+swapped);
            SchemaTools.SelfCheck();
            // New pages copy the site design but not the old page's content, schema or managed blocks.
            string source="<html><head><title>Old page | Brand</title><meta name='description' content='Old'><link rel='canonical' href='https://example.com/old/'>"+
                "<script type='application/ld+json'>{\"@type\":\"WebPage\"}</script></head><body><header><nav><a href='/'>Home</a></nav></header><main><h1>Old</h1><p>Old text</p>"+
                "<!-- agentic:faq:start --><section>FAQ</section><!-- agentic:faq:end --></main><footer>Footer</footer></body></html>";
            string created=SitePageField.NewPageFrom(source,"About us","/about-us/","Who we are");
            if(!created.Contains("<title>About us | Brand</title>")||!created.Contains("content=\"Who we are\"")||!created.Contains("<link rel=\"canonical\" href=\"https://example.com/about-us/\">")||
                created.Contains("ld+json")||created.Contains("Old text")||created.Contains("FAQ")||!created.Contains("<h1>About us</h1></div>")||!created.Contains("<footer>Footer</footer>")||!created.Contains("<nav><a href='/'>Home</a></nav>"))
                throw new Exception("A new page did not copy the design correctly: "+created);
            // Images can link: page image blocks (optional link) and CTA images (the CTA's link).
            string linked=SitePageField.AddPageBlock("<html><body><main><h1>T</h1></main></body></html>","image","Promo","/manual-assets/p.png","https://example.com/join");
            if(!linked.Contains("<a href=\"https://example.com/join\" style=\"display:block\"><img src=\"/manual-assets/p.png\" alt=\"Promo\""))throw new Exception("Image link was not added: "+linked);
            string plain=SitePageField.AddPageBlock("<html><body><main><h1>T</h1></main></body></html>","image","Promo","/manual-assets/p.png");
            if(plain.Contains("<a href"))throw new Exception("An image without a link got a link.");
            string ctaPage=SitePageField.SetCta("<html><body><main><h1>T</h1></main></body></html>",new CtaWidget{Title="Get it",Label="Kunin",Destination="https://example.com/go",Image="/manual-assets/c.png",Alt="Promo",Layout=1,Position=1,Design=0});
            if(!Regex.IsMatch(ctaPage,"<a href=\"https://example.com/go\" style=\"display:block\"><img src=\"/manual-assets/c.png\""))throw new Exception("CTA image is not clickable: "+ctaPage);
            var ctaBack=SitePageField.ReadCta(ctaPage);
            if(ctaBack.Destination!="https://example.com/go"||ctaBack.Label!="Kunin"||ctaBack.Image!="/manual-assets/c.png")throw new Exception("CTA could not be read back after linking its image.");
            string unlinked="<main><h1>T</h1><img src=\"/a.png\" alt=\"A\"></main>";
            int imgAt=unlinked.IndexOf("<img",StringComparison.Ordinal);
            string withLink=SitePageField.SetImageLink(unlinked,imgAt,"/sign-up/");
            if(withLink!="<main><h1>T</h1><a href=\"/sign-up/\" style=\"display:block\"><img src=\"/a.png\" alt=\"A\"></a></main>"||SitePageField.ImageLink(withLink,withLink.IndexOf("<img",StringComparison.Ordinal))!="/sign-up/")throw new Exception("Linking an existing image failed: "+withLink);
            string moved=SitePageField.SetImageLink(withLink,withLink.IndexOf("<img",StringComparison.Ordinal),"https://example.com/x");
            if(!moved.Contains("<a href=\"https://example.com/x\" style=\"display:block\"><img"))throw new Exception("Changing an image link failed: "+moved);
            if(SitePageField.SetImageLink(moved,moved.IndexOf("<img",StringComparison.Ordinal),"")!=unlinked)throw new Exception("Removing an image link failed.");
            Widgets.SelfCheck();
            var footerNote=new FooterNotice{badge="21+",notice="You must be 21 or older.",heading="AI-Assisted Content Disclosure",text="Some content may be AI-assisted & reviewed."};
            string noted=SitePageField.SetFooterNotice("<html><body><main><h1>T</h1></main><footer><p>Copyright</p></footer></body></html>",footerNote);
            if(!Regex.IsMatch(noted,"<footer><!-- agentic:footer-notice:start --><div class=\"agentic-footer-notice\"")||!noted.Contains(">21+</span><span>You must be 21 or older.</span>")||
                !noted.Contains("<strong>AI-Assisted Content Disclosure</strong>")||!noted.Contains("AI-assisted &amp; reviewed.")||!noted.Contains("<p>Copyright</p></footer>")||
                SitePageField.ReadFooterNotice(noted).badge!="21+"||SitePageField.SetFooterNotice(noted,footerNote)!=noted||SitePageField.SetFooterNotice(noted,null).Contains("footer-notice"))
                throw new Exception("Footer notices are wrong: "+noted);
            string withLinks="<html><body><header><nav><ul><li><a href='/'>Home</a></li><li><a href=\"/blog/old/\">Old</a></li></ul></nav></header><main><p>Read <a href=\"https://example.com/blog/old/\">the old post</a> today.</p>"+
                "<article class='card'><h2><a href=\"/blog/old/\">Old</a></h2><p>Teaser</p></article><article class='card'><h2><a href=\"/blog/new/\">New</a></h2></article></main></body></html>";
            string unlinked2=SitePageField.RemoveLinksTo(withLinks,"/blog/old/");
            if(unlinked2.Contains("/blog/old")||!unlinked2.Contains("<p>Read the old post today.</p>")||unlinked2.Contains("Teaser")||!unlinked2.Contains("<a href=\"/blog/new/\">New</a>")||!unlinked2.Contains("<li><a href='/'>Home</a></li>"))
                throw new Exception("Removing links to a deleted page failed: "+unlinked2);
            if(IsEditorPage("google58acce5f3d3a959e.html")||IsEditorPage("404.html")||!IsEditorPage("about\\index.html"))throw new Exception("Verification files or error pages are shown as pages.");
            if(Slug("Paano Mag-Sign Up – MagicJili!")!="paano-mag-sign-up-magicjili")throw new Exception("Page address slug is wrong: "+Slug("Paano Mag-Sign Up – MagicJili!"));
            var suggestion=SuggestItem("<html><head><meta name='description' content='How to sign up safely.'><meta property='og:image' content='/og.png'></head><body><main><h1>MagicJili signup guide for the Philippines</h1><p>Download the free app for Android from the official site.</p><a href='https://play.example.com/join' class='btn'>Sign up now</a></main></body></html>","");
            if(suggestion.kind!="app"||suggestion.name!="MagicJili App"||suggestion.brand!="MagicJili"||suggestion.description!=""||suggestion.image!="/og.png"||
                suggestion.os!="Android"||suggestion.price!="0"||suggestion.url!="https://play.example.com/join"||!String.IsNullOrEmpty(suggestion.rating)||!String.IsNullOrEmpty(suggestion.review))
                throw new Exception("Product suggestions are wrong: "+suggestion.name+"|"+suggestion.brand+"|"+suggestion.os+"|"+suggestion.price+"|"+suggestion.url);
            // Empty buttons can be labelled, and empty image areas filled.
            string blank="<html><body><main><h1>T</h1><div class=\"actions\"><a href=\"https://example.com/join\" class=\"btn\"></a><a href=\"/x\" aria-label=\"Icon\"></a></div><figure class=\"hero\">\n</figure></main></body></html>";
            var emptyFields=SitePageField.Read(blank).Where(f=>f.Label==SitePageField.EmptyButtonLabel).ToList();
            if(emptyFields.Count!=1||!emptyFields[0].MainContent)throw new Exception("Empty buttons were not offered for editing.");
            string labelled=SitePageField.Apply(blank,new[]{new KeyValuePair<SitePageField,string>(emptyFields[0],"Sign up & play")});
            if(!labelled.Contains("<a href=\"https://example.com/join\" class=\"btn\">Sign up &amp; play</a>"))throw new Exception("Labelling an empty button failed: "+labelled);
            var figures=SitePageField.EmptyFigures(labelled);
            if(figures.Count!=1)throw new Exception("Empty image area not found.");
            string filled=SitePageField.FillFigure(labelled,figures[0],"/manual-assets/hero.png","Hero");
            if(!filled.Contains("<figure class=\"hero\"><img src=\"/manual-assets/hero.png\" alt=\"Hero\"")||SitePageField.EmptyFigures(filled).Count!=0)
                throw new Exception("Filling an empty image area failed: "+filled);
        }

        // A blog article page: inside a blog/ or posts/ folder, not the blog list itself or tag/category/paging pages.
        internal static bool IsBlogPost(string path) {
            if(path==null||!IsPage(path))return false;
            string[] parts=path.Replace('/','\\').Split('\\');
            int blog=Array.FindIndex(parts,p=>Regex.IsMatch(p,@"^(blog|posts|articles|news)$",RegexOptions.IgnoreCase));
            if(blog<0||blog==parts.Length-1)return false;
            var rest=parts.Skip(blog+1).ToArray();
            if(rest.Length==1&&Regex.IsMatch(rest[0],@"^index\.html?$",RegexOptions.IgnoreCase))return false;
            return !rest.Any(p=>Regex.IsMatch(p,@"^(page|tag|tags|category|categories|author)$",RegexOptions.IgnoreCase));
        }

        // Real pages people edit: not search-engine verification files or error pages.
        internal static bool IsEditorPage(string path) {
            if (!IsPage(path)) return false;
            string name = Path.GetFileName(path);
            return !Regex.IsMatch(name, @"^(google[0-9a-f]{8,}|BingSiteAuth|yandex_[0-9a-f]+)\.html?$", RegexOptions.IgnoreCase) &&
                !Regex.IsMatch(path.Replace('\\', '/'), @"(^|/)(404|500)(\.html?|/index\.html?)$", RegexOptions.IgnoreCase);
        }

        static bool IsPage(string path) {
            return Regex.IsMatch(Path.GetExtension(path), @"^\.html?$",RegexOptions.IgnoreCase);
        }

        internal static string SelfCheck() {
            string result=SitePageField.SelfCheck();
            string sample=Path.Combine(Path.GetTempPath(),"agentic-editor-"+Guid.NewGuid().ToString("N"));
            string page=Path.Combine(sample,"index.html");
            string other=Path.Combine(sample,"about.html");
            Directory.CreateDirectory(sample);
            try {
                File.WriteAllText(page,"<head><title>Sample homepage</title><link rel='canonical' href='https://example.test/'></head>"+
                    "<body><header><nav><a href='/home'>Home</a><a href='/help'>Help</a></nav></header>"+
                    "<main><h1>Original heading</h1><a href='/old'>Next</a></main></body>");
                File.WriteAllText(other,"<head><title>Private fixture</title><meta name='robots' content='noindex'></head>"+
                    "<body><main><h1>About</h1></main><footer>Footer</footer></body>");
                var editor=new SiteEditor(sample,"Test site",(label,action)=> {
                    var button=new Button { Content=label };
                    button.Click+=delegate { action(); };
                    return button;
                });
                if (editor.advanced || editor.modes.SelectedIndex!=0) throw new Exception("Page editor is not the default.");
                var inline=editor.document.Children.OfType<TextBox>().First(box=>box.Text=="Original heading");
                inline.SetCurrentValue(TextBox.TextProperty,"New & clearer");
                inline.GetBindingExpression(TextBox.TextProperty).UpdateSource();
                editor.SelectSection("Menu");
                var secondLink=editor.fields.Single(pair=>pair.Key.Group=="Menu"&&pair.Key.Attribute=="href"&&pair.Key.Value=="/help");
                if(!editor.fields.Any(pair=>pair.Key.Value=="Help"&&pair.Key.LinkStart==secondLink.Key.LinkStart)||
                    editor.form.Children.Count!=1||editor.form.Children[0]!=editor.sectionPanels["Menu"])
                    throw new Exception("The navigation menu did not pair its links or isolate the selected section.");
                secondLink.Value.Text="/support";
                editor.SelectSection("Links");
                if(editor.sectionPanels.Values.Any(panel=>panel.Children.OfType<Label>().Any(label=>Equals(label.Content,"Main heading"))))
                    throw new Exception("The main heading is duplicated in Page settings.");
                editor.Save();
                if (!File.ReadAllText(page).Contains("<h1>New &amp; clearer</h1>")||
                    !File.ReadAllText(page).Contains("<a href='/support'>Help</a>"))
                    throw new Exception("Switching sections lost an edit.");
                editor.fields.Single(pair=>pair.Key.Attribute=="href"&&pair.Key.Value=="/old").Value.Text="/next";
                editor.modes.SelectedIndex=2;
                if (!editor.source.Text.Contains("href='/next'")) throw new Exception("Advanced did not show the unsaved field edit.");
                editor.modes.SelectedIndex=0;
                editor.Save();
                if (!File.ReadAllText(page).Contains("href='/next'")) throw new Exception("Switching modes lost the pending edit.");
                if (editor.regenerate.Visibility!=Visibility.Visible) throw new Exception("The homepage draft action is missing.");
                string initial=File.ReadAllText(page);
                var first=new HomepageDraft { sections=new[]{new HomepageSection { heading="First draft", paragraphs=new[]{"Plain < text"} }} };
                string updated=SitePageField.AddHomepageDraft(initial,first);
                if(!updated.Contains("Plain &lt; text") || SitePageField.WithoutHomepageDraft(updated)!=initial)
                    throw new Exception("The draft changed existing homepage content.");
                var second=new HomepageDraft { sections=new[]{new HomepageSection { heading="New draft", paragraphs=new[]{"Fresh copy."} }} };
                string regenerated=SitePageField.AddHomepageDraft(updated,second);
                if(regenerated.Contains("First draft") || !regenerated.Contains("href='/next'"))
                    throw new Exception("Regenerating duplicated the draft or changed the existing link.");
                // Blog posts: detection, rewrite keeps title/byline/sources/related, add appends inside the article.
                if(!IsBlogPost("blog\\my-post\\index.html")||IsBlogPost("blog\\index.html")||IsBlogPost("blog\\tag\\x\\index.html")||IsBlogPost("about\\index.html"))
                    throw new Exception("Blog post detection is wrong.");
                string postHtml="<html><head><title>P</title></head><body><nav>Menu</nav><main><nav class=\"crumbs\">Home</nav><h1>Post title</h1>"+
                    "<p class=\"byline\">Sources checked <time datetime=\"2026-11-17\">Nov 17</time></p><article class=\"prose\"><p>Old intro words here.</p>"+
                    "<figure><img src=\"/a.webp\" alt=\"A\"></figure><section id=\"old\"><h2>Old section</h2><p>Old body.</p><img src=\"/x.png\" alt=\"x\"><br></section>"+
                    "<section class=\"article-sources\" id=\"sources\"><h2>Sources</h2><p>Source list</p></section><div class=\"related-guide callout\"><a href=\"/blog/b/\">Next</a></div>"+
                    "</article><aside>Side</aside></main><footer>F</footer></body></html>";
                var postDraft=new HomepageDraft { sections=new[]{new HomepageSection { heading="Fresh angle", paragraphs=new[]{"Brand new words for readers."} }} };
                string rewritten=SitePageField.RewritePost(postHtml,postDraft,1,100);
                if(rewritten.Contains("Old section")||rewritten.Contains("Old intro")||!rewritten.Contains("Fresh angle")||!rewritten.Contains("Source list")||
                    !rewritten.Contains("related-guide")||!rewritten.Contains("<figure>")||!rewritten.Contains("Post title")||!rewritten.Contains("<aside>Side</aside>")||
                    rewritten.IndexOf("Fresh angle")>rewritten.IndexOf("Source list"))
                    throw new Exception("Rewriting a blog post lost kept blocks or left old body text.");
                if(SitePageField.RewritePost(rewritten,postDraft,1,100).Split(new[]{"Fresh angle"},StringSplitOptions.None).Length!=2)
                    throw new Exception("Rewriting a post twice duplicated the body.");
                string extended=SitePageField.AddHomepageDraft(postHtml,postDraft,1,1000,true);
                if(!extended.Contains("Old section")||extended.IndexOf("Fresh angle")>extended.IndexOf("</article>"))
                    throw new Exception("Adding sections to a post did not stay inside the article.");
                string websiteScratch=Path.Combine(Path.GetTempPath(),"agentic-website-"+Guid.NewGuid().ToString("N"));
                try { WebsiteSelfCheck(websiteScratch); } finally { if(Directory.Exists(websiteScratch))Directory.Delete(websiteScratch,true); }
                File.WriteAllText(Path.Combine(sample,"google0123456789abcdef.html"),"google-site-verification: google0123456789abcdef.html");
                if(SaveSharedBanner(sample,page,initial,true,"/header.webp","Header image")!=2||
                    SaveSharedBanner(sample,page,File.ReadAllText(page),false,"/footer.webp","Footer image")!=2)
                    throw new Exception("The shared banner did not reach every page.");
                SaveSharedBanner(sample,page,File.ReadAllText(page),true,"/updated.webp","Updated header");
                foreach(string bannerPage in new[]{page,other}) {
                    string contents=File.ReadAllText(bannerPage);
                    if(contents.Contains("/header.webp")||!contents.Contains("/updated.webp")||!contents.Contains("/footer.webp"))
                        throw new Exception("Replacing the header banner changed the footer or duplicated the banner.");
                }
                string aiIndex=editor.BuildAiText(false), aiFull=editor.BuildAiText(true);
                if(!aiIndex.Contains("[Sample homepage](https://example.test/)")||
                    !aiFull.Contains("New & clearer")||aiIndex.Contains("Private fixture")||aiFull.Contains("Private fixture"))
                    throw new Exception("The AI text export did not include the saved public page or exclude noindex pages.");
                editor.Close();
                return result + " Direct editing, shared banners, FAQ/schema, and AI text exports passed.";
            } finally {
                File.Delete(page);
                File.Delete(other);
                Directory.Delete(sample,true);
            }
        }

        void SwitchMode(bool showAdvanced) {
            try {
                if (showAdvanced) ApplyFields();
                else if (file!=null&&!IsPage(file)&&!ConfirmPending()) {
                    changing=true;
                    modes.SelectedIndex=2;
                    return;
                }
                advanced=showAdvanced;
                changing=true;
                pages.ItemsSource=advanced?files:files.Where(IsEditorPage).ToList();
                if (file!=null&&(!IsPage(file)&&!advanced)) LoadFile("index.html");
                pages.SelectedItem=file==null?null:file.Substring(root.Length+1);
                if (!advanced) ShowFields();
                UpdateRegenerate();
            } catch (Exception error) {
                changing=true;
                modes.SelectedIndex=advanced?2:simpleMode;
                status.Text=error.Message;
            } finally { changing=false; }
        }

        void UpdateRegenerate() {
            bool post=file!=null&&IsBlogPost(file.Substring(root.Length+1));
            regenerate.Content=post?"Rewrite post with AI":"Rewrite homepage with AI";
            regenerate.Visibility=modes.SelectedIndex==0 && file!=null &&
                (post||String.Equals(file,Path.Combine(root,"index.html"),StringComparison.OrdinalIgnoreCase))
                ? Visibility.Visible : Visibility.Collapsed;
            showPreview.IsEnabled=file!=null&&IsPage(file)&&!openingPreview;
        }

        async Task PreviewPage() {
            if(openingPreview||file==null||!IsPage(file))return;
            openingPreview=true;
            UpdateRegenerate();
            status.Text="Opening your local preview…";
            try {
                string edited=EditedText();
                if(edited.Length>2*1024*1024)throw new InvalidOperationException("This page is too large to preview.");
                StopPreview();
                string relative=file.Substring(root.Length+1);
                var info=new ProcessStartInfo("node.exe",Data.Quote(Path.Combine(Data.Root,"scripts","desktop-worker.mjs"))+
                    " preview-site "+Data.Quote(root)+" "+Data.Quote(relative)) {
                    WorkingDirectory=Data.Root, UseShellExecute=false, CreateNoWindow=true, RedirectStandardInput=true,
                    RedirectStandardOutput=true, StandardOutputEncoding=Encoding.UTF8 };
                previewProcess=Process.Start(info);
                var output=previewProcess.StandardOutput.ReadLineAsync();
                byte[] data=Encoding.UTF8.GetBytes(edited);
                await previewProcess.StandardInput.BaseStream.WriteAsync(data,0,data.Length);
                previewProcess.StandardInput.Close();
                if(await Task.WhenAny(output,Task.Delay(6000))!=output||String.IsNullOrWhiteSpace(output.Result))
                    throw new InvalidOperationException("The local preview did not start. Check that Node.js is installed.");
                var result=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(output.Result);
                Uri url;
                if(!Uri.TryCreate(Data.Get(result,"url"),UriKind.Absolute,out url)||url.Scheme!="http"||url.Host!="127.0.0.1") {
                    string message=Data.Get(result,"message");
                    throw new InvalidOperationException(message==""?"The local preview link was invalid.":message);
                }
                Process.Start(new ProcessStartInfo(url.AbsoluteUri) {UseShellExecute=true});
                status.Text="Preview opened in your browser. Your changes are still in the editor.";
            } catch(Exception error) {
                StopPreview();
                status.Text=error.Message;
            } finally { openingPreview=false;UpdateRegenerate(); }
        }

        void StopPreview() {
            if(previewProcess==null)return;
            try { if(!previewProcess.HasExited)previewProcess.Kill(); }
            catch(InvalidOperationException) { }
            finally { previewProcess.Dispose();previewProcess=null; }
        }

        void OpenHomepageDraft() {
            if (contentMode=="provided") {
                status.Text="This task uses supplied copy only. Edit your supplied homepage copy before adding generated sections.";
                return;
            }
            string current=EditedText();
            bool post=IsBlogPost(file.Substring(root.Length+1));
            string pageName=post?"post":"homepage";
            string content=post?SitePageField.PostText(SitePageField.WithoutHomepageDraft(current)):SitePageField.MainCopy(SitePageField.WithoutHomepageDraft(current));
            if (String.IsNullOrWhiteSpace(content)) {
                status.Text="Add some "+pageName+" content before asking AI for a draft.";
                return;
            }
            int originalWords=SitePageField.WordCount(content);
            int existingWords=originalWords;
            if(!post&&existingWords>=5000) { status.Text="Your original homepage copy is already at the 5,000-word limit.";return; }
            var dialog=new Window { Owner=this, Title=post?"Rewrite post with AI":"Rewrite homepage with AI", Width=740, Height=760,
                MaxHeight=SystemParameters.WorkArea.Height-35, WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Background=Background, Foreground=Foreground };
            var panel=new DockPanel { Margin=new Thickness(18) };
            dialog.Content=panel;
            var top=new StackPanel();
            DockPanel.SetDock(top,Dock.Top);
            panel.Children.Add(top);
            top.Children.Add(new TextBlock { Text=post?"Rewrite or expand this blog post":"Draft search-focused homepage content", FontSize=21, Foreground=Brushes.Wheat });
            top.Children.Add(new TextBlock {
                Text=post?"AI writes the post in fresh, human-sounding words using your keywords. The title, date, images, sources and related-post links stay. Review the draft before using it.":
                    "AI suggests a search intent, page title, and new sections. Review the draft before adding it to your homepage.",
                TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,8,0,10) });
            var targets=ReadKeywordTargets();
            string defaultQuery=Data.Get(targets,"primary");
            if(post&&defaultQuery=="")defaultQuery=BriefValue("blog_keyword");
            var rewriteMode=new ComboBox { Margin=new Thickness(0,0,0,3) };
            rewriteMode.Items.Add(new ComboBoxItem { Content="Rewrite the whole post (keeps title, sources and related links)" });
            rewriteMode.Items.Add(new ComboBoxItem { Content="Keep the post and add new sections" });
            rewriteMode.SelectedIndex=0;
            if(post) {
                var modeLabel=new Label { Content="What should AI do?", Target=rewriteMode, Foreground=Foreground };
                System.Windows.Automation.AutomationProperties.SetLabeledBy(rewriteMode,modeLabel);
                top.Children.Add(modeLabel);
                top.Children.Add(rewriteMode);
            }
            var query=new TextBox { MaxLength=180, Padding=new Thickness(7), Text=defaultQuery };
            var queryLabel=new Label { Content="Target search phrase (optional)", Target=query, Foreground=Foreground };
            System.Windows.Automation.AutomationProperties.SetLabeledBy(query,queryLabel);
            top.Children.Add(queryLabel);
            top.Children.Add(query);
            var keywordBox=new TextBox { MaxLength=1600, MinHeight=48, AcceptsReturn=true, TextWrapping=TextWrapping.Wrap,
                Padding=new Thickness(7), VerticalScrollBarVisibility=ScrollBarVisibility.Auto, Text=Data.Get(targets,"include") };
            var keywordLabel=new Label { Content="Keywords to include in the content (one per line, up to 15)", Target=keywordBox, Foreground=Foreground };
            System.Windows.Automation.AutomationProperties.SetLabeledBy(keywordBox,keywordLabel);
            top.Children.Add(keywordLabel);
            top.Children.Add(keywordBox);
            var length=new ComboBox { Margin=new Thickness(0,0,0,3) };
            int[][] bands=post?new[]{new[]{800,1500},new[]{1500,2500},new[]{2500,3500}}:new[]{new[]{2000,3000},new[]{3000,4000},new[]{4000,5000}};
            for(int b=0;b<bands.Length;b++)
                length.Items.Add(new ComboBoxItem { Content=bands[b][0].ToString("N0")+"–"+bands[b][1].ToString("N0")+" words"+(b==(post?1:2)?" (recommended)":"") });
            if(post) length.SelectedIndex=originalWords>=2500?2:1;
            else {
                int briefTarget;
                int targetBand=int.TryParse(BriefValue("homepage_word_target"),out briefTarget)&&briefTarget>=2000&&briefTarget<=5000?
                    Math.Min(2,(briefTarget-2000)/1000):2;
                length.SelectedIndex=Math.Max(targetBand,existingWords>=4000?2:existingWords>=3000?1:0);
            }
            var lengthLabel=new Label { Content=post?"Finished post length":"Finished homepage length", Target=length, Foreground=Foreground };
            System.Windows.Automation.AutomationProperties.SetLabeledBy(length,lengthLabel);
            top.Children.Add(lengthLabel);
            top.Children.Add(length);
            var wordNote=new TextBlock { Foreground=Foreground, TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,2,0,4) };
            Action describeWords=delegate {
                bool rewrite=post&&rewriteMode.SelectedIndex==0;
                existingWords=rewrite?0:originalWords;
                wordNote.Text=rewrite?"The current post has "+originalWords.ToString("N0")+" words. AI uses its facts as reference and writes a new body of the chosen length."
                    :existingWords.ToString("N0")+" existing words. The range includes your existing copy.";
            };
            describeWords();
            rewriteMode.SelectionChanged+=delegate { describeWords(); };
            top.Children.Add(wordNote);
            var guidance=new TextBox { MaxLength=2000, MinHeight=48, AcceptsReturn=true, TextWrapping=TextWrapping.Wrap,
                Padding=new Thickness(7), VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
            var guidanceLabel=new Label { Content=post?"What should the post cover or change? (optional)":"What should the new sections cover? (optional)", Target=guidance, Foreground=Foreground };
            System.Windows.Automation.AutomationProperties.SetLabeledBy(guidance,guidanceLabel);
            top.Children.Add(guidanceLabel);
            top.Children.Add(guidance);

            var footer=new StackPanel();
            DockPanel.SetDock(footer,Dock.Bottom);
            panel.Children.Add(footer);
            var feedback=new TextBlock { TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,8,0,8),
                Text="Review the draft for accuracy before using it." };
            var modelPicker=new HomepageModelPicker(makeButton,Foreground,message=>feedback.Text=message);
            modelPicker.Margin=new Thickness(0,2,0,0);
            top.Children.Insert(2,modelPicker);
            footer.Children.Add(feedback);
            var applySeo=new CheckBox { Content="Also update the SEO title and search description", Foreground=Foreground,
                Margin=new Thickness(0,0,0,8), Visibility=Visibility.Collapsed };
            footer.Children.Add(applySeo);
            var controls=new WrapPanel();
            footer.Children.Add(controls);
            var preview=new TextBox { IsReadOnly=true, AcceptsReturn=true, TextWrapping=TextWrapping.Wrap,
                Padding=new Thickness(9), Margin=new Thickness(0,10,0,0), VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
            System.Windows.Automation.AutomationProperties.SetName(preview,"Homepage draft preview");
            panel.Children.Add(preview);
            HomepageDraft draft=null;
            int draftMinimum=0,draftMaximum=5000;
            bool generating=false, draftRewrites=false;
            Func<HomepageDraft,string> applyDraft=d=>draftRewrites?SitePageField.RewritePost(current,d,draftMinimum,draftMaximum)
                :SitePageField.AddHomepageDraft(current,d,draftMinimum,draftMaximum,post);
            var use=makeButton("Use draft",delegate {
                if(draft==null)return;
                string updated=applyDraft(draft);
                if(applySeo.IsChecked==true)updated=SitePageField.ApplyHomepageSeo(updated,draft.seo);
                source.Text=updated;
                ShowFields();
                status.Text=(draftRewrites?"Post rewritten in the editor.":"Draft added to the "+pageName+".")+" Review it, then choose Save changes (or close without saving to undo).";
                dialog.DialogResult=true;
            });
            use.IsEnabled=false;
            Button generate=null;
            var cancel=makeButton("Close",dialog.Close);
            generate=makeButton("Generate draft",async delegate {
                generating=true;
                generate.IsEnabled=use.IsEnabled=cancel.IsEnabled=false;
                modelPicker.IsEnabled=false;
                length.IsEnabled=false;
                rewriteMode.IsEnabled=false;
                draft=null;
                preview.Clear();
                applySeo.IsChecked=false;
                applySeo.Visibility=Visibility.Collapsed;
                feedback.Text="Writing a longer draft. This can take a few minutes.";
                try {
                    draftRewrites=post&&rewriteMode.SelectedIndex==0;
                    draftMinimum=bands[length.SelectedIndex][0];
                    draftMaximum=bands[length.SelectedIndex][1];
                    int maxNewWords=draftMaximum-existingWords;
                    if(maxNewWords<1)throw new InvalidOperationException("Choose a longer range to add to your existing "+pageName+" copy.");
                    int minNewWords=Math.Max(1,draftMinimum-existingWords);
                    string model=modelPicker.Save();
                    string related=Data.Get(targets,"related");
                    string instructions=guidance.Text;
                    if(related!="")instructions+="\nRelated reader searches to consider when relevant. Use natural wording and avoid repetition:\n"+related;
                    string[] keywords=keywordBox.Text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)
                        .Select(k=>Regex.Replace(k.Trim().TrimEnd(','),@"\s+"," ")).Where(k=>k!="").Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                    if(keywords.Length>15)throw new InvalidOperationException("Use up to 15 keywords. Put the most important ones first.");
                    if(keywords.Any(k=>k.Length>100))throw new InvalidOperationException("Each keyword must be 100 characters or fewer.");
                    SaveKeywordTargets(query.Text.Trim(),related,String.Join(Environment.NewLine,keywords));
                    draft=await RequestHomepageDraft(content,instructions,minNewWords,maxNewWords,model,modelPicker.Provider,modelPicker.ApiKey,query.Text.Trim(),keywords,
                        post?"post":"homepage",draftRewrites?"rewrite":"add");
                    string applied=applyDraft(draft);
                    int finishedWords=post?SitePageField.WordCount(SitePageField.PostText(applied)):SitePageField.WordCount(SitePageField.MainCopy(applied));
                    string gap=Environment.NewLine+Environment.NewLine;
                    string checkSummary=DraftCheckSummary(draft.checks);
                    preview.Text=checkSummary+"Target search phrase: "+draft.seo.query+gap+"Search intent: "+draft.seo.intent+gap+
                        "SEO title: "+draft.seo.title+gap+"Search description: "+draft.seo.description+gap+
                        String.Join(gap,draft.sections.Select(section=>section.heading+Environment.NewLine+
                            String.Join(gap,section.paragraphs)+(section.link==null?"":gap+section.link.label+" → "+section.link.destination)));
                    applySeo.Visibility=Visibility.Visible;
                    var missing=draft.checks==null||draft.checks.keywords==null?new string[0]:
                        draft.checks.keywords.Where(k=>k.count==0).Select(k=>k.keyword).ToArray();
                    bool voiceOk=draft.checks==null||draft.checks.voice==null||draft.checks.voice.passed;
                    feedback.Text=finishedWords.ToString("N0")+" words on the finished "+pageName+"."+
                        (missing.Length>0?" Missing keywords: "+String.Join(", ",missing)+". Generate again, or add them yourself after using the draft.":"")+
                        (voiceOk?"":" Some lines sound machine-written (listed at the top). Generate again or rewrite them after using the draft.")+
                        (missing.Length==0&&voiceOk?" All keywords included and the writing passed the human-voice check. Review the draft before adding it.":"");
                } catch(Exception error) {
                    draft=null;
                    feedback.Text=error.Message;
                } finally {
                    generating=false;
                    generate.IsEnabled=cancel.IsEnabled=true;
                    modelPicker.IsEnabled=true;
                    length.IsEnabled=true;
                    rewriteMode.IsEnabled=true;
                    use.IsEnabled=draft!=null;
                }
            });
            controls.Children.Add(generate);
            controls.Children.Add(use);
            controls.Children.Add(cancel);
            dialog.Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e) { e.Cancel=generating; };
            dialog.ShowDialog();
        }

        // Keyword coverage and human-voice findings shown above the draft preview.
        static string DraftCheckSummary(DraftChecks checks) {
            if(checks==null)return "";
            var lines=new List<string>();
            if(checks.keywords!=null&&checks.keywords.Length>0)
                lines.Add("KEYWORDS IN THIS DRAFT: "+String.Join(" · ",checks.keywords.Select(k=>(k.count>0?"✔ ":"✖ ")+k.keyword+(k.count>0?" ("+k.count+"×)":" (missing)"))));
            if(checks.voice!=null) {
                var fixes=(checks.voice.issues??new DraftIssue[0]).Where(i=>i.severity=="error").ToArray();
                lines.Add(checks.voice.passed?"HUMAN VOICE: ✔ passed":"HUMAN VOICE: "+fixes.Length+" thing(s) to rewrite");
                foreach(var issue in fixes.Take(8))lines.Add("  • "+issue.message+(String.IsNullOrEmpty(issue.example)?"":" e.g. \""+issue.example+"\""));
            }
            return lines.Count==0?"":String.Join(Environment.NewLine,lines)+Environment.NewLine+Environment.NewLine+"────────"+Environment.NewLine+Environment.NewLine;
        }

        void SaveKeywordTargets(string primary,string related,string include) {
            if(keywordSettings==null)return;
            var all=File.Exists(keywordSettings)?Data.Read(keywordSettings):new Dictionary<string,object>();
            string key=file.Substring(root.Length+1).Replace('\\','/');
            if(primary==""&&related==""&&include=="")all.Remove(key);
            else all[key]=new Dictionary<string,object>{{"primary",primary},{"related",related},{"include",include}};
            Data.Save(keywordSettings,all);
        }

        async Task<HomepageDraft> RequestHomepageDraft(string content,string guidance,int minNewWords,int maxNewWords,string model,string provider,string apiKey,string query,string[] keywords,string kind="homepage",string mode="add") {
            var serializer=new JavaScriptSerializer();
            string input=serializer.Serialize(new { site=siteName.Substring(0,Math.Min(siteName.Length,300)),
                content=content.Substring(0,Math.Min(content.Length,20000)), guidance, minWords=minNewWords, maxWords=maxNewWords, model, provider, apiKey, query, keywords, kind, mode,
                audience=BriefValue("audience"), market=BriefValue("target_country"), language=BriefValue("language"),
                goal=BriefValue("conversion_goal"), relatedPages=RelatedPagePaths() });
            var info=new ProcessStartInfo("node.exe",Data.Quote(Path.Combine(Data.Root,"scripts","desktop-worker.mjs"))+" draft-homepage") {
                WorkingDirectory=Data.Root, UseShellExecute=false, CreateNoWindow=true, RedirectStandardInput=true,
                RedirectStandardOutput=true, RedirectStandardError=true, StandardOutputEncoding=Encoding.UTF8,
                StandardErrorEncoding=Encoding.UTF8 };
            using(var worker=Process.Start(info)) {
                var output=worker.StandardOutput.ReadToEndAsync();
                var errors=worker.StandardError.ReadToEndAsync();
                byte[] bytes=Encoding.UTF8.GetBytes(input);
                await worker.StandardInput.BaseStream.WriteAsync(bytes,0,bytes.Length);
                worker.StandardInput.Close();
                await Task.WhenAll(output,errors);
                await Task.Run(delegate { worker.WaitForExit(); });
                if (String.IsNullOrWhiteSpace(output.Result))
                    throw new InvalidOperationException("The draft worker could not start. Check Node.js and your Codex connection.");
                var result=serializer.Deserialize<HomepageDraft>(output.Result.Trim());
                if (worker.ExitCode!=0||result.sections==null||result.seo==null)
                    throw new InvalidOperationException(result.message??"Codex did not return a homepage draft.");
                return result;
            }
        }

        string BriefValue(string key) {
            string value=Data.Get(brief,key);
            return value.Substring(0,Math.Min(value.Length,300));
        }

        string[] RelatedPagePaths() {
            return files.Where(path=>IsPage(path)&&!String.Equals(path,"index.html",StringComparison.OrdinalIgnoreCase))
                .Select(path=>"/"+String.Join("/",path.Split(Path.DirectorySeparatorChar).Select(Uri.EscapeDataString)))
                .Select(path=>path.EndsWith("/index.html",StringComparison.OrdinalIgnoreCase)?path.Substring(0,path.Length-10):path)
                .Where(path=>path.Length<=200).Distinct(StringComparer.Ordinal).Take(35).ToArray();
        }

        static readonly string[][] SectionLabels = {
            new[]{"Header banner","Page banner","Change this page’s banner image or where its button goes."},
            new[]{"Header","Site header","Edit the site name, logo, and branding links."},
            new[]{"Menu","Navigation menu","Edit the links visitors use to move around your website."},
            new[]{"Footer","Footer","Build a footer with columns, links, and an optional map."},
            new[]{"Page head","Search & browser","Edit the page title, search description, and browser icon."},
            new[]{"Links","Link destinations","Change where links inside the page go."},
            new[]{"Images","Page images","Replace images and describe them for visitors who use a screen reader."}
        };

        void ShowFields(string focusSection=null) {
            fields.Clear();
            form.Children.Clear();
            sections.Children.Clear();
            sectionPanels.Clear();
            sectionButtons.Clear();
            var pageFields=SitePageField.Read(source.Text);
            bool hasMain=pageFields.Any(field=>field.MainContent);
            foreach(var field in pageFields.Where(field=>InlineText(field,hasMain))) BuildInput(field);
            foreach (var definition in SectionLabels) {
                string section=definition[0];
                var entries=pageFields.Where(field=>field.Group!="Footer layout"&&!InlineText(field,hasMain)&&SettingsGroup(field)==section).ToList();
                if (entries.Count==0&&section!="Header banner"&&section!="Menu"&&section!="Footer"&&section!="Page head") continue;
                var panel=new StackPanel();
                sectionPanels.Add(section,panel);
                panel.Children.Add(new TextBlock { Text=definition[1], FontSize=23, FontWeight=FontWeights.SemiBold,
                    Foreground=Brushes.Wheat });
                panel.Children.Add(new TextBlock { Text=definition[2], Foreground=Foreground,
                    TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,5,0,12) });
                var show=makeButton(definition[1],delegate { SelectSection(section); });
                show.Margin=new Thickness(0,0,0,6);
                show.MinHeight=36;
                sectionButtons.Add(section,show);
                sections.Children.Add(show);
                AddSectionAction(section,panel);
                var handledLinks=new HashSet<int>();
                int linkNumber=0;
                foreach(var field in entries) {
                    if(field.LinkStart<0) { AddInput(panel,field,field.Label);continue; }
                    if(!handledLinks.Add(field.LinkStart))continue;
                    var card=new StackPanel();
                    string linkTitle=(section=="Menu"?"Menu link ":"Link ")+(++linkNumber);
                    var inline=pageFields.FirstOrDefault(value=>value.LinkStart==field.LinkStart&&InlineText(value,hasMain));
                    var caption=new TextBlock { Text=linkTitle,
                        FontWeight=FontWeights.SemiBold, Foreground=Brushes.Wheat, Margin=new Thickness(0,0,0,5) };
                    if(inline!=null)caption.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding("Text") {
                        Source=fields[inline], StringFormat=linkTitle+" · {0}" });
                    card.Children.Add(caption);
                    foreach(var part in entries.Where(value=>value.LinkStart==field.LinkStart).OrderBy(value=>value.Attribute=="href"?1:0))
                        AddInput(card,part,part.Attribute=="href"?"Link address":"Link text");
                    panel.Children.Add(new Border { Child=card, Padding=new Thickness(11,7,11,0),
                        Margin=new Thickness(0,0,0,10), CornerRadius=new CornerRadius(5),
                        Background=new SolidColorBrush(Color.FromRgb(54,58,43)),
                        BorderBrush=new SolidColorBrush(Color.FromRgb(89,93,68)), BorderThickness=new Thickness(1) });
                }
            }
            string requested=focusSection??activeSection;
            SelectSection(requested!=null&&sectionPanels.ContainsKey(requested)?requested:"Header banner");
            ShowDocument(pageFields);
        }

        static bool InlineText(SitePageField field,bool hasMain) {
            return field.Attribute==null && (field.MainContent||field.Group=="Header banner"||
                !hasMain&&field.Group=="Page content");
        }

        static string SettingsGroup(SitePageField field) {
            if(field.Group!="Page content")return field.Group;
            if(field.Attribute=="href")return "Links";
            return field.Attribute=="src"||field.Attribute=="alt"?"Images":"";
        }

        void ShowDocument(List<SitePageField> pageFields) {
            document.Children.Clear();
            bool hasMain=pageFields.Any(field=>field.MainContent);
            int imageIndex=-1;
            var issues=new List<Tuple<string,Action>>();   // Page check: what to fix, and how to get there
            string pageHtml=EditedText();
            int bylineStart=pageHtml.IndexOf("<!-- agentic:byline:start -->",StringComparison.Ordinal), bylineEnd=pageHtml.IndexOf("<!-- agentic:byline:end -->",StringComparison.Ordinal);
            if(bylineEnd<bylineStart)bylineStart=-1;
            int crumbsStart=pageHtml.IndexOf("<!-- agentic:breadcrumbs:start -->",StringComparison.Ordinal), crumbsEnd=pageHtml.IndexOf("<!-- agentic:breadcrumbs:end -->",StringComparison.Ordinal);
            if(crumbsEnd<crumbsStart)crumbsStart=-1;
            bool bylineShown=false;
            var linksShown=new HashSet<int>();
            Action<FrameworkElement> goTo=target=>{ modes.SelectedIndex=0; Dispatcher.BeginInvoke(new Action(delegate { target.BringIntoView(); target.Focus(); }),System.Windows.Threading.DispatcherPriority.Background); };
            Action<SitePageField> goToSetting=setting=>{ TextBox box; if(!fields.TryGetValue(setting,out box))return; modes.SelectedIndex=1; Dispatcher.BeginInvoke(new Action(delegate { string group=SettingsGroup(setting); if(group!=""&&sectionPanels.ContainsKey(group))SelectSection(group); box.BringIntoView(); box.Focus(); }),System.Windows.Threading.DispatcherPriority.Background); };
            foreach(var field in pageFields) {
                if(field.Attribute=="src") {
                    imageIndex++;
                    if(field.MainContent||field.Group=="Header banner"||field.Group=="Shared header banner"||
                        field.Group=="Shared footer banner")ShowDocumentImage(field,imageIndex);
                    continue;
                }
                TextBox edit;
                if(!InlineText(field,hasMain)||!fields.TryGetValue(field,out edit))continue;
                // Managed blocks (author byline, breadcrumbs) are shown as one line and changed in their own tool.
                if(bylineStart>=0&&field.Start>bylineStart&&field.Start<bylineEnd) {
                    if(!bylineShown) {
                        bylineShown=true;
                        string line=System.Net.WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(pageHtml.Substring(bylineStart,bylineEnd-bylineStart),"<[^>]+>"," "),@"\s+"," ")).Trim();
                        document.Children.Add(new TextBlock { Text=line+"   (change it in SEO tools → Author & byline)", Foreground=Brushes.SlateGray, FontStyle=FontStyles.Italic, TextWrapping=TextWrapping.Wrap, Margin=new Thickness(4,0,0,10) });
                    }
                    continue;
                }
                if(crumbsStart>=0&&field.Start>crumbsStart&&field.Start<crumbsEnd)continue;
                bool title=field.Label=="Main heading", heading=field.Label=="Section heading";
                Brush ink=field.LinkStart>=0?Brushes.DarkSlateBlue:Brushes.DarkSlateGray;
                var inline=new TextBox { FontSize=title?33:heading?23:16, Foreground=ink,
                    FontWeight=title||heading?FontWeights.SemiBold:FontWeights.Normal, Background=Brushes.Transparent,
                    BorderBrush=Brushes.Transparent, BorderThickness=new Thickness(1), TextWrapping=TextWrapping.Wrap,
                    AcceptsReturn=!title&&!heading, Padding=new Thickness(4,2,4,2),
                    Margin=new Thickness(0,heading?12:0,0,heading?4:10) };
                inline.SetBinding(TextBox.TextProperty,new System.Windows.Data.Binding("Text") {
                    Source=edit, Mode=System.Windows.Data.BindingMode.TwoWay,
                    UpdateSourceTrigger=System.Windows.Data.UpdateSourceTrigger.PropertyChanged });
                bool emptyButton=field.Label==SitePageField.EmptyButtonLabel;
                inline.IsKeyboardFocusWithinChanged+=delegate { inline.BorderBrush=inline.IsKeyboardFocusWithin?Brushes.DarkKhaki:emptyButton?Brushes.OrangeRed:Brushes.Transparent; };
                System.Windows.Automation.AutomationProperties.SetName(inline,"Edit "+field.Label.ToLowerInvariant());
                if(emptyButton) {
                    string target=Regex.Match(EditedText().Substring(Math.Max(0,field.LinkStart)),@"^<a\b[^>]*\bhref=[""']([^""']*)").Groups[1].Value;
                    document.Children.Add(new TextBlock { Text="⚠ This button has no text, so it shows as an empty box"+(target==""?"":" (it links to "+target+")")+". Type its label below, for example \"Sign up now\":",
                        Foreground=Brushes.OrangeRed, TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,6,0,2) });
                    inline.BorderBrush=Brushes.OrangeRed; inline.Background=new SolidColorBrush(Color.FromRgb(255,248,225));
                    inline.FontSize=16; inline.AcceptsReturn=false;
                    issues.Add(Tuple.Create("A button has no text, so it shows as an empty box. Type its label.",(Action)delegate{goTo(inline);}));
                }
                document.Children.Add(inline);
                if(!emptyButton&&Regex.IsMatch(field.Value,@"preview notice|preview-only|registration is unavailable|lorem ipsum|\bTODO\b|Write this page's content here",RegexOptions.IgnoreCase))
                    issues.Add(Tuple.Create("Some text still talks about a preview or placeholder: \""+(field.Value.Length>70?field.Value.Substring(0,67)+"…":field.Value)+"\"",(Action)delegate{goTo(inline);}));
                // Links and buttons: edit where they go right under their text.
                if(field.LinkStart>=0&&linksShown.Add(field.LinkStart)) {
                    var hrefField=pageFields.FirstOrDefault(f=>f.Attribute=="href"&&f.LinkStart==field.LinkStart);
                    TextBox hrefEdit;
                    if(hrefField!=null&&fields.TryGetValue(hrefField,out hrefEdit)) {
                        var row=new DockPanel { Margin=new Thickness(18,-6,0,10) };
                        var label=new TextBlock { Text="↳ goes to: ",Foreground=Brushes.Gray,FontSize=12,VerticalAlignment=VerticalAlignment.Center };
                        DockPanel.SetDock(label,Dock.Left); row.Children.Add(label);
                        var href=new TextBox { FontSize=12,Padding=new Thickness(4,1,4,1),Foreground=Brushes.DarkSlateBlue,Background=new SolidColorBrush(Color.FromRgb(246,246,250)),BorderBrush=Brushes.LightGray };
                        href.SetBinding(TextBox.TextProperty,new System.Windows.Data.Binding("Text") { Source=hrefEdit, Mode=System.Windows.Data.BindingMode.TwoWay, UpdateSourceTrigger=System.Windows.Data.UpdateSourceTrigger.PropertyChanged });
                        System.Windows.Automation.AutomationProperties.SetName(href,"Where this link goes");
                        row.Children.Add(href);
                        document.Children.Add(row);
                        string problem=LinkProblem(hrefField.Value);
                        if(problem!=null) {
                            href.BorderBrush=Brushes.OrangeRed;
                            issues.Add(Tuple.Create(problem+" (\""+(field.Value==""?"empty button":field.Value)+"\")",(Action)delegate{goTo(href);}));
                        }
                    }
                }
            }
            foreach(var alt in pageFields.Where(f=>f.Attribute=="alt"&&f.MainContent&&String.IsNullOrWhiteSpace(f.Value))) {
                var capture=alt;
                issues.Add(Tuple.Create("An image has no description. Add one for screen readers and Google.",(Action)delegate{goToSetting(capture);}));
            }
            // Heading outline: one H1, no skipped levels, no empty headings.
            {
                string page=EditedText();
                var mainMatch=Regex.Match(page,@"<main\b[\s\S]*?</main\s*>",RegexOptions.IgnoreCase);
                string scope=mainMatch.Success?mainMatch.Value:page;
                int h1Count=Regex.Matches(page,@"<h1\b",RegexOptions.IgnoreCase).Count, previous=0;
                if(h1Count!=1)issues.Add(Tuple.Create(h1Count==0?"The page has no main heading (H1). Every page needs exactly one.":"The page has "+h1Count+" main headings (H1). Keep one and make the others H2.",(Action)delegate{modes.SelectedIndex=2;}));
                foreach(Match h in Regex.Matches(scope,@"<h([1-6])\b[^>]*>([\s\S]*?)</h\1\s*>",RegexOptions.IgnoreCase)) {
                    int level=Int32.Parse(h.Groups[1].Value);
                    string label=System.Net.WebUtility.HtmlDecode(Regex.Replace(h.Groups[2].Value,"<[^>]+>","")).Trim();
                    if(label=="")issues.Add(Tuple.Create("An empty H"+level+" heading. Give it text or remove it (Advanced).",(Action)delegate{modes.SelectedIndex=2;}));
                    else if(previous>0&&level>previous+1)issues.Add(Tuple.Create("Heading \""+(label.Length>50?label.Substring(0,47)+"…":label)+"\" jumps from H"+previous+" to H"+level+". It should be H"+(previous+1)+" (Advanced).",(Action)delegate{modes.SelectedIndex=2;}));
                    previous=level;
                }
            }
            var searchDescription=pageFields.FirstOrDefault(f=>f.Label=="Search description");
            if(searchDescription!=null&&String.IsNullOrWhiteSpace(searchDescription.Value))
                issues.Add(Tuple.Create("The page has no search description (the text Google shows under the title).",(Action)delegate{goToSetting(searchDescription);}));
            foreach(int figure in SitePageField.EmptyFigures(EditedText())) {
                int at=figure;
                var card=new StackPanel { Margin=new Thickness(0,6,0,12) };
                card.Children.Add(new TextBlock { Text="⚠ An image area on this page is empty, so visitors see a blank space.",Foreground=Brushes.OrangeRed,TextWrapping=TextWrapping.Wrap });
                var fill=makeButton("Choose image for this area",delegate {
                    string url=PickImage("image");
                    if(url==null)return;
                    var alt=AskForText(this,"Describe the image","Image description (for screen readers and Google)");
                    ApplySectionEdit(SitePageField.FillFigure(EditedText(),at,url,alt==null?"":alt[0]),null);
                    status.Text="Image added. Select Save changes to keep it.";
                });
                fill.HorizontalAlignment=HorizontalAlignment.Left; fill.Margin=new Thickness(0,4,0,0);
                card.Children.Add(fill);
                document.Children.Insert(0,card);
                issues.Add(Tuple.Create("An image area is empty, so visitors see a blank space. Choose an image for it.",(Action)delegate{goTo(fill);}));
            }
            // A brand-new page: invite the owner to add content.
            if(pageHtml.Contains("agentic-new-page")&&!Regex.IsMatch(Regex.Match(pageHtml.Replace("<p>Write this page's content here. Click this text in the editor to change it.</p>",""),@"<main\b[\s\S]*?</main\s*>",RegexOptions.IgnoreCase).Value,@"<(p|img|section|ul|ol|table|figure|h2)\b",RegexOptions.IgnoreCase)) {
                var start=new StackPanel{Margin=new Thickness(0,0,0,14)};
                start.Children.Add(new TextBlock{Text="✨ Your new page is ready",FontSize=18,FontWeight=FontWeights.SemiBold,Foreground=Brushes.DarkSlateGray});
                start.Children.Add(new TextBlock{Text="It has your website's design and its title. Click the title below to change it, then add what you want: a paragraph, heading, image or button. Add as many as you like.",TextWrapping=TextWrapping.Wrap,Foreground=Brushes.DarkSlateGray,Margin=new Thickness(0,4,0,8)});
                var addFirst=makeButton("+ Add to page",OpenContentMenu);
                addFirst.HorizontalAlignment=HorizontalAlignment.Left;
                start.Children.Add(addFirst);
                document.Children.Insert(0,new Border{Child=start,Padding=new Thickness(14,12,14,12),CornerRadius=new CornerRadius(6),BorderThickness=new Thickness(1),
                    BorderBrush=Brushes.DarkKhaki,Background=new SolidColorBrush(Color.FromRgb(250,246,230)),Margin=new Thickness(0,0,0,12)});
            }
            // Page check summary at the very top.
            var check=new StackPanel { Margin=new Thickness(0,0,0,14) };
            var checkBorder=new Border { Child=check, Padding=new Thickness(12,10,12,10), CornerRadius=new CornerRadius(6), BorderThickness=new Thickness(1),
                BorderBrush=issues.Count==0?Brushes.MediumSeaGreen:Brushes.OrangeRed, Background=issues.Count==0?new SolidColorBrush(Color.FromRgb(236,248,240)):new SolidColorBrush(Color.FromRgb(255,244,236)) };
            check.Children.Add(new TextBlock { Text=issues.Count==0?"✔ Page check: nothing to fix on this page.":"Page check: "+issues.Count+" thing"+(issues.Count==1?"":"s")+" to fix on this page",
                FontWeight=FontWeights.SemiBold, Foreground=Brushes.DarkSlateGray, TextWrapping=TextWrapping.Wrap });
            if(issues.Count==0) check.Children.Add(new TextBlock { Text="Click any text below to change it. Buttons and links show where they go underneath.",Foreground=Brushes.DarkSlateGray,FontSize=12,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,3,0,0) });
            foreach(var issue in issues.Take(12)) {
                var row=new DockPanel { Margin=new Thickness(0,6,0,0) };
                var show=makeButton("Show me",issue.Item2); show.Padding=new Thickness(9,4,9,4); show.Margin=new Thickness(8,0,0,0);
                DockPanel.SetDock(show,Dock.Right); row.Children.Add(show);
                row.Children.Add(new TextBlock { Text="• "+issue.Item1, Foreground=Brushes.DarkSlateGray, TextWrapping=TextWrapping.Wrap, VerticalAlignment=VerticalAlignment.Center });
                check.Children.Add(row);
            }
            document.Children.Insert(0,checkBorder);
            if(document.Children.Count==0)document.Children.Add(new TextBlock {
                Text="This page has no editable text. Use Page settings or Advanced for more options.",
                TextWrapping=TextWrapping.Wrap, Foreground=Brushes.DarkSlateGray });
        }

        // Why a link would not work for visitors, or null when it looks fine.
        string LinkProblem(string href) {
            string value=(href??"").Trim();
            if(value==""||value=="#")return "A button or link does not go anywhere yet";
            if(Regex.IsMatch(value,@"^#signup-preview",RegexOptions.IgnoreCase))return "The Sign up button still goes to the preview placeholder";
            // A full address on this website's own domain is checked like a local link.
            Uri absolute; string ownDomain=BriefValue("domain").Trim().ToLowerInvariant().Replace("https://","").Replace("http://","").TrimEnd('/');
            if(ownDomain.StartsWith("www."))ownDomain=ownDomain.Substring(4);
            if(ownDomain!=""&&Uri.TryCreate(value,UriKind.Absolute,out absolute)&&(absolute.Scheme=="https"||absolute.Scheme=="http")&&
                (absolute.Host.ToLowerInvariant()==ownDomain||absolute.Host.ToLowerInvariant()=="www."+ownDomain))
                value=absolute.AbsolutePath;
            if(value.StartsWith("#")||value.StartsWith("//")||Regex.IsMatch(value,@"^[a-z][a-z0-9+.-]*:",RegexOptions.IgnoreCase))return null;
            if(!value.StartsWith("/"))return null;
            string path=Uri.UnescapeDataString(value.Split('?','#')[0]).TrimStart('/').Replace('/',Path.DirectorySeparatorChar);
            try {
                string full=Path.GetFullPath(Path.Combine(root,path));
                if(!full.StartsWith(root,StringComparison.OrdinalIgnoreCase))return null;
                bool exists=File.Exists(full)||File.Exists(Path.Combine(full,"index.html"))||File.Exists(full.TrimEnd(Path.DirectorySeparatorChar)+".html")||(path==""&&File.Exists(Path.Combine(root,"index.html")));
                return exists?null:"A link goes to a page that does not exist on your website: "+value;
            } catch(ArgumentException) { return null; }
        }

        void ShowDocumentImage(SitePageField field,int imageIndex) {
            string address=field.Value;
            bool header=field.Group=="Shared header banner",footer=field.Group=="Shared footer banner",shared=header||footer;
            string title=header?"Header banner · all pages":footer?"Footer banner · all pages":
                field.Group=="CTA widget"?"CTA image":field.Group=="Header banner"?"Page banner":"Page image";
            var card=new StackPanel { Margin=new Thickness(0,0,0,12) };
            var tools=new WrapPanel { Margin=new Thickness(0,0,0,5) };
            tools.Children.Add(new TextBlock { Text=title,Foreground=Brushes.DarkSlateGray,
                FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,0) });
            if(shared||field.Group=="CTA widget") {
                var edit=makeButton(shared?"Edit banner":"Edit CTA",delegate { if(shared)ApplySharedBanner(header);else OpenCtaWidget(); });
                edit.Margin=new Thickness(0,0,6,0);
                tools.Children.Add(edit);
            }
            if(!shared&&field.Group!="CTA widget") {
                string currentLink=SitePageField.ImageLink(EditedText(),field.ElementStart);
                var linkButton=makeButton(currentLink==""?"Link image…":"Image link: "+(currentLink.Length>28?currentLink.Substring(0,25)+"…":currentLink),delegate {
                    var current=SitePageField.Read(EditedText()).FirstOrDefault(f=>f.Attribute=="src"&&f.ElementStart==field.ElementStart);
                    if(current==null)throw new InvalidOperationException("This image changed. Select the page again, then try once more.");
                    string existing=SitePageField.ImageLink(EditedText(),current.ElementStart);
                    var values=AskForText(this,"Where should this image go when clicked?","Link (optional: leave empty to make it a plain image again), e.g. https://example.com or /sign-up/");
                    if(values==null)return;
                    ApplySectionEdit(SitePageField.SetImageLink(EditedText(),current.ElementStart,values[0]),null);
                    status.Text=values[0].Trim()==""?(existing==""?"The image has no link.":"Link removed. The image is no longer clickable."):"The image now goes to "+values[0].Trim()+" when clicked. Select Save changes to keep it.";
                });
                linkButton.Margin=new Thickness(0,0,6,0);
                tools.Children.Add(linkButton);
                var change=makeButton("Change image",delegate {
                    string url=PickImage("image");
                    if(url==null)return;
                    var current=SitePageField.Read(EditedText()).FirstOrDefault(f=>f.Attribute=="src"&&f.ElementStart==field.ElementStart);
                    if(current==null)throw new InvalidOperationException("This image changed. Select the page again, then try once more.");
                    ApplySectionEdit(SitePageField.Apply(EditedText(),new[]{new KeyValuePair<SitePageField,string>(current,url)}),null);
                    status.Text="Image changed. Check its description in Page settings > Images, then select Save changes.";
                });
                change.Margin=new Thickness(0,0,6,0);
                tools.Children.Add(change);
            }
            tools.Children.Add(makeButton(shared?"Remove banner from all pages":"Remove image",delegate {
                if(shared)RemoveSiteBanner(header);
                else if(Popup.Show(this,"Remove this image from the selected page?","Remove image",
                    MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes)
                    ApplySectionEdit(SitePageField.RemovePageImage(EditedText(),imageIndex),null);
            }));
            card.Children.Add(tools);
            document.Children.Add(card);
            if(!address.StartsWith("/")||address.StartsWith("//")) {
                card.Children.Add(new TextBlock { Text=address,Foreground=Brushes.DarkSlateGray,TextWrapping=TextWrapping.Wrap });
                return;
            }
            try {
                string local=Path.GetFullPath(Path.Combine(root,address.TrimStart('/').Replace('/',Path.DirectorySeparatorChar)));
                if(!local.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||!File.Exists(local))return;
                RequirePlainPath(local);
                var bitmap=new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption=BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth=720;
                bitmap.UriSource=new Uri(local);
                bitmap.EndInit();
                card.Children.Add(new Image { Source=bitmap, Stretch=Stretch.Uniform, MaxHeight=320 });
            } catch (Exception) { }
        }

        sealed class BannerPage {
            internal string Path, Pending, Backup;
        }

        static int SaveSharedBanner(string directory,string selected,string current,bool atTop,string url,string description) {
            return SaveAcrossPages(directory,selected,current,html=>SitePageField.SetSharedBanner(html,atTop,url,description));
        }

        static int SaveAcrossPages(string directory,string selected,string current,Func<string,string> update) {
            return SaveAcrossPages(directory,selected,current,(relative,html)=>update(html));
        }
        static int SaveAcrossPages(string directory,string selected,string current,Func<string,string,string> update) {
            var changes=new List<BannerPage>();
            var applied=new Stack<BannerPage>();
            try {
                // Only real pages: never search-engine verification files, error pages or fragments without a body.
                foreach(string page in SiteFiles(directory).Where(p=>IsEditorPage(p.Substring(directory.Length+1))).ToArray()) {
                    string saved=File.ReadAllText(page);
                    string html=String.Equals(page,selected,StringComparison.OrdinalIgnoreCase)?current:saved;
                    if(!Regex.IsMatch(html,@"<body\b",RegexOptions.IgnoreCase))continue;
                    string updated=update(page.Substring(directory.Length+1),html);
                    if(updated==saved)continue;
                    string temporary=Path.Combine(Path.GetDirectoryName(page),".banner-"+Guid.NewGuid().ToString("N"));
                    var change=new BannerPage {Path=page,Pending=temporary+".tmp",Backup=temporary+".bak"};
                    changes.Add(change);
                    File.WriteAllText(change.Pending,updated,new UTF8Encoding(false));
                }
                foreach(var change in changes) {
                    File.Replace(change.Pending,change.Path,change.Backup);
                    applied.Push(change);
                }
            } catch {
                foreach(var change in applied)File.Replace(change.Backup,change.Path,null);
                throw;
            } finally {
                foreach(var change in changes)if(File.Exists(change.Pending))File.Delete(change.Pending);
            }
            foreach(var change in changes)if(File.Exists(change.Backup))File.Delete(change.Backup);
            return changes.Count;
        }

        void OpenSiteBranding() {
            var window=new Window { Owner=this, Title="Site logo & favicon", Width=520, SizeToContent=SizeToContent.Height,
                WindowStartupLocation=WindowStartupLocation.CenterOwner, Background=Background, Foreground=Foreground };
            var panel=new StackPanel { Margin=new Thickness(18) };
            window.Content=panel;
            panel.Children.Add(new TextBlock { Text="The logo appears in your navigation. The favicon is the small browser tab icon.",
                TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,0,0,12) });
            panel.Children.Add(makeButton("Set navigation logo on all pages",delegate { SetBranding(false); }));
            panel.Children.Add(makeButton("Set browser icon on all pages",delegate { SetBranding(true); }));
            panel.Children.Add(makeButton("Close",window.Close));
            window.ShowDialog();
        }

        void SetBranding(bool favicon) {
            RequireHtml();
            string current=EditedText();
            string url=PickImage(favicon?"favicon":"logo");
            if(url==null)return;
            int count=SaveAcrossPages(root,file,current,html=>favicon?SitePageField.SetSiteFavicon(html,url):
                SitePageField.SetSiteLogo(html,url,siteName));
            LoadFile(file.Substring(root.Length+1));
            status.Text=(favicon?"Browser icon":"Navigation logo")+" saved on "+count+" pages.";
        }

        void ChangeMenuColor() {
            RequireHtml();
            string current=EditedText();
            string saved=SitePageField.MenuColor(current);
            var dialog=new Window { Owner=this,Title="Menu color",Width=520,SizeToContent=SizeToContent.Height,
                WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Background,Foreground=Foreground };
            var panel=new StackPanel { Margin=new Thickness(20) };
            dialog.Content=panel;
            panel.Children.Add(new TextBlock { Text="Menu color",FontSize=23,Foreground=Brushes.Wheat });
            panel.Children.Add(new TextBlock { Text="Choose the background for the top navigation on all pages.",
                TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,10) });
            var swatches=new WrapPanel();
            panel.Children.Add(swatches);
            var input=new TextBox { Text=saved==""?"#101217":saved,MaxLength=7,Padding=new Thickness(7),Width=140,
                HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,4,0,8) };
            var label=new Label { Content="Custom color (hex)",Target=input,Foreground=Foreground };
            System.Windows.Automation.AutomationProperties.SetLabeledBy(input,label);
            panel.Children.Add(label);panel.Children.Add(input);
            var sample=new Border { Padding=new Thickness(12),CornerRadius=new CornerRadius(5),Margin=new Thickness(0,5,0,10) };
            var sampleText=new TextBlock { Text="Home     About     Contact",FontSize=17,FontWeight=FontWeights.SemiBold };
            sample.Child=sampleText;
            panel.Children.Add(sample);
            var feedback=new TextBlock { Foreground=Brushes.Wheat,TextWrapping=TextWrapping.Wrap };
            panel.Children.Add(feedback);
            var actions=new WrapPanel { Margin=new Thickness(0,10,0,0) };
            panel.Children.Add(actions);
            var apply=makeButton("Apply to all pages",delegate {
                ApplyMenuColor(current,input.Text.ToUpperInvariant());
                dialog.DialogResult=true;
            });
            actions.Children.Add(apply);
            var reset=makeButton("Restore template colors",delegate {
                ApplyMenuColor(current,"");
                dialog.DialogResult=true;
            });
            reset.IsEnabled=saved!="";
            actions.Children.Add(reset);
            actions.Children.Add(makeButton("Cancel",dialog.Close));
            foreach(Button action in actions.Children)action.Margin=new Thickness(0,0,6,0);
            foreach(var option in new[]{new[]{"Dark","#101217"},new[]{"White","#FFFFFF"},new[]{"Blue","#173D7A"},
                new[]{"Green","#155D44"},new[]{"Gold","#F3C34B"}}) {
                string hex=option[1];
                var preset=makeButton(option[0],delegate { input.Text=hex; });
                preset.Background=(Brush)new BrushConverter().ConvertFromString(hex);
                preset.Foreground=(Brush)new BrushConverter().ConvertFromString(SitePageField.MenuInk(hex));
                preset.Margin=new Thickness(0,0,6,5);
                swatches.Children.Add(preset);
            }
            Action updatePreview=delegate {
                string value=input.Text;
                bool valid=SitePageField.IsMenuColor(value);
                apply.IsEnabled=valid;
                feedback.Text=valid?"Link text adjusts for readability.":"Enter a color such as #173D7A.";
                if(!valid)return;
                sample.Background=(Brush)new BrushConverter().ConvertFromString(value);
                sampleText.Foreground=(Brush)new BrushConverter().ConvertFromString(SitePageField.MenuInk(value));
            };
            input.TextChanged+=delegate { updatePreview(); };
            updatePreview();
            dialog.ShowDialog();
        }

        void ApplyMenuColor(string current,string color) {
            int changes=SaveAcrossPages(root,file,current,html=>SitePageField.SetMenuColor(html,color));
            LoadFile(file.Substring(root.Length+1));
            status.Text=changes==0?"The menu color is already set, or no top navigation was found.":
                "Menu color saved on "+changes+" "+(changes==1?"page":"pages")+" in your editable site.";
        }

        void ApplySharedBanner(bool atTop) {
            if(file==null||!IsPage(file))return;
            string label=atTop?"Header banner":"Footer banner";
            string current=EditedText();
            string section=atTop?"Shared header banner":"Shared footer banner";
            var fieldsForBanner=SitePageField.Read(current).Where(field=>field.Group==section).ToList();
            Func<string,string> existing=key=>fieldsForBanner.Where(field=>field.Attribute==key)
                .Select(field=>field.Value).FirstOrDefault()??"";
            StackPanel body;
            var dialog=CreateWidgetDialog(label+" · all pages",out body);
            var image=WidgetImage(dialog,body,existing("src"),atTop?"header-banner":"footer-banner");
            var alt=WidgetText(body,"Image description",existing("alt"));
            var link=WidgetText(body,"Link address (optional)",existing("href"));
            var align=WidgetChoice(body,"Alignment",SitePageField.BannerAlignment(current,atTop),"Centered","Left","Right");
            var actions=new WrapPanel();
            actions.Children.Add(makeButton("Save banner on all pages",delegate {
                if(image.Text==""||String.IsNullOrWhiteSpace(alt.Text))
                    throw new InvalidOperationException("Choose a banner image and add an image description.");
                int count=SaveAcrossPages(root,file,current,html=>SitePageField.SetSharedBanner(html,atTop,
                    image.Text,alt.Text,align.SelectedIndex,link.Text));
                LoadFile(file.Substring(root.Length+1));
                status.Text=label+" saved on "+count+" "+(count==1?"page":"pages")+" in your editable site.";
                dialog.DialogResult=true;
            }));
            if(existing("src")!="")actions.Children.Add(makeButton("Remove banner from all pages",delegate {
                if(RemoveSiteBanner(atTop))dialog.DialogResult=true;
            }));
            actions.Children.Add(makeButton("Cancel",dialog.Close));
            body.Children.Add(actions);
            dialog.ShowDialog();
        }

        bool RemoveSiteBanner(bool atTop) {
            string name=atTop?"header banner":"footer banner";
            if(Popup.Show(this,"Remove the shared "+name+" from all pages?","Remove shared banner",
                MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return false;
            int count=SaveAcrossPages(root,file,EditedText(),html=>SitePageField.RemoveSharedBanner(html,atTop));
            LoadFile(file.Substring(root.Length+1));
            status.Text="Removed the "+name+" from "+count+" "+(count==1?"page.":"pages.");
            return true;
        }

        void OpenCtaWidget() {
            RequireHtml();
            string current=EditedText();
            var existing=SitePageField.ReadCta(current);
            var value=existing??new CtaWidget();
            StackPanel body;
            var dialog=CreateWidgetDialog("Call-to-action button",out body);
            body.Children.Add(new TextBlock {Text="Add a call to action with its own optional image and button. This affects the selected page.",
                TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)});
            var title=WidgetText(body,"Heading",value.Title);
            var text=WidgetText(body,"Supporting text (optional)",value.Text,true);
            var button=WidgetText(body,"Button text",value.Label);
            var address=WidgetText(body,"Button link address",value.Destination);
            var image=WidgetImage(dialog,body,value.Image,"cta");
            var alt=WidgetText(body,"CTA image description",value.Alt);
            var layout=WidgetChoice(body,"Layout",value.Layout,"Stacked","Split · image left","Split · image right");
            image.TextChanged+=delegate { if(image.Text=="")layout.SelectedIndex=0; };
            var position=WidgetChoice(body,"Position on page",existing==null?1:value.Position,"Beginning of content","Bottom of content");
            var design=WidgetChoice(body,"Design",value.Design,"Light","Dark blue","Gold");
            var actions=new WrapPanel();
            actions.Children.Add(makeButton("Apply CTA",delegate {
                if(layout.SelectedIndex!=0&&image.Text=="")throw new InvalidOperationException("Choose a CTA image for the split layout.");
                string updated=SitePageField.SetCta(current,new CtaWidget {
                    Title=title.Text,Text=text.Text,Label=button.Text,Destination=address.Text,
                    Image=image.Text,Alt=alt.Text,Layout=layout.SelectedIndex,Position=position.SelectedIndex,Design=design.SelectedIndex
                });
                ApplySectionEdit(updated,null);
                dialog.DialogResult=true;
            }));
            if(existing!=null)actions.Children.Add(makeButton("Remove button",delegate {
                if(Popup.Show(dialog,"Remove this call-to-action button from the selected page?","Remove button",
                    MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
                ApplySectionEdit(SitePageField.SetCta(current,null),null);
                dialog.DialogResult=true;
            }));
            actions.Children.Add(makeButton("Cancel",dialog.Close));
            body.Children.Add(actions);
            dialog.ShowDialog();
        }

        void OpenFooterLayout() {
            RequireHtml();
            string current=EditedText();
            var existing=SitePageField.ReadFooterLayout(current);
            StackPanel body;
            var dialog=CreateWidgetDialog("Footer layout",out body);
            var scope=WidgetChoice(body,"Apply to",0,"This page","All pages");
            var map=WidgetText(body,"Map address or place name (optional)",existing==null?"":existing.MapAddress);
            var cards=new StackPanel();
            var readColumns=new List<Func<FooterColumn>>();
            Action<FooterColumn> addColumn=column=> {
                var fields=new StackPanel {Margin=new Thickness(0,8,0,12)};
                var heading=WidgetText(fields,"Column heading",column.Heading);
                var copy=WidgetText(fields,"Column text (optional)",column.Text,true);
                var links=new StackPanel();
                var readLinks=new List<Func<KeyValuePair<string,string>>>();
                Action<KeyValuePair<string,string>> addLink=link=> {
                    var row=new StackPanel {Margin=new Thickness(12,0,0,8)};
                    var label=WidgetText(row,"Link text",link.Key);
                    var address=WidgetText(row,"Link address",link.Value);
                    Func<KeyValuePair<string,string>> read=()=>new KeyValuePair<string,string>(label.Text,address.Text);
                    readLinks.Add(read);
                    row.Children.Add(makeButton("Remove link",delegate {readLinks.Remove(read);links.Children.Remove(row);}));
                    links.Children.Add(row);
                };
                fields.Children.Add(links);
                var actions=new WrapPanel();
                actions.Children.Add(makeButton("Add link",delegate {addLink(default(KeyValuePair<string,string>));}));
                Func<FooterColumn> readColumn=()=>new FooterColumn {
                    Heading=heading.Text,Text=copy.Text,Links=readLinks.Select(read=>read()).ToList()
                };
                actions.Children.Add(makeButton("Remove column",delegate {readColumns.Remove(readColumn);cards.Children.Remove(fields);}));
                fields.Children.Add(actions);
                foreach(var link in column.Links)addLink(link);
                cards.Children.Add(fields);
                readColumns.Add(readColumn);
            };
            body.Children.Add(cards);
            if(existing!=null)foreach(var column in existing.Columns)addColumn(column);
            var buttons=new WrapPanel();
            buttons.Children.Add(makeButton("Add column",delegate {addColumn(new FooterColumn());}));
            Action<FooterLayout> apply=layout=> {
                if(scope.SelectedIndex==1) {
                    if(Popup.Show(dialog,"Save this footer layout and any current edits across the editable website?",
                        "Apply to all pages",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
                    int count=SaveAcrossPages(root,file,current,html=>SitePageField.SetFooterLayout(html,layout));
                    LoadFile(file.Substring(root.Length+1));
                    status.Text="Footer layout saved. "+count+" page(s) updated.";
                } else ApplySectionEdit(SitePageField.SetFooterLayout(current,layout),"Footer");
                dialog.DialogResult=true;
            };
            buttons.Children.Add(makeButton("Apply footer layout",delegate {
                apply(new FooterLayout {MapAddress=map.Text,Columns=readColumns.Select(read=>read()).ToList()});
            }));
            buttons.Children.Add(makeButton("Remove footer layout",delegate {apply(null);}));
            buttons.Children.Add(makeButton("Cancel",dialog.Close));
            body.Children.Add(buttons);
            dialog.ShowDialog();
        }

        Window CreateWidgetDialog(string title,out StackPanel body) {
            var dialog=new Window {Owner=this,Title=title,Width=625,SizeToContent=SizeToContent.Height,
                MaxHeight=SystemParameters.WorkArea.Height-35,WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Background=Background,Foreground=Foreground};
            body=new StackPanel {Margin=new Thickness(20)};
            dialog.Content=new ScrollViewer {Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            return dialog;
        }

        TextBox WidgetText(StackPanel body,string label,string value,bool multiline=false) {
            var input=new TextBox {Text=value??"",Padding=new Thickness(6),MinHeight=31,AcceptsReturn=multiline,
                TextWrapping=TextWrapping.Wrap,MaxHeight=100,Margin=new Thickness(0,0,0,6)};
            AddWidgetLabel(body,label,input);
            body.Children.Add(input);
            return input;
        }

        ComboBox WidgetChoice(StackPanel body,string label,int selected,params string[] options) {
            var input=new ComboBox {Margin=new Thickness(0,0,0,6)};
            foreach(string option in options)input.Items.Add(new ComboBoxItem {Content=option});
            input.SelectedIndex=selected;
            AddWidgetLabel(body,label,input);
            body.Children.Add(input);
            return input;
        }

        TextBox WidgetImage(Window owner,StackPanel body,string value,string prefix) {
            var input=new TextBox {Text=value??"",IsReadOnly=true,Padding=new Thickness(6)};
            AddWidgetLabel(body,prefix=="cta"?"CTA image":prefix=="product"?"Image (product or app picture)":"Banner image",input);
            var row=new DockPanel {Margin=new Thickness(0,0,0,5)};
            var remove=makeButton("Clear image",delegate { input.Clear(); });
            var choose=makeButton("Choose image",delegate {string url=PickImage(prefix,owner);if(url!=null)input.Text=url;});
            foreach(var action in new[]{remove,choose}) {
                DockPanel.SetDock(action,Dock.Right);
                action.Margin=new Thickness(5,0,0,0);
                row.Children.Add(action);
            }
            row.Children.Add(input);
            body.Children.Add(row);
            return input;
        }

        void AddWidgetLabel(StackPanel body,string text,Control input) {
            var label=new Label {Content=text,Target=input,Foreground=Foreground};
            System.Windows.Automation.AutomationProperties.SetLabeledBy(input,label);
            body.Children.Add(label);
        }

        void SelectSection(string section) {
            if(activeSection!=section||form.Children.Count==0) {
                form.Children.Clear();
                form.Children.Add(sectionPanels[section]);
                formScroll.ScrollToTop();
            }
            activeSection=section;
            foreach(var entry in sectionButtons) {
                bool active=entry.Key==section;
                entry.Value.Background=active?Brushes.Wheat:new SolidColorBrush(Color.FromRgb(64,64,44));
                entry.Value.Foreground=active?Brushes.DarkSlateGray:Foreground;
                entry.Value.BorderBrush=active?Brushes.Wheat:new SolidColorBrush(Color.FromRgb(121,107,74));
                entry.Value.FontWeight=active?FontWeights.SemiBold:FontWeights.Normal;
            }
        }

        TextBox BuildInput(SitePageField field) {
            var input=new TextBox { Text=field.Value, MinHeight=34, Padding=new Thickness(8,5,8,5),
                TextWrapping=TextWrapping.Wrap, AcceptsReturn=field.Label=="Paragraph"||field.Label=="Banner text", MaxHeight=160,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
            input.TextChanged+=delegate { status.Text="Unsaved changes"; };
            fields.Add(field,input);
            return input;
        }

        void AddInput(StackPanel panel,SitePageField field,string name) {
            var label=new Label { Content=name, Foreground=Foreground, Padding=new Thickness(0,3,0,4) };
            var input=BuildInput(field);
            label.Target=input;
            System.Windows.Automation.AutomationProperties.SetLabeledBy(input,label);
            panel.Children.Add(label);
            var row=new DockPanel { Margin=new Thickness(0,0,0,9) };
            if (field.Attribute=="src") {
                var choose=makeButton("Choose image?",delegate { string url=PickImage("image"); if(url!=null) input.Text=url; });
                choose.Margin=new Thickness(8,0,0,0);
                DockPanel.SetDock(choose,Dock.Right);
                row.Children.Add(choose);
            }
            row.Children.Add(input);
            panel.Children.Add(row);
        }

        void AddSectionAction(string section,StackPanel panel) {
            Button action=null;
            if(section=="Header banner"&&!SitePageField.HasBannerImage(source.Text)) action=makeButton("Add banner image",delegate {
                string current=EditedText();
                string url=PickImage("banner");
                if(url!=null)ApplySectionEdit(SitePageField.AddBannerImage(current,url),section);
            });
            else if(section=="Menu") {
                var color=makeButton("Menu color",ChangeMenuColor);
                color.HorizontalAlignment=HorizontalAlignment.Left;
                color.Margin=new Thickness(0,0,0,7);
                panel.Children.Add(color);
                action=makeButton("Add menu link",delegate {
                string[] values=AskForText("Add menu link","Menu label","Link destination");
                if(values!=null)ApplySectionEdit(SitePageField.AddMenuLink(EditedText(),values[0],values[1]),section);
                });
            }
            else if(section=="Footer") {
                var builder=makeButton("Edit footer layout",OpenFooterLayout);
                builder.HorizontalAlignment=HorizontalAlignment.Left;
                builder.Margin=new Thickness(0,0,0,7);
                panel.Children.Add(builder);
                action=makeButton("Add footer text",delegate {
                    string[] values=AskForText("Add footer text","Footer text");
                    if(values!=null)ApplySectionEdit(SitePageField.AddFooterText(EditedText(),values[0]),section);
                });
            }
            else if(section=="Page head")action=makeButton("Set browser icon on all pages",delegate { SetBranding(true); });
            else if(section=="Header")action=makeButton("Set navigation logo on all pages",delegate { SetBranding(false); });
            if(action!=null) {
                action.HorizontalAlignment=HorizontalAlignment.Left;
                action.Margin=new Thickness(0,0,0,7);
                panel.Children.Add(action);
            }
        }

        void OpenContentMenu() {
            var menu=new ContextMenu { PlacementTarget=addContent,
                Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach(var entry in new[]{new[]{"heading","Heading"},new[]{"paragraph","Paragraph"},
                new[]{"image","Image"},new[]{"button","Button"}}) {
                string kind=entry[0], label=entry[1];
                var item=new MenuItem { Header=label, Foreground=Brushes.DarkSlateGray };
                item.Click+=delegate {
                    try { AddPageBlock(kind,"Add "+label.ToLowerInvariant()); }
                    catch(Exception error) { status.Text=error.Message; }
                };
                menu.Items.Add(item);
            }
            addContent.ContextMenu=menu;
            menu.IsOpen=true;
        }

        void AddPageBlock(string kind,string label) {
            string[] labels=kind=="button"?new[]{"Button text","Link address"}:
                kind=="image"?new[]{"Image description (for screen readers and Google)","Link when clicked (optional, e.g. https://example.com or /sign-up/)"}:
                new[]{kind=="heading"?"Heading text":"Paragraph text"};
            var values=AskForText(label,labels);
            if(values==null)return;
            string address=kind=="image"?PickImage("page-image"):values.Length>1?values[1]:null;
            if(kind=="image"&&address==null)return;
            string link=kind=="image"&&values.Length>1&&!String.IsNullOrWhiteSpace(values[1])?values[1].Trim():null;
            ApplySectionEdit(SitePageField.AddPageBlock(EditedText(),kind,values[0],address,link),null);
            documentScroll.ScrollToBottom();
        }

        void ApplySectionEdit(string updated,string section) {
            source.Text=updated;
            ShowFields(section);
            status.Text="Changes are ready to review. Choose Save changes to keep them.";
        }

        string[] AskForText(string title,params string[] labels) {
            return AskForText(this,title,labels);
        }

        string[] AskForText(Window owner,string title,params string[] labels) {
            var dialog=new Window { Owner=owner, Title=title, Width=520, SizeToContent=SizeToContent.Height,
                WindowStartupLocation=WindowStartupLocation.CenterOwner, Background=Background, Foreground=Foreground };
            var panel=new StackPanel { Margin=new Thickness(18) };
            dialog.Content=panel;
            var entries=new List<TextBox>();
            foreach(string text in labels) {
                var input=new TextBox { Padding=new Thickness(7), Margin=new Thickness(0,0,0,9), TextWrapping=TextWrapping.Wrap,
                    AcceptsReturn=text=="Answer", MinHeight=text=="Answer"?85:30, MaxHeight=160,
                    VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
                var label=new Label { Content=text, Target=input, Foreground=Foreground };
                System.Windows.Automation.AutomationProperties.SetLabeledBy(input,label);
                panel.Children.Add(label);
                panel.Children.Add(input);
                entries.Add(input);
            }
            var error=new TextBlock { Foreground=Brushes.Wheat, TextWrapping=TextWrapping.Wrap };
            panel.Children.Add(error);
            var buttons=new WrapPanel { Margin=new Thickness(0,8,0,0) };
            panel.Children.Add(buttons);
            var add=makeButton("Add",delegate {
                if(entries.Where((input,i)=>i>=labels.Length||!labels[i].Contains("(optional")).Any(input=>String.IsNullOrWhiteSpace(input.Text))) { error.Text="Fill in every required field.";return; }
                dialog.DialogResult=true;
            });
            add.IsDefault=true;
            var cancel=makeButton("Cancel",dialog.Close);
            cancel.IsCancel=true;
            buttons.Children.Add(add);
            buttons.Children.Add(cancel);
            dialog.Loaded+=delegate { entries[0].Focus(); };
            return dialog.ShowDialog()==true ? entries.Select(input=>input.Text).ToArray() : null;
        }

        // ---- Authorship and products/reviews (SchemaTools) ----
        string TaskDirectory { get { return keywordSettings==null?null:Path.GetDirectoryName(keywordSettings); } }

        List<SchemaTools.Author> SiteAuthors() {
            var list=new List<SchemaTools.Author>();
            object value;
            if(brief!=null&&brief.TryGetValue("authors",out value)&&value is System.Collections.IEnumerable&&!(value is string))
                foreach(object row in (System.Collections.IEnumerable)value) {
                    var d=row as Dictionary<string,object>;
                    if(d!=null&&Data.Get(d,"name")!="")list.Add(new SchemaTools.Author{name=Data.Get(d,"name"),job_title=Data.Get(d,"job_title"),url=Data.Get(d,"url"),bio=Data.Get(d,"bio")});
                }
            return list;
        }

        void SaveSiteAuthor(SchemaTools.Author author) {
            var list=SiteAuthors().Where(a=>!String.Equals(a.name,author.name,StringComparison.OrdinalIgnoreCase)).ToList();
            list.Insert(0,author);
            brief["authors"]=list.Select(a=>(object)new Dictionary<string,object>{{"name",a.name},{"job_title",a.job_title??""},{"url",a.url??""},{"bio",a.bio??""}}).ToList();
            if(TaskDirectory!=null&&File.Exists(Path.Combine(TaskDirectory,"brief.json"))) {
                var saved=Data.Read(Path.Combine(TaskDirectory,"brief.json"));
                saved["authors"]=brief["authors"];
                Data.Save(Path.Combine(TaskDirectory,"brief.json"),saved);
            }
        }

        void OpenAuthorDialog(Window owner) {
            StackPanel panel;
            var dialog=CreateWidgetDialog("Author & byline",out panel);
            dialog.Owner=owner;
            panel.Children.Add(new TextBlock{Text="Show who wrote this content. Agentic adds a visible byline (\"By name, role\") and the author's details to the page's schema, which helps Google trust and credit the content.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,10)});
            var authors=SiteAuthors();
            var current=SchemaTools.PageAuthor(EditedText());
            var pick=WidgetChoice(panel,"Author",0,authors.Select(a=>a.name).Concat(new[]{"+ New author"}).ToArray());
            var name=WidgetText(panel,"Name *","");
            var role=WidgetText(panel,"Role or expertise (e.g. Mobile games editor, 8 years reviewing apps)","");
            var url=WidgetText(panel,"Profile link (an About page on this site, or a public profile)","");
            var bio=WidgetText(panel,"Short bio (optional)","",true);
            Action fill=delegate {
                var a=pick.SelectedIndex>=0&&pick.SelectedIndex<authors.Count?authors[pick.SelectedIndex]:new SchemaTools.Author();
                name.Text=a.name??"";role.Text=a.job_title??"";url.Text=a.url??"";bio.Text=a.bio??"";
            };
            pick.SelectionChanged+=delegate{fill();};
            if(current!=null){int i=authors.FindIndex(a=>a.name==current.name);if(i<0){authors.Insert(0,current);pick.Items.Insert(0,new ComboBoxItem{Content=current.name});i=0;}pick.SelectedIndex=i;}
            fill();
            bool isPost=IsBlogPost(file.Substring(root.Length+1));
            var scope=WidgetChoice(panel,"Apply to",0,"This page only","All blog posts","All pages and blog posts");
            var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,8)};
            panel.Children.Add(feedback);
            var actions=new WrapPanel();
            actions.Children.Add(makeButton("Add author to "+(isPost?"post":"page"),delegate {
                var author=new SchemaTools.Author{name=name.Text.Trim(),job_title=role.Text.Trim(),url=url.Text.Trim(),bio=bio.Text.Trim()};
                if(author.name=="")throw new InvalidOperationException("Enter the author's name.");
                if(author.url!=""&&!author.url.StartsWith("/")&&!Regex.IsMatch(author.url,@"^https?://",RegexOptions.IgnoreCase))
                    throw new InvalidOperationException("Use a link that starts with https:// or a page on this site such as /about/.");
                SaveSiteAuthor(author);
                if(scope.SelectedIndex==0) {
                    ApplySeoToolEdit(SchemaTools.ApplyAuthor(EditedText(),author,isPost,DateTime.Today));
                    feedback.Text="Author added in the editor. Choose Save changes to keep it.";
                    return;
                }
                bool postsOnly=scope.SelectedIndex==1;
                int count=SaveAcrossPages(root,file,EditedText(),(relative,html)=>{
                    bool post=IsBlogPost(relative);
                    if(postsOnly&&!post)return html;
                    if(!Regex.IsMatch(html,@"<h1\b",RegexOptions.IgnoreCase))return html;
                    return SchemaTools.ApplyAuthor(html,author,post,DateTime.Today);
                });
                LoadFile(file.Substring(root.Length+1));
                feedback.Text="Author added and saved on "+count+" "+(count==1?"page":"pages")+".";
            }));
            actions.Children.Add(makeButton("Close",dialog.Close));
            panel.Children.Add(actions);
            dialog.ShowDialog();
        }

        // Best-effort suggestions for a product/app card from the page itself (never prices except "free", never ratings).
        internal static SchemaTools.Item SuggestItem(string html,string target) {
            var item=new SchemaTools.Item();
            Func<string,string> text=v=>System.Net.WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(v??"","<[^>]+>"," "),@"\s+"," ")).Trim();
            Func<string,string> meta=key=>{ var m=Regex.Match(html,@"<meta\b[^>]*(?:name|property)=[""']"+Regex.Escape(key)+@"[""'][^>]*content=[""']([^""']*)[""']",RegexOptions.IgnoreCase);
                if(!m.Success)m=Regex.Match(html,@"<meta\b[^>]*content=[""']([^""']*)[""'][^>]*(?:name|property)=[""']"+Regex.Escape(key)+@"[""']",RegexOptions.IgnoreCase);
                return m.Success?System.Net.WebUtility.HtmlDecode(m.Groups[1].Value).Trim():""; };
            string h1=text(Regex.Match(html,@"<h1\b[^>]*>([\s\S]*?)</h1\s*>",RegexOptions.IgnoreCase).Groups[1].Value);
            string body=text(Regex.Match(html,@"<main\b[\s\S]*?</main\s*>",RegexOptions.IgnoreCase).Value);
            if(body=="")body=text(html);
            bool app=Regex.IsMatch(h1+" "+body,@"\b(app|apk|download|android|ios|install)\b",RegexOptions.IgnoreCase);
            item.kind=app?"app":"product";
            // Name: the brand words of the heading, e.g. "MagicJili signup guide for the Philippines" -> "MagicJili"
            target=target??"";
            string candidate=target!=""?target:h1;
            candidate=Regex.Replace(candidate,@"\b(guide|review|reviews|signup|sign up|login|register|registration|bonus|bonuses|download|apk|for the philippines|philippines|ph|how to|what is|is|legit|safe|official|\d{4})\b.*$","",RegexOptions.IgnoreCase).Trim(' ','-',':','?','|');
            if(candidate.Length<2)candidate=h1;
            if(app&&!Regex.IsMatch(candidate,@"\bapp\b",RegexOptions.IgnoreCase)&&candidate.Length<40)candidate+=" App";
            item.name=candidate.Length>80?candidate.Substring(0,80):candidate;
            item.brand=Regex.Replace(candidate,@"\s+App$","",RegexOptions.IgnoreCase);
            // A product/app description must describe the item itself, so it is left for the owner (the page description is about the page).
            item.description="";
            string og=meta("og:image");
            string firstImage=Regex.Match(Regex.Match(html,@"<main\b[\s\S]*?</main\s*>",RegexOptions.IgnoreCase).Value,@"<img\b[^>]*src=[""']([^""']+)[""']",RegexOptions.IgnoreCase).Groups[1].Value;
            item.image=og!=""?og:firstImage;
            if(app) {
                bool android=Regex.IsMatch(body,@"\b(android|apk|google play)\b",RegexOptions.IgnoreCase), ios=Regex.IsMatch(body,@"\b(ios|iphone|app store)\b",RegexOptions.IgnoreCase);
                item.os=android&&ios?"Android, iOS":android?"Android":ios?"iOS":"";
                if(Regex.IsMatch(body,@"\bfree (app|download|to download|to play)\b",RegexOptions.IgnoreCase))item.price="0";
            }
            // Link: the first outside button/link that looks like the place to get or join it
            foreach(Match a in Regex.Matches(html,@"<a\b[^>]*href=[""'](https?://[^""']+)[""'][^>]*>([\s\S]*?)</a\s*>",RegexOptions.IgnoreCase)) {
                string label=text(a.Groups[2].Value), href=a.Groups[1].Value;
                if(Regex.IsMatch(href,@"(google\.com/search|facebook\.com/sharer|twitter\.com/intent|pagcor\.ph)",RegexOptions.IgnoreCase))continue;
                if(Regex.IsMatch(label+" "+a.Value,@"(sign ?up|register|join|download|get the app|play now|install|btn|button|cta)",RegexOptions.IgnoreCase)){item.url=System.Net.WebUtility.HtmlDecode(href);break;}
            }
            return item;
        }

        void OpenProductsDialog(Window owner) {
            StackPanel panel;
            var dialog=CreateWidgetDialog("Products, apps & reviews",out panel);
            dialog.Owner=owner;
            dialog.Width=680;
            panel.Children.Add(new TextBlock{Text="Add products you sell or apps you review. Agentic shows each one on the page as a card and adds Product or App schema, so Google can show price and rating snippets.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,6)});
            panel.Children.Add(new TextBlock{Text="Only use real prices and your own honest review. Never copy ratings from elsewhere or invent reviews: Google can penalize fake review markup.",TextWrapping=TextWrapping.Wrap,Foreground=Brushes.Wheat,Margin=new Thickness(0,0,0,10)});
            var items=SchemaTools.PageItems(EditedText());
            var authors=SiteAuthors();
            var current=SchemaTools.PageAuthor(EditedText());
            if(current!=null&&!authors.Any(a=>a.name==current.name))authors.Insert(0,current);
            var pick=WidgetChoice(panel,"Item",0,items.Select(i=>i.name).Concat(new[]{"+ New item"}).ToArray());
            var suggestRow=new WrapPanel{Margin=new Thickness(0,2,0,8)};
            var suggestNote=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=Brushes.Wheat,VerticalAlignment=VerticalAlignment.Center,MaxWidth=420};
            Button suggest=null;
            suggestRow.Children.Add(suggestNote);
            panel.Children.Add(suggestRow);
            var kind=WidgetChoice(panel,"Type",0,"Product (something people can buy)","App (free or paid app)");
            var name=WidgetText(panel,"Name *","");
            var brand=WidgetText(panel,"Brand or maker","");
            var description=WidgetText(panel,"Short description","",true);
            var image=WidgetImage(dialog,panel,"","product");
            var price=WidgetText(panel,"Price (numbers only; 0 = free)","");
            string[] currencies={"PHP","USD","EUR","GBP","AUD","SGD","MYR","IDR","THB","VND","INR"};
            var currency=WidgetChoice(panel,"Currency",0,currencies);
            var availability=WidgetChoice(panel,"Availability (products)",0,"In stock","Out of stock","Pre-order");
            var os=new ComboBox{IsEditable=true,Margin=new Thickness(0,0,0,6)};
            foreach(string option in new[]{"Android","iOS","Android, iOS","Windows","Web browser","Android, iOS, Web browser"})os.Items.Add(option);
            AddWidgetLabel(panel,"Works on (apps): pick or type",os);
            panel.Children.Add(os);
            var link=WidgetText(panel,"Product or app link (where people can buy or download it)","");
            string[] ratings={"No rating","5","4.5","4","3.5","3","2.5","2","1.5","1"};
            var rating=WidgetChoice(panel,"Your rating (out of 5)",0,ratings);
            var review=WidgetText(panel,"Your review (required with a rating; shown on the page)","",true);
            var pros=WidgetText(panel,"Pros (one per line)","",true);
            var cons=WidgetText(panel,"Cons (one per line)","",true);
            var reviewer=WidgetChoice(panel,"Reviewed by",0,authors.Count==0?new[]{"(add an author first with Author & byline)"}:authors.Select(a=>a.name).ToArray());
            var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,8)};
            Action fill=delegate {
                var i=pick.SelectedIndex>=0&&pick.SelectedIndex<items.Count?items[pick.SelectedIndex]:new SchemaTools.Item{kind="product",currency=BriefValue("target_country").ToLowerInvariant().Contains("philippines")||BriefValue("target_country")==""?"PHP":"USD"};
                kind.SelectedIndex=i.kind=="app"?1:0;name.Text=i.name??"";brand.Text=i.brand??"";description.Text=i.description??"";image.Text=i.image??"";
                price.Text=i.price??"";currency.SelectedIndex=Math.Max(0,Array.IndexOf(currencies,i.currency??"PHP"));
                availability.SelectedIndex=i.availability=="OutOfStock"?1:i.availability=="PreOrder"?2:0;os.Text=i.os??"";link.Text=i.url??"";
                rating.SelectedIndex=Math.Max(0,Array.IndexOf(ratings,String.IsNullOrWhiteSpace(i.rating)?"No rating":i.rating));
                review.Text=i.review??"";pros.Text=i.pros??"";cons.Text=i.cons??"";
            };
            Func<SchemaTools.Item> read=delegate {
                return new SchemaTools.Item{kind=kind.SelectedIndex==1?"app":"product",name=name.Text.Trim(),brand=brand.Text.Trim(),description=description.Text.Trim(),
                    image=image.Text.Trim(),price=price.Text.Trim(),currency=currencies[Math.Max(0,currency.SelectedIndex)],
                    availability=new[]{"InStock","OutOfStock","PreOrder"}[Math.Max(0,availability.SelectedIndex)],os=os.Text.Trim(),url=link.Text.Trim(),
                    rating=rating.SelectedIndex<=0?"":ratings[rating.SelectedIndex],review=review.Text.Trim(),pros=pros.Text.Trim(),cons=cons.Text.Trim()};
            };
            Action refreshPick=delegate {
                pick.Items.Clear();
                foreach(var i in items)pick.Items.Add(new ComboBoxItem{Content=i.name});
                pick.Items.Add(new ComboBoxItem{Content="+ New item"});
            };
            // Auto-suggest from the page being edited; fills only empty fields and never the rating or review.
            Action<bool> applySuggestion=delegate(bool announce) {
                var g=SuggestItem(EditedText(),Data.Get(ReadKeywordTargets(),"primary"));
                int filled=0;
                Action<TextBox,string> put=(box,value)=>{ if(String.IsNullOrWhiteSpace(box.Text)&&!String.IsNullOrWhiteSpace(value)){box.Text=value;filled++;} };
                if(String.IsNullOrWhiteSpace(name.Text)&&g.kind=="app"){kind.SelectedIndex=1;}
                put(name,g.name);put(brand,g.brand);put(description,g.description);put(image,g.image);put(link,g.url);
                if(String.IsNullOrWhiteSpace(os.Text)&&!String.IsNullOrWhiteSpace(g.os)){os.Text=g.os;filled++;}
                if(String.IsNullOrWhiteSpace(price.Text)&&g.price=="0"){price.Text="0";filled++;}
                if(announce||filled>0)suggestNote.Text=filled>0?"✨ Filled "+filled+" field"+(filled==1?"":"s")+" from this page. Check them, then add your own rating and review.":"Nothing new to suggest from this page. Type the details yourself.";
            };
            suggest=makeButton("✨ Suggest from this page",delegate{applySuggestion(true);});
            suggest.Margin=new Thickness(0,0,10,4);
            suggestRow.Children.Insert(0,suggest);
            pick.SelectionChanged+=delegate{if(pick.SelectedIndex>=0){fill();if(pick.SelectedIndex>=items.Count)applySuggestion(false);}};
            fill();
            if(items.Count==0)applySuggestion(false);
            panel.Children.Add(feedback);
            var actions=new WrapPanel();
            Action<string> apply=delegate(string message) {
                SchemaTools.Author who=authors.Count==0||reviewer.SelectedIndex<0||reviewer.SelectedIndex>=authors.Count?null:authors[reviewer.SelectedIndex];
                ApplySeoToolEdit(SchemaTools.ApplyItems(EditedText(),items,who,IsBlogPost(file.Substring(root.Length+1))));
                feedback.Text=message+" Choose Save changes in the editor to keep it.";
            };
            actions.Children.Add(makeButton("Save item to page",delegate {
                var item=read();
                SchemaTools.Validate(item);
                int index=pick.SelectedIndex>=0&&pick.SelectedIndex<items.Count?pick.SelectedIndex:-1;
                var backup=new List<SchemaTools.Item>(items);
                if(index>=0)items[index]=item;else items.Add(item);
                try { apply("\""+item.name+"\" is on the page."); }
                catch { items.Clear(); items.AddRange(backup); throw; }
                refreshPick(); pick.SelectedIndex=items.IndexOf(item);
            }));
            actions.Children.Add(makeButton("Remove item",delegate {
                int index=pick.SelectedIndex;
                if(index<0||index>=items.Count)return;
                string removed=items[index].name;
                items.RemoveAt(index);
                apply("\""+removed+"\" removed.");
                refreshPick(); pick.SelectedIndex=items.Count;
            }));
            actions.Children.Add(makeButton("Close",dialog.Close));
            panel.Children.Add(actions);
            dialog.ShowDialog();
        }

        // AI-drafted FAQs from the page's own content: review, untick, then add (with FAQ schema if chosen).
        void OpenFaqGenerator(Window owner,CheckBox schema,TextBlock seoFeedback) {
            if(contentMode=="provided") { seoFeedback.Text="This task uses only your supplied copy, so AI FAQs are turned off.";return; }
            string relative=file.Substring(root.Length+1);
            string page=EditedText();
            string content=IsBlogPost(relative)?SitePageField.PostText(page):SitePageField.MainCopy(page);
            if(SitePageField.WordCount(content)<80) { seoFeedback.Text="This page has too little text to write FAQs from. Add content first.";return; }
            var existing=Regex.Matches(page,@"<details><summary>([^<]*)</summary>").Cast<Match>().Select(m=>System.Net.WebUtility.HtmlDecode(m.Groups[1].Value)).ToList();
            StackPanel panel;
            var dialog=CreateWidgetDialog("Generate FAQs",out panel);
            dialog.Owner=owner; dialog.Width=720;
            panel.Children.Add(new TextBlock{Text="✨ Generate FAQs from this page",FontSize=20,Foreground=Brushes.Wheat,Margin=new Thickness(0,0,0,6)});
            panel.Children.Add(new TextBlock{Text="The AI reads this page and writes questions real visitors ask, answered only with what the page says. Untick any you don't want, then add them."+(existing.Count>0?" This page already has "+existing.Count+" FAQ(s); new ones won't repeat them.":""),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)});
            var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,8)};
            var modelPicker=new HomepageModelPicker(makeButton,Foreground,message=>feedback.Text=message);
            panel.Children.Add(modelPicker);
            var count=WidgetChoice(panel,"How many FAQs",0,"10","12","15");
            var includeSchema=new CheckBox{Content="Add FAQ schema too (recommended)",IsChecked=true,Foreground=Foreground,Margin=new Thickness(0,4,0,6)};
            panel.Children.Add(includeSchema);
            var list=new StackPanel{Margin=new Thickness(0,6,0,0)};
            var boxes=new List<Tuple<CheckBox,string,string>>();
            Button generate=null, add=null;
            generate=makeButton("Generate FAQs",async delegate {
                generate.IsEnabled=false; add.IsEnabled=false; list.Children.Clear(); boxes.Clear();
                feedback.Text="Writing FAQs from your page… this can take a minute.";
                try {
                    string model=modelPicker.Save();
                    var serializer=new JavaScriptSerializer{MaxJsonLength=8000000};
                    string input=serializer.Serialize(new { site=siteName.Substring(0,Math.Min(siteName.Length,300)), content=content.Substring(0,Math.Min(content.Length,30000)),
                        language=BriefValue("language"), count=Int32.Parse(((ComboBoxItem)count.SelectedItem).Content.ToString()), model, provider=modelPicker.Provider, apiKey=modelPicker.ApiKey,
                        existing=existing.Take(40).ToArray() });
                    var info=new ProcessStartInfo("node.exe",Data.Quote(Path.Combine(Data.Root,"scripts","desktop-worker.mjs"))+" draft-faq") {
                        WorkingDirectory=Data.Root, UseShellExecute=false, CreateNoWindow=true, RedirectStandardInput=true, RedirectStandardOutput=true,
                        RedirectStandardError=true, StandardOutputEncoding=Encoding.UTF8, StandardErrorEncoding=Encoding.UTF8 };
                    string output;
                    using(var worker=Process.Start(info)) {
                        var read=worker.StandardOutput.ReadToEndAsync(); var errors=worker.StandardError.ReadToEndAsync();
                        byte[] bytes=Encoding.UTF8.GetBytes(input);
                        await worker.StandardInput.BaseStream.WriteAsync(bytes,0,bytes.Length);
                        worker.StandardInput.Close();
                        await Task.WhenAll(read,errors);
                        await Task.Run(delegate { worker.WaitForExit(); });
                        output=read.Result.Trim();
                    }
                    if(output=="")throw new InvalidOperationException("The FAQ writer could not start. Check Node.js and your AI connection.");
                    var result=serializer.Deserialize<Dictionary<string,object>>(output.Split('\n').Last());
                    if(!result.ContainsKey("faqs"))throw new InvalidOperationException(Data.Get(result,"message")==""?"No FAQs came back. Try again.":Data.Get(result,"message"));
                    foreach(var row in ((System.Collections.IEnumerable)result["faqs"]).Cast<object>().OfType<Dictionary<string,object>>()) {
                        string q=Data.Get(row,"question"), a=Data.Get(row,"answer");
                        var box=new CheckBox{IsChecked=true,Foreground=Foreground,Margin=new Thickness(0,0,0,10),
                            Content=new TextBlock{TextWrapping=TextWrapping.Wrap,MaxWidth=620,Inlines={
                                new System.Windows.Documents.Run(q){FontWeight=FontWeights.SemiBold},new System.Windows.Documents.LineBreak(),
                                new System.Windows.Documents.Run(a){Foreground=Brushes.Gainsboro}}}};
                        boxes.Add(Tuple.Create(box,q,a)); list.Children.Add(box);
                    }
                    feedback.Text=boxes.Count+" FAQs ready. Read them, untick any that are wrong, then select Add selected FAQs to page.";
                    add.IsEnabled=boxes.Count>0;
                } catch(Exception error) { feedback.Text=error.Message; }
                finally { generate.IsEnabled=true; }
            });
            add=makeButton("Add selected FAQs to page",delegate {
                var chosen=boxes.Where(b=>b.Item1.IsChecked==true).ToList();
                if(chosen.Count==0){feedback.Text="Tick at least one FAQ.";return;}
                string html=EditedText();
                foreach(var item in chosen)html=SitePageField.AddFaq(html,item.Item2,item.Item3,includeSchema.IsChecked==true);
                if(String.Equals(file,Path.Combine(root,"index.html"),StringComparison.OrdinalIgnoreCase)&&SitePageField.WordCount(SitePageField.MainCopy(html))>5000)
                    throw new InvalidOperationException("These FAQs would put the homepage over 5,000 words. Untick a few and try again.");
                ApplySeoToolEdit(html);
                schema.IsChecked=includeSchema.IsChecked;
                seoFeedback.Text=chosen.Count+" FAQs added"+(includeSchema.IsChecked==true?" with FAQ schema":"")+". Choose Save changes in the editor to keep them.";
                dialog.DialogResult=true;
            });
            add.IsEnabled=false;
            var actions=new WrapPanel{Margin=new Thickness(0,4,0,0)};
            foreach(var b in new[]{generate,add,makeButton("Close",dialog.Close)}){b.Margin=new Thickness(0,0,8,6);actions.Children.Add(b);}
            panel.Children.Add(actions);
            panel.Children.Add(feedback);
            panel.Children.Add(list);
            dialog.ShowDialog();
        }

        void RefreshPageList() {
            PageLabelConverter.PageHeadings.Clear();
            foreach (string page in files.Where(IsEditorPage)) {
                try {
                    var h1 = Regex.Match(File.ReadAllText(Path.Combine(root, page)), @"<h1\b[^>]*>([\s\S]*?)</h1\s*>", RegexOptions.IgnoreCase);
                    if (h1.Success) PageLabelConverter.PageHeadings[page] = System.Net.WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(h1.Groups[1].Value, "<[^>]+>", " "), @"\s+", " ")).Trim();
                } catch (IOException) { }
            }
            var labels = new PageLabelConverter();
            changing = true;
            pages.ItemsSource = files.Where(IsEditorPage).OrderBy(PageLabelConverter.Order)
                .ThenBy(page => (string)labels.Convert(page, null, null, null), StringComparer.CurrentCultureIgnoreCase).ToList();
            if (file != null) pages.SelectedItem = file.Substring(root.Length + 1);
            changing = false;
        }

        // Delete the selected page or post: back it up outside the website, remove links to it and its sitemap entry.
        void DeletePage() {
            if (file == null || !IsPage(file)) { status.Text = "Choose the page or post to delete first."; return; }
            string relative = file.Substring(root.Length + 1);
            if (String.Equals(relative, "index.html", StringComparison.OrdinalIgnoreCase)) { status.Text = "The homepage can't be deleted. You can change its content instead."; return; }
            string route = "/" + relative.Replace('\\', '/');
            route = Regex.Replace(route, @"index\.html?$", "", RegexOptions.IgnoreCase);
            if (!route.EndsWith("/")) route = Regex.Replace(route, @"\.html?$", "", RegexOptions.IgnoreCase);
            string name = (string)new PageLabelConverter().Convert(relative, null, null, null);
            if (Popup.Show(this, "Delete \"" + name + "\" (" + route + ")?\n\nIt is removed from your website, and links to it on other pages are removed too, so nothing points to a missing page. A backup is kept on this computer (not published).\n\nPublish your website afterwards to remove it from the live site.",
                "Delete page", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            // Back up outside the website folder so it is never published.
            string backupRoot = Path.Combine(root.TrimEnd(Path.DirectorySeparatorChar) + "-backups", "deleted-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            string backup = Path.Combine(backupRoot, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(backup));
            File.Copy(file, backup, true);
            string deleted = file;
            int cleaned = SaveAcrossPages(root, deleted, File.ReadAllText(deleted), (rel, html) =>
                String.Equals(Path.Combine(root, rel), deleted, StringComparison.OrdinalIgnoreCase) ? html : SitePageField.RemoveLinksTo(html, route));
            File.Delete(deleted);
            string folder = Path.GetDirectoryName(deleted);
            if (!String.Equals(folder, root, StringComparison.OrdinalIgnoreCase) && Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
            string sitemap = Path.Combine(root, "sitemap.xml");
            if (File.Exists(sitemap)) {
                string xml = File.ReadAllText(sitemap);
                string trimmed = Regex.Replace(xml, @"\s*<url>\s*<loc>\s*(?:https?://[^<]*?)?" + Regex.Escape(route.TrimEnd('/')) + @"/?\s*</loc>[\s\S]*?</url>", "", RegexOptions.IgnoreCase);
                if (trimmed != xml) File.WriteAllText(sitemap, trimmed);
            }
            files.Remove(relative);
            file = null;
            LoadFile("index.html");
            RefreshPageList();
            status.Text = "Deleted \"" + name + "\"" + (cleaned > 0 ? " and removed links to it on " + cleaned + " page" + (cleaned == 1 ? "" : "s") : "") + ". Backup: " + backupRoot + ". Publish your website to remove it from the live site.";
        }

        internal static string Slug(string title) {
            string s = Regex.Replace((title ?? "").ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD), @"\p{Mn}", "");
            s = Regex.Replace(s, @"[^a-z0-9]+", "-").Trim('-');
            return s.Length > 60 ? s.Substring(0, 60).Trim('-') : s;
        }

        // New page in the site's own design: copy of an existing page's layout with fresh title, heading and text.
        void AddPage() {
            if (!ConfirmPending()) return;
            StackPanel panel;
            var dialog = CreateWidgetDialog("Add a page", out panel);
            panel.Children.Add(new TextBlock { Text = "Add a page", FontSize = 20, Foreground = Brushes.Wheat, Margin = new Thickness(0, 0, 0, 6) });
            panel.Children.Add(new TextBlock { Text = "You get a blank page in your website's design (header, menu, footer and styles) with just its title. Then add what you want: paragraphs, headings, images and buttons. On your next live publish it is added to the sitemap and gets schema automatically.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
            var title = WidgetText(panel, "Page title * (e.g. About us, Contact, How to sign up)", "");
            var address = WidgetText(panel, "Web address (filled in for you)", "");
            var description = WidgetText(panel, "Search description (optional: the text Google shows under the title)", "", true);
            var templates = files.Where(IsEditorPage).OrderBy(PageLabelConverter.Order).ToList();
            var labels = new PageLabelConverter();
            int preferred = Math.Max(0, templates.FindIndex(p => String.Equals(p, "index.html", StringComparison.OrdinalIgnoreCase)));
            var design = WidgetChoice(panel, "Copy the design from", preferred, templates.Select(p => (string)labels.Convert(p, null, null, null)).ToArray());
            var menu = new CheckBox { Content = "Add it to the top menu on every page", IsChecked = true, Foreground = Foreground, Margin = new Thickness(0, 6, 0, 6) };
            panel.Children.Add(menu);
            var feedback = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 6) };
            panel.Children.Add(feedback);
            bool addressTouched = false;
            address.TextChanged += delegate { if (address.IsKeyboardFocusWithin) addressTouched = true; };
            title.TextChanged += delegate { if (!addressTouched) address.Text = "/" + Slug(title.Text) + "/"; };
            var actions = new WrapPanel();
            actions.Children.Add(makeButton("Create page", delegate {
                string name = title.Text.Trim();
                string slug = address.Text.Trim().Trim('/').ToLowerInvariant();
                if (name == "") { feedback.Text = "Enter a page title."; title.Focus(); return; }
                if (!Regex.IsMatch(slug, @"^[a-z0-9]+(?:-[a-z0-9]+)*(?:/[a-z0-9]+(?:-[a-z0-9]+)*)*$")) { feedback.Text = "Use a simple web address with letters, numbers and dashes, e.g. /about-us/."; address.Focus(); return; }
                if (slug == "blog" || slug == "assets" || slug == "manual-assets") { feedback.Text = "That address is already used by the website. Choose another one."; return; }
                string relative = Path.Combine(slug.Replace('/', Path.DirectorySeparatorChar), "index.html");
                string target = Path.Combine(root, relative);
                if (File.Exists(target) || File.Exists(Path.Combine(root, slug.Replace('/', Path.DirectorySeparatorChar) + ".html"))) { feedback.Text = "A page with this address already exists."; return; }
                string template = File.ReadAllText(Path.Combine(root, templates[Math.Max(0, design.SelectedIndex)]));
                string html = SitePageField.NewPageFrom(template, name, "/" + slug + "/", description.Text.Trim());
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.WriteAllText(target, html, new UTF8Encoding(false));
                files.Add(relative);
                int menus = 0;
                if (menu.IsChecked == true)
                    menus = SaveAcrossPages(root, file, EditedText(), (rel, page) => page.Contains("href=\"/" + slug + "/\"") ? page : SitePageField.AddMenuLink(page, name, "/" + slug + "/"));
                RefreshPageList();
                LoadFile(relative);
                RefreshPageList();
                status.Text = "Page created: /" + slug + "/" + (menus > 0 ? " and added to the menu on " + menus + " pages" : "") + ". Use Add to page to add paragraphs, headings, images or buttons, then Save changes and publish.";
                dialog.DialogResult = true;
            }));
            actions.Children.Add(makeButton("Cancel", dialog.Close));
            panel.Children.Add(actions);
            dialog.ShowDialog();
        }

        // 21+ / responsible-gambling line and an AI-assisted content disclosure in the footer of every page.
        // Widget gallery: ready-made widgets filled in with a form; custom code stays available for experts.
        void OpenWidgetGallery() {
            if(file==null||!IsPage(file)) { status.Text="Choose a website page first.";return; }
            StackPanel panel;
            var dialog=CreateWidgetDialog("Add a widget",out panel);
            dialog.Width=700;
            panel.Children.Add(new TextBlock{Text="Add a widget",FontSize=20,Foreground=Brushes.Wheat,Margin=new Thickness(0,0,0,4)});
            panel.Children.Add(new TextBlock{Text="Pick one, fill in the short form, and Agentic adds it to your page. No code needed.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,10)});
            string html=EditedText();
            var items=new[]{
                new[]{"popup","🪟  Popup","A message box with a title, text, image and button. Shows after a few seconds, once per visitor, and is easy to close."},
                new[]{"bar","📣  Announcement bar","A slim bar across the top of the page with a short message and link."},
                new[]{"floating","🔘  Floating button","A button that stays in the corner while visitors scroll, e.g. Sign up, Messenger or Telegram."},
                new[]{"infobox","💡  Info box","A highlighted tip, note or warning inside the page content."},
                new[]{"video","▶  Video","A YouTube video inside the page content."},
                new[]{"custom","</>  Custom code","Paste widget code from a trusted source (for experts)."}};
            var list=new WrapPanel();
            foreach(var item in items) {
                string kind=item[0];
                bool exists=kind!="custom"&&Widgets.SiteWide(kind)&&(Widgets.Read(html,kind)!=null);
                var card=new StackPanel{Width=300};
                card.Children.Add(new TextBlock{Text=item[1]+(exists?"   ✔ on this page":""),FontSize=15,FontWeight=FontWeights.SemiBold,Foreground=Brushes.WhiteSmoke});
                card.Children.Add(new TextBlock{Text=item[2],TextWrapping=TextWrapping.Wrap,Foreground=Brushes.Gainsboro,Margin=new Thickness(0,3,0,0)});
                var choose=makeButton("",delegate{ dialog.Close(); if(kind=="custom"){ if(!advanced){modes.SelectedIndex=2;} InsertWidget(); } else OpenWidgetForm(kind); });
                choose.Content=card; choose.HorizontalContentAlignment=HorizontalAlignment.Left; choose.Padding=new Thickness(12,10,12,10); choose.Margin=new Thickness(0,0,8,8);
                list.Children.Add(choose);
            }
            panel.Children.Add(list);
            panel.Children.Add(makeButton("Close",dialog.Close));
            dialog.ShowDialog();
        }

        void OpenWidgetForm(string kind) {
            var existing=Widgets.SiteWide(kind)?Widgets.Read(EditedText(),kind):null;
            Func<string,string,string> value=(key,fallback)=>{string v;return existing!=null&&existing.TryGetValue(key,out v)?v:fallback;};
            StackPanel panel;
            string[] titles={"popup","Popup","bar","Announcement bar","floating","Floating button","infobox","Info box","video","Video"};
            string title=titles[Array.IndexOf(titles,kind)+1];
            var dialog=CreateWidgetDialog(title,out panel);
            panel.Children.Add(new TextBlock{Text=title,FontSize=20,Foreground=Brushes.Wheat,Margin=new Thickness(0,0,0,8)});
            var fields=new Dictionary<string,Func<string>>();
            var colorNames=Widgets.Colors.Keys.ToArray();
            Action<string,string,string,bool> text=(key,label,fallback,multi)=>{var box=WidgetText(panel,label,value(key,fallback),multi);fields[key]=()=>box.Text;};
            Action<string,string,string[],string> choice=(key,label,options,fallback)=>{var box=WidgetChoice(panel,label,Math.Max(0,Array.IndexOf(options,value(key,fallback))),options);fields[key]=()=>options[Math.Max(0,box.SelectedIndex)];};
            if(kind=="popup") {
                panel.Children.Add(new TextBlock{Text="Tip: keep popups short and easy to close. Google may rank pages lower when a popup covers the content right away on phones, so a delay of 8 seconds or more is safest.",TextWrapping=TextWrapping.Wrap,Foreground=Brushes.Gainsboro,Margin=new Thickness(0,0,0,8)});
                text("title","Title *","",false); text("text","Message *","",true);
                var image=WidgetImage(dialog,panel,value("image",""),"popup"); fields["image"]=()=>image.Text;
                text("alt","Image description (if you added an image)","",false);
                text("button","Button text (optional)","",false); text("link","Button link (e.g. https://… or /sign-up/)","",false);
                choice("delay","Show after (seconds)",new[]{"3","5","8","15","30"},"8");
                var once=WidgetChoice(panel,"How often",value("once","1")=="1"?0:1,"Once per visitor","Every visit"); fields["once"]=()=>once.SelectedIndex==0?"1":"0";
                choice("color","Button color",colorNames,"Red");
            } else if(kind=="bar") {
                text("text","Message *","",false); text("button","Link text (optional)","",false); text("link","Link (e.g. /blog/)","",false);
                choice("color","Bar color",colorNames,"Red");
            } else if(kind=="floating") {
                text("button","Button text * (e.g. Sign up, Chat on Messenger)","",false); text("link","Link * (e.g. https://m.me/yourpage or /sign-up/)","",false);
                choice("side","Corner",new[]{"right","left"},"right"); choice("color","Color",colorNames,"Red");
            } else if(kind=="infobox") {
                choice("style","Type",new[]{"Tip","Note","Warning"},"Tip"); text("title","Title (optional)","",false); text("text","Text *","",true);
            } else if(kind=="video") {
                text("url","YouTube link *","",false); text("title","Video title (for visitors and Google)","",false);
            }
            ComboBox where=null;
            if(Widgets.SiteWide(kind)) where=WidgetChoice(panel,"Show on",existing!=null?0:1,"This page only","All pages");
            var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,8)};
            panel.Children.Add(feedback);
            var actions=new WrapPanel();
            actions.Children.Add(makeButton(existing!=null?"Update widget":"Add widget",delegate {
                var data=fields.ToDictionary(p=>p.Key,p=>(p.Value()??"").Trim());
                Widgets.Build(kind,data); // validates the form before anything changes
                if(where!=null&&where.SelectedIndex==1) {
                    int count=SaveAcrossPages(root,file,EditedText(),(rel,h)=>Widgets.Apply(h,kind,data));
                    LoadFile(file.Substring(root.Length+1));
                    status.Text=title+" saved on "+count+" "+(count==1?"page":"pages")+". Preview it, then publish your website.";
                } else {
                    ApplySectionEdit(Widgets.Apply(EditedText(),kind,data),null);
                    status.Text=title+" added to this page. Select Save changes to keep it, then Preview in browser to see it.";
                }
                dialog.DialogResult=true;
            }));
            if(existing!=null) actions.Children.Add(makeButton("Remove from all pages",delegate {
                int count=SaveAcrossPages(root,file,EditedText(),(rel,h)=>Widgets.Remove(h,kind));
                LoadFile(file.Substring(root.Length+1));
                status.Text=title+" removed from "+count+" pages.";
                dialog.DialogResult=true;
            }));
            actions.Children.Add(makeButton("Cancel",dialog.Close));
            panel.Children.Add(actions);
            dialog.ShowDialog();
        }

        // A button in the navigation menu and/or the site header, saved on every page.
        void OpenSiteButtons() {
            if(file==null||!IsPage(file)) { status.Text="Choose a website page first.";return; }
            StackPanel panel;
            var dialog=CreateWidgetDialog("Menu & header buttons · all pages",out panel);
            panel.Children.Add(new TextBlock{Text="Menu & header buttons",FontSize=20,Foreground=Brushes.Wheat,Margin=new Thickness(0,0,0,6)});
            panel.Children.Add(new TextBlock{Text="Add a button such as \"Sign up\" or \"Contact us\". It is saved on every page. You can have one in the navigation menu and one in the header.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,10)});
            var place=WidgetChoice(panel,"Where to show it",0,"Navigation menu (after the menu links)","Header (right side, always visible on phones too)");
            var text=WidgetText(panel,"Button text","");
            var link=WidgetText(panel,"Where it goes (a page like /contact/ or a full https:// address)","");
            var style=WidgetChoice(panel,"Style",0,"Filled","Outline");
            var color=WidgetText(panel,"Button color (hex)","#F3C34B");
            var swatches=new WrapPanel{Margin=new Thickness(0,0,0,8)};
            foreach(var option in new[]{new[]{"Gold","#F3C34B"},new[]{"Green","#1F9D55"},new[]{"Blue","#1D5FD1"},new[]{"Red","#C0262D"},new[]{"Dark","#101217"},new[]{"White","#FFFFFF"}}) {
                string hex=option[1];
                var swatch=makeButton(option[0],delegate { color.Text=hex; });
                swatch.Background=(Brush)new BrushConverter().ConvertFromString(hex);
                swatch.Foreground=(Brush)new BrushConverter().ConvertFromString(SitePageField.MenuInk(hex));
                swatch.Margin=new Thickness(0,0,6,4);
                swatches.Children.Add(swatch);
            }
            panel.Children.Add(swatches);
            var newTab=new CheckBox{Content="Open in a new tab",Foreground=Foreground,Margin=new Thickness(0,2,0,4)};
            var sponsored=new CheckBox{Content="Affiliate or sponsored link (adds rel=\"sponsored nofollow\")",Foreground=Foreground,Margin=new Thickness(0,0,0,8)};
            panel.Children.Add(newTab);panel.Children.Add(sponsored);
            panel.Children.Add(new TextBlock{Text="Preview",FontWeight=FontWeights.SemiBold,Foreground=Brushes.Wheat});
            var sampleText=new TextBlock{FontWeight=FontWeights.Bold,FontSize=14};
            var sample=new Border{Child=sampleText,CornerRadius=new CornerRadius(18),Padding=new Thickness(18,7,18,8),BorderThickness=new Thickness(2),HorizontalAlignment=HorizontalAlignment.Left};
            var stage=new Border{Child=sample,Background=new SolidColorBrush(Color.FromRgb(16,18,23)),Padding=new Thickness(14),CornerRadius=new CornerRadius(5),Margin=new Thickness(0,4,0,8)};
            panel.Children.Add(stage);
            var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=Brushes.Wheat,Margin=new Thickness(0,0,0,8)};
            panel.Children.Add(feedback);
            var actions=new WrapPanel();
            panel.Children.Add(actions);
            Func<string> key=()=>place.SelectedIndex==1?"header":"menu";
            Func<SiteButton> value=()=>new SiteButton{text=text.Text.Trim(),link=link.Text.Trim(),color=color.Text.Trim(),outline=style.SelectedIndex==1,newTab=newTab.IsChecked==true,sponsored=sponsored.IsChecked==true};
            Button remove=null;
            Action preview=delegate {
                string hex=SitePageField.IsMenuColor(color.Text.Trim())?color.Text.Trim():"#F3C34B";
                var brush=(Brush)new BrushConverter().ConvertFromString(hex);
                sampleText.Text=text.Text.Trim()==""?"Button text":text.Text.Trim();
                sample.BorderBrush=brush;
                sample.Background=style.SelectedIndex==1?Brushes.Transparent:brush;
                sampleText.Foreground=style.SelectedIndex==1?brush:(Brush)new BrushConverter().ConvertFromString(SitePageField.MenuInk(hex));
            };
            Action load=delegate {
                var existing=SitePageField.ReadSiteButton(EditedText(),key());
                text.Text=existing!=null?existing.text:(key()=="header"?"Sign up":"Contact us");
                link.Text=existing!=null?existing.link:"";
                color.Text=existing!=null&&SitePageField.IsMenuColor(existing.color)?existing.color:"#F3C34B";
                style.SelectedIndex=existing!=null&&existing.outline?1:0;
                newTab.IsChecked=existing!=null&&existing.newTab;
                sponsored.IsChecked=existing!=null&&existing.sponsored;
                if(remove!=null)remove.IsEnabled=existing!=null;
                feedback.Text=existing!=null?"This page already has a "+(key()=="header"?"header":"menu")+" button. Change it or remove it.":"";
                preview();
            };
            text.TextChanged+=delegate { preview(); };
            color.TextChanged+=delegate { preview(); };
            style.SelectionChanged+=delegate { preview(); };
            place.SelectionChanged+=delegate { load(); };
            actions.Children.Add(makeButton("Save on all pages",delegate {
                var button=value();
                try { SitePageField.SiteButtonMarkup(button,key()); }
                catch(InvalidOperationException error) { feedback.Text=error.Message; return; }
                if(!SitePageField.IsMenuColor(button.color)) { feedback.Text="Enter a color such as #F3C34B, or pick one above."; return; }
                string where=key();
                int count=SaveAcrossPages(root,file,EditedText(),(rel,html)=>{
                    if(!IsEditorPage(rel)||!Regex.IsMatch(html,@"<body\b",RegexOptions.IgnoreCase))return html;
                    try { return SitePageField.SetSiteButton(html,where,button); } catch(InvalidOperationException) { return html; }
                });
                LoadFile(file.Substring(root.Length+1));
                status.Text=(where=="header"?"Header":"Menu")+" button saved on "+count+" "+(count==1?"page":"pages")+". Publish your website to show it live.";
                dialog.DialogResult=true;
            }));
            remove=makeButton("Remove from all pages",delegate {
                string where=key();
                int count=SaveAcrossPages(root,file,EditedText(),(rel,html)=>SitePageField.SetSiteButton(html,where,null));
                LoadFile(file.Substring(root.Length+1));
                status.Text=(where=="header"?"Header":"Menu")+" button removed from "+count+" pages.";
                dialog.DialogResult=true;
            });
            actions.Children.Add(remove);
            actions.Children.Add(makeButton("Cancel",dialog.Close));
            foreach(Button action in actions.Children)action.Margin=new Thickness(0,0,6,0);
            load();
            dialog.ShowDialog();
        }

        void OpenFooterNotices() {
            if(file==null||!IsPage(file)) { status.Text="Choose a website page first.";return; }
            var existing=SitePageField.ReadFooterNotice(EditedText());
            StackPanel panel;
            var dialog=CreateWidgetDialog("Footer notices · all pages",out panel);
            panel.Children.Add(new TextBlock{Text="Footer notices",FontSize=20,Foreground=Brushes.Wheat,Margin=new Thickness(0,0,0,6)});
            panel.Children.Add(new TextBlock{Text="Shown at the top of the footer on every page. Leave a part empty to hide it. Make sure every statement is true for your website.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,10)});
            panel.Children.Add(new TextBlock{Text="Age and responsible gambling",FontWeight=FontWeights.SemiBold,Foreground=Brushes.Wheat});
            var badge=WidgetText(panel,"Age badge (e.g. 21+ or 18+)",existing!=null?existing.badge:"21+");
            var notice=WidgetText(panel,"Notice",existing!=null?existing.notice:"You must be 21 or older. Please gamble responsibly.");
            panel.Children.Add(new TextBlock{Text="Content disclosure",FontWeight=FontWeights.SemiBold,Foreground=Brushes.Wheat,Margin=new Thickness(0,8,0,0)});
            var heading=WidgetText(panel,"Heading",existing!=null?existing.heading:"AI-Assisted Content Disclosure");
            var text=WidgetText(panel,"Text",existing!=null?existing.text:"Some content on this website may be created with the assistance of artificial intelligence (AI) to support research, drafting, formatting, and content organization. Every AI-assisted article is carefully reviewed, edited, and fact-checked before publication to help improve accuracy, clarity, and readability. AI is used as a writing and research aid, while the final content is reviewed to ensure it meets the quality standards of this website.",true);
            text.MaxHeight=160;
            var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,8)};
            panel.Children.Add(feedback);
            var actions=new WrapPanel();
            actions.Children.Add(makeButton("Save on all pages",delegate {
                var value=new FooterNotice{badge=badge.Text.Trim(),notice=notice.Text.Trim(),heading=heading.Text.Trim(),text=text.Text.Trim()};
                if(value.notice==""&&value.text==""){feedback.Text="Fill in the notice or the disclosure text (or use Remove from all pages).";return;}
                int count=SaveAcrossPages(root,file,EditedText(),(rel,html)=>IsEditorPage(rel)&&Regex.IsMatch(html,@"<body\b",RegexOptions.IgnoreCase)?SitePageField.SetFooterNotice(html,value):html);
                LoadFile(file.Substring(root.Length+1));
                status.Text="Footer notices saved on "+count+" "+(count==1?"page":"pages")+". Publish your website to show them live.";
                dialog.DialogResult=true;
            }));
            if(existing!=null)actions.Children.Add(makeButton("Remove from all pages",delegate {
                int count=SaveAcrossPages(root,file,EditedText(),(rel,html)=>SitePageField.SetFooterNotice(html,null));
                LoadFile(file.Substring(root.Length+1));
                status.Text="Footer notices removed from "+count+" pages.";
                dialog.DialogResult=true;
            }));
            actions.Children.Add(makeButton("Cancel",dialog.Close));
            panel.Children.Add(actions);
            dialog.ShowDialog();
        }

        void OpenSeoTools() {
            if(file==null||!IsPage(file)) { status.Text="Choose a website page to use SEO tools.";return; }
            var dialog=new Window { Owner=this, Title="SEO tools", Width=650, SizeToContent=SizeToContent.Height,
                MaxHeight=SystemParameters.WorkArea.Height-35, WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Background=Background, Foreground=Foreground };
            var panel=new StackPanel { Margin=new Thickness(20) };
            dialog.Content=new ScrollViewer { Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
            panel.Children.Add(new TextBlock { Text="SEO tools", FontSize=23, Foreground=Brushes.Wheat });
            panel.Children.Add(new TextBlock { Text="Choose only the items you want to add. Page changes stay in your editable copy.",
                TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,5,0,12) });
            var feedback=new TextBlock { TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,10,0,8) };
            var schema=new CheckBox { Content="Include FAQ schema", Foreground=Foreground,
                IsChecked=SitePageField.HasManagedFaqSchema(EditedText()), Margin=new Thickness(0,3,0,7) };
            panel.Children.Add(new TextBlock { Text="This page", FontWeight=FontWeights.SemiBold, Foreground=Brushes.Wheat });
            panel.Children.Add(schema);
            var pageActions=new WrapPanel();
            pageActions.Children.Add(makeButton("✨ Generate 10+ FAQs from this page",delegate { OpenFaqGenerator(dialog,schema,feedback); }));
            pageActions.Children.Add(makeButton("Add FAQ question",delegate {
                var input=AskForText(dialog,"Add FAQ question","Question","Answer");
                if(input==null)return;
                string updated=SitePageField.AddFaq(EditedText(),input[0],input[1],schema.IsChecked==true);
                if(String.Equals(file,Path.Combine(root,"index.html"),StringComparison.OrdinalIgnoreCase)&&
                    SitePageField.WordCount(SitePageField.MainCopy(updated))>5000)
                    throw new InvalidOperationException("Adding this question would put the homepage over 5,000 words.");
                ApplySeoToolEdit(updated);
                feedback.Text="FAQ added. Choose Save changes in the page editor when you’re ready.";
            }));
            pageActions.Children.Add(makeButton("Update FAQ schema",delegate {
                ApplySeoToolEdit(SitePageField.SyncFaqSchema(EditedText(),schema.IsChecked==true));
                feedback.Text="FAQ schema updated in the editor. Save changes to keep it.";
            }));
            pageActions.Children.Add(makeButton("Add WebPage schema",delegate {
                ApplySeoToolEdit(SitePageField.AddWebPageSchema(EditedText()));
                feedback.Text="WebPage schema added in the editor. Save changes to keep it.";
            }));
            if(keywordSettings!=null)pageActions.Children.Add(makeButton("Target keywords",delegate {OpenKeywordTargets(dialog);}));
            pageActions.Children.Add(makeButton("Author & byline",delegate {OpenAuthorDialog(dialog);}));
            pageActions.Children.Add(makeButton("Products, apps & reviews",delegate {OpenProductsDialog(dialog);}));
            panel.Children.Add(pageActions);
            panel.Children.Add(new TextBlock { Text="Site files", FontWeight=FontWeights.SemiBold, Foreground=Brushes.Wheat,
                Margin=new Thickness(0,15,0,5) });
            panel.Children.Add(new TextBlock { Text="Review each file before saving it. The AI text files use saved website content.",
                TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,0,0,6) });
            var siteActions=new WrapPanel();
            siteActions.Children.Add(makeButton("Edit robots.txt",delegate {
                if(EditSeoFile(dialog,"robots.txt",delegate { return "User-agent: *"+Environment.NewLine+"Allow: /"+Environment.NewLine; },false))
                    feedback.Text="Saved robots.txt in your editable site.";
            }));
            foreach(string fileName in new[]{"llms.txt","llms-full.txt"}) {
                string chosen=fileName;
                siteActions.Children.Add(makeButton("Create "+chosen,delegate {
                    if(EditSeoFile(dialog,chosen,delegate { return BuildAiText(chosen=="llms-full.txt"); },true))
                        feedback.Text="Saved "+chosen+" in your editable site.";
                }));
            }
            foreach(Button action in pageActions.Children)action.Margin=new Thickness(0,0,6,5);
            foreach(Button action in siteActions.Children)action.Margin=new Thickness(0,0,6,5);
            panel.Children.Add(siteActions);
            var indexing=makeButton("Google Search Console",delegate { OpenSearchConsole(dialog); });
            indexing.HorizontalAlignment=HorizontalAlignment.Left;
            indexing.Margin=new Thickness(0,8,0,0);
            panel.Children.Add(indexing);
            panel.Children.Add(feedback);
            panel.Children.Add(makeButton("Close",dialog.Close));
            dialog.ShowDialog();
        }

        Dictionary<string,object> ReadKeywordTargets() {
            if(keywordSettings==null||!File.Exists(keywordSettings))return new Dictionary<string,object>();
            var all=Data.Read(keywordSettings);
            object value;
            return all.TryGetValue(file.Substring(root.Length+1).Replace('\\','/'),out value)&&value is Dictionary<string,object>?
                (Dictionary<string,object>)value:new Dictionary<string,object>();
        }

        void OpenKeywordTargets(Window owner) {
            StackPanel panel;
            var dialog=CreateWidgetDialog("Target keywords",out panel);
            dialog.Owner=owner;
            var defaults=ReadKeywordTargets();
            var primary=WidgetText(panel,"Main search phrase",Data.Get(defaults,"primary"));
            primary.MaxLength=180;
            var related=WidgetText(panel,"Related searches or questions (one per line)",Data.Get(defaults,"related"),true);
            related.MaxLength=800;
            related.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
            var include=WidgetText(panel,"Keywords to include in the page text (one per line, up to 15)",Data.Get(defaults,"include"),true);
            include.MaxLength=1600;
            include.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
            var html=EditedText();
            var fields=SitePageField.Read(html);
            Func<string,string> value=label=>String.Join(" ",fields.Where(field=>field.Label==label).Select(field=>field.Value));
            var title=WidgetText(panel,"SEO title",value("Page title"));
            var description=WidgetText(panel,"Search description",value("Search description"),true);
            var feedback=new TextBlock {TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,8),
                Text="Choose a phrase that matches what this page helps people find. Saved homepage targets also guide AI drafts."};
            panel.Children.Add(feedback);
            var actions=new WrapPanel();
            actions.Children.Add(makeButton("Save keyword targets",delegate {
                SaveKeywordTargets(primary.Text.Trim(),related.Text.Trim(),include.Text.Trim());
                feedback.Text="Targets saved for this page. Rewrite with AI uses them automatically.";
            }));
            actions.Children.Add(makeButton("Check keyword use",delegate {
                string phrase=primary.Text.Trim();
                Func<string,string> phrasePattern=p=>@"(?<![\p{L}\p{N}])"+String.Join(@"\s+",Regex.Split(p.Trim(),@"\s+").Select(Regex.Escape))+@"(?![\p{L}\p{N}])";
                string pageText=SitePageField.MainCopy(html);
                var extra=include.Text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).Select(k=>k.Trim()).Where(k=>k!="").ToArray();
                string keywordReport=extra.Length==0?"":" Keywords in the page text: "+String.Join(" · ",extra.Select(k=>{
                    int count=Regex.Matches(pageText,phrasePattern(k),RegexOptions.IgnoreCase|RegexOptions.CultureInvariant).Count;
                    return (count>0?"✔ ":"✖ ")+k+(count>0?" ("+count+"×)":" (missing)");}))+".";
                if(phrase=="") {feedback.Text=extra.Length==0?"Enter your main search phrase first.":keywordReport.Trim();return;}
                string pattern=phrasePattern(phrase);
                var areas=new[]{new[]{"SEO title",title.Text},new[]{"Main heading",value("Main heading")},
                    new[]{"Page text",SitePageField.MainCopy(html)},new[]{"Search description",description.Text}};
                var matches=areas.Where(area=>Regex.IsMatch(area[1],pattern,RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))
                    .Select(area=>area[0]).ToArray();
                feedback.Text=(matches.Length==0?"Exact phrase absent from the checked text.":"Exact phrase found in "+String.Join(", ",matches)+".")+
                    " Use it where it reads naturally. Related wording can also describe the topic."+keywordReport+
                    (SitePageField.DiscouragesIndexing(html)?" This page has a noindex directive.":"");
            }));
            actions.Children.Add(makeButton("Apply title and description",delegate {
                if(String.IsNullOrWhiteSpace(title.Text)||String.IsNullOrWhiteSpace(description.Text))
                    throw new InvalidOperationException("Enter both a title and a search description.");
                ApplySeoToolEdit(SitePageField.ApplyHomepageSeo(EditedText(),new HomepageSeo {
                    title=title.Text.Trim(),description=description.Text.Trim()
                }));
                feedback.Text="Title and description updated in the editor. Choose Save changes to keep them.";
            }));
            actions.Children.Add(makeButton("Close",dialog.Close));
            panel.Children.Add(actions);
            dialog.ShowDialog();
        }

        void OpenSearchConsole(Window owner) {
            string html=EditedText();
            StackPanel panel;
            var dialog=CreateWidgetDialog("Google Search Console",out panel);
            dialog.Owner=owner;
            const string console="https://search.google.com/search-console";
            Uri canonical=PublicIndexingUrl(SitePageField.PageCanonical(html));
            var page=WidgetText(panel,"Published page URL",canonical==null?"":canonical.AbsoluteUri);
            var sitemap=WidgetText(panel,"Published sitemap URL",canonical==null?"":new Uri(canonical,"/sitemap.xml").AbsoluteUri);
            var feedback=new TextBlock { TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,8,0,8) };
            if(SitePageField.DiscouragesIndexing(html))
                feedback.Text="This editable page has a noindex directive. Check the live page before requesting indexing.";
            panel.Children.Add(feedback);
            Action<TextBox,string> copy=(input,message)=> {
                Uri address=PublicIndexingUrl(input.Text);
                if(address==null) {
                    feedback.Text="Enter a full public website URL starting with https:// or http://.";
                    input.Focus();
                    return;
                }
                Clipboard.SetText(address.AbsoluteUri);
                feedback.Text=message;
            };
            var actions=new WrapPanel();
            actions.Children.Add(makeButton("Add website to Google",delegate { OpenSearchConsoleProperty(dialog,canonical); }));
            actions.Children.Add(makeButton("Copy page URL",delegate {
                copy(page,"In Search Console, select your property, paste into URL Inspection, then choose Request indexing.");
            }));
            actions.Children.Add(makeButton("Copy sitemap URL",delegate {
                copy(sitemap,"In Search Console, select your property and open Sitemaps. Enter the sitemap URL or the part after the displayed site prefix.");
            }));
            actions.Children.Add(makeButton("Open Search Console",delegate {
                Process.Start(new ProcessStartInfo(console) {UseShellExecute=true});
                if(feedback.Text=="")feedback.Text="Sign in and select the Search Console property for your published website.";
            }));
            actions.Children.Add(makeButton("Close",dialog.Close));
            panel.Children.Add(actions);
            dialog.ShowDialog();
        }

        static Uri PublicIndexingUrl(string text) {
            Uri address;
            return Uri.TryCreate(text.Trim(),UriKind.Absolute,out address)&&
                (address.Scheme=="https"||address.Scheme=="http")&&address.HostNameType==UriHostNameType.Dns&&
                address.Host.Contains(".")&&!address.IsLoopback&&!address.Host.EndsWith(".local",StringComparison.OrdinalIgnoreCase)&&
                address.UserInfo==""&&address.Fragment==""?address:null;
        }

        void OpenSearchConsoleProperty(Window owner,Uri pageUrl) {
            const string console="https://search.google.com/search-console";
            StackPanel panel;
            var dialog=CreateWidgetDialog("Add website to Google Search Console",out panel);
            dialog.Owner=owner;
            string home=Path.Combine(root,"index.html");
            bool onHomepage=String.Equals(file,home,StringComparison.OrdinalIgnoreCase);
            Uri homeUrl=onHomepage?pageUrl:File.Exists(home)?PublicIndexingUrl(SitePageField.PageCanonical(File.ReadAllText(home))):null;
            var address=WidgetText(panel,"Published website URL",homeUrl!=null?homeUrl.AbsoluteUri:
                pageUrl==null?"":new Uri(pageUrl,"/").AbsoluteUri);
            var feedback=new TextBlock {TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,8),
                Text="In Google Search Console, choose Add property, select URL prefix, and paste your published website URL."};
            panel.Children.Add(feedback);
            Func<Uri> property=()=> {
                Uri url=PublicIndexingUrl(address.Text);
                if(url==null||url.Query!="")
                    throw new InvalidOperationException("Enter the published website URL without a query string.");
                return url;
            };
            var actions=new WrapPanel();
            actions.Children.Add(makeButton("Copy URL and open Google",delegate {
                Clipboard.SetText(property().AbsoluteUri);
                Process.Start(new ProcessStartInfo(console) {UseShellExecute=true});
            }));
            panel.Children.Add(actions);
            if(onHomepage) {
                var tag=WidgetText(panel,"Google HTML verification tag (optional)","");
                panel.Children.Add(makeButton("Insert tag into homepage",delegate {
                    ApplySeoToolEdit(SitePageField.AddGoogleVerification(EditedText(),tag.Text));
                    feedback.Text="Tag added to the editor. Save and publish the homepage, then choose Verify in Google Search Console.";
                }));
            } else {
                panel.Children.Add(new TextBlock {Text="For HTML tag verification, open Homepage in the website editor.",
                    TextWrapping=TextWrapping.Wrap});
            }
            var advanced=new Expander {Header="Add directly with Google API access",Foreground=Foreground,Margin=new Thickness(0,10,0,8)};
            var apiPanel=new StackPanel();
            var token=new PasswordBox {MinHeight=31};
            AddWidgetLabel(apiPanel,"Google OAuth access token (Search Console read/write)",token);
            apiPanel.Children.Add(token);
            Button submit=null;
            submit=makeButton("Add property",async delegate {
                Uri url;
                try { url=property(); }
                catch(InvalidOperationException error) { feedback.Text=error.Message;return; }
                if(token.Password.Trim()=="") { feedback.Text="Enter a Google OAuth access token first.";return; }
                submit.IsEnabled=false;
                try {
                    using(var client=new System.Net.WebClient()) {
                        client.Headers[System.Net.HttpRequestHeader.Authorization]="Bearer "+token.Password.Trim();
                        token.Clear();
                        await client.UploadDataTaskAsync(new Uri("https://www.googleapis.com/webmasters/v3/sites/"+
                            Uri.EscapeDataString(url.AbsoluteUri)),"PUT",new byte[0]);
                    }
                    feedback.Text="Google accepted the property. Open Search Console to check ownership and verify if prompted.";
                } catch(System.Net.WebException error) {
                    var response=error.Response as System.Net.HttpWebResponse;
                    feedback.Text=response==null?"Could not reach Google Search Console. Try again or add the property in your browser.":
                        "Google returned HTTP "+(int)response.StatusCode+". Check the token permissions and Search Console API access.";
                    if(response!=null)response.Dispose();
                } catch(Exception) {
                    feedback.Text="Could not add the property. Try adding it in your browser.";
                } finally { submit.IsEnabled=true; }
            });
            apiPanel.Children.Add(submit);
            advanced.Content=apiPanel;
            advanced.Visibility=Visibility.Collapsed; // replaced by one-click Add to Google Search Console (main window)
            panel.Children.Add(new TextBlock {Text="Easiest way: close the editor and open Google & search engines in the main window, then select Add to Google Search Console. No codes to copy.",TextWrapping=TextWrapping.Wrap,Foreground=Brushes.Wheat,Margin=new Thickness(0,0,0,10)});
            panel.Children.Add(advanced);
            panel.Children.Add(makeButton("Close",dialog.Close));
            dialog.ShowDialog();
        }

        void ApplySeoToolEdit(string html) {
            if(advanced) { source.Text=html;status.Text="Unsaved changes"; }
            else ApplySectionEdit(html,null);
        }

        bool EditSeoFile(Window owner,string name,Func<string> create,bool canRegenerate) {
            string path=Path.Combine(root,name);
            bool exists=File.Exists(path);
            if(exists)RequirePlainPath(path);
            var dialog=new Window { Owner=owner,Title=name,Width=730,Height=550,
                MaxHeight=SystemParameters.WorkArea.Height-35,WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Background=Background,Foreground=Foreground };
            var panel=new DockPanel { Margin=new Thickness(18) };
            dialog.Content=panel;
            var actions=new WrapPanel { Margin=new Thickness(0,8,0,0) };
            DockPanel.SetDock(actions,Dock.Bottom);
            panel.Children.Add(actions);
            var input=new TextBox { Text=exists?File.ReadAllText(path):create(),AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(8) };
            System.Windows.Automation.AutomationProperties.SetName(input,name+" contents");
            panel.Children.Add(input);
            actions.Children.Add(makeButton("Save "+name,delegate {
                if(String.IsNullOrWhiteSpace(input.Text))throw new InvalidOperationException("Enter file content before saving.");
                if(!IsPlainSeoFile(path))throw new IOException("This site file cannot be saved safely.");
                string pending=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                try {
                    File.WriteAllText(pending,input.Text,new UTF8Encoding(false));
                    if(File.Exists(path))File.Replace(pending,path,null);
                    else File.Move(pending,path);
                } finally { if(File.Exists(pending))File.Delete(pending); }
                if(!files.Contains(name))files.Add(name);
                dialog.DialogResult=true;
            }));
            if(canRegenerate&&exists)actions.Children.Add(makeButton("Generate from saved pages",delegate { input.Text=create(); }));
            actions.Children.Add(makeButton("Cancel",dialog.Close));
            return dialog.ShowDialog()==true;
        }

        static bool IsPlainSeoFile(string path) {
            return !File.Exists(path)||(File.GetAttributes(path)&FileAttributes.ReparsePoint)==0;
        }

        string BuildAiText(bool full) {
            var index=new StringBuilder("# ").AppendLine(OneLine(siteName));
            var home=File.ReadAllText(Path.Combine(root,"index.html"));
            var homeDescription=SitePageField.Read(home).FirstOrDefault(field=>field.Label=="Search description");
            if(homeDescription!=null&&!SitePageField.DiscouragesIndexing(home))
                index.AppendLine().Append("> ").AppendLine(OneLine(homeDescription.Value));
            index.AppendLine().AppendLine(full?"## Page content":"## Pages");
            Uri origin;
            Uri.TryCreate(SitePageField.PageCanonical(home),UriKind.Absolute,out origin);
            int count=0;
            foreach(string page in SiteFiles(root).Where(IsPage).OrderBy(path=>path,StringComparer.OrdinalIgnoreCase)) {
                string html=File.ReadAllText(page);
                if(SitePageField.DiscouragesIndexing(html))continue;
                var pageFields=SitePageField.Read(html);
                var title=pageFields.FirstOrDefault(field=>field.Label=="Page title");
                var description=pageFields.FirstOrDefault(field=>field.Label=="Search description");
                string relative=page.Substring(root.Length+1);
                string route="/"+String.Join("/",relative.Split(Path.DirectorySeparatorChar).Select(Uri.EscapeDataString));
                if(route.EndsWith("/index.html",StringComparison.OrdinalIgnoreCase))route=route.Substring(0,route.Length-10);
                string url=origin!=null&&(origin.Scheme=="https"||origin.Scheme=="http")&&origin.UserInfo==""?
                    new Uri(origin,route).AbsoluteUri:route;
                string name=title==null?route:OneLine(title.Value);
                if(full) {
                    index.AppendLine().Append("### ").AppendLine(name).AppendLine(url).AppendLine();
                    foreach(var field in pageFields.Where(value=>value.MainContent&&value.Attribute==null))
                        index.AppendLine(OneLine(field.Value)).AppendLine();
                } else {
                    index.Append("- [").Append(name.Replace("[","\\[").Replace("]","\\]")).Append("](").Append(url).Append(")");
                    if(description!=null)index.Append(": ").Append(OneLine(description.Value));
                    index.AppendLine();
                }
                count++;
            }
            if(count==0)throw new InvalidOperationException("No saved pages are available for this file. Pages marked noindex are skipped.");
            return index.ToString();
        }

        static string OneLine(string value) { return Regex.Replace(value.Trim(),@"\s+"," "); }

        void ApplyFields() {
            source.Text=EditedText();
        }

        string EditedText() {
            return advanced || fields.Count==0 ? source.Text :
                SitePageField.Apply(source.Text,fields.Select(pair=>new KeyValuePair<SitePageField,string>(pair.Key,pair.Value.Text)));
        }

        internal static void PrepareCopy(string built, string destination)
        {
            if (Directory.Exists(destination))
            {
                RequirePlainPath(destination);
                if (!File.Exists(Path.Combine(destination, "index.html")))
                    throw new IOException("The manual copy is missing index.html.");
                return;
            }
            string parent = Path.GetDirectoryName(destination);
            Directory.CreateDirectory(parent);
            RequirePlainPath(parent);
            string staging = Path.Combine(parent, ".manual-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            try
            {
                foreach (string input in SiteFiles(built))
                {
                    string output = Path.Combine(staging, input.Substring(built.Length + 1));
                    Directory.CreateDirectory(Path.GetDirectoryName(output));
                    File.Copy(input, output);
                }
                Directory.Move(staging, destination);
            }
            finally
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
            }
        }

        static void RequirePlainPath(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("The website editor cannot follow linked files or folders.");
        }

        internal static IEnumerable<string> SiteFiles(string directory)
        {
            RequirePlainPath(directory);
            foreach (string file in Directory.EnumerateFiles(directory))
            {
                if (Path.GetFileName(file).StartsWith(".", StringComparison.Ordinal)) continue;
                RequirePlainPath(file);
                yield return file;
            }
            foreach (string child in Directory.EnumerateDirectories(directory))
            {
                if (Path.GetFileName(child).StartsWith(".", StringComparison.Ordinal)) continue;
                foreach (string nested in SiteFiles(child)) yield return nested;
            }
        }

        void LoadFile(string relative)
        {
            string path = Path.Combine(root, relative);
            RequirePlainPath(path);
            string text = File.ReadAllText(path);
            file = path;
            source.Text = text;
            original = source.Text;
            status.Text = "Editing "+new PageLabelConverter().Convert(relative,null,null,null)+". Save changes keeps your edits on this computer; Publish website puts them live.";
            if (!advanced) ShowFields();
            UpdateRegenerate();
        }

        bool ConfirmPending()
        {
            if (file == null || source.Text == original && (advanced||!fields.Any(pair=>pair.Key.Value!=pair.Value.Text))) return true;
            var choice = Popup.Show(this, "Save changes to " + Path.GetFileName(file) + "?",
                "Unsaved website edits", MessageBoxButton.YesNoCancel);
            if (choice == MessageBoxResult.Yes) Save();
            return choice != MessageBoxResult.Cancel;
        }

        void Save()
        {
            if (file == null) return;
            string edited=EditedText();
            if (edited == original) { status.Text="No changes to save."; return; }
            if(IsPage(file))edited=SitePageField.RefreshManagedSchemas(edited);
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                RequirePlainPath(file);
                File.WriteAllText(temp, edited, new UTF8Encoding(false));
                File.Replace(temp, file, null);
                source.Text = edited;
                original = source.Text;
                status.Text = "Saved " + Path.GetFileName(file) + ".";
                if (!advanced) ShowFields();
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        void FindText()
        {
            if (String.IsNullOrWhiteSpace(search.Text)) return;
            int index = source.Text.IndexOf(search.Text, source.SelectionStart + source.SelectionLength, StringComparison.OrdinalIgnoreCase);
            if (index < 0) index = source.Text.IndexOf(search.Text, StringComparison.OrdinalIgnoreCase);
            if (index < 0) { status.Text = "Text not found in this file."; return; }
            source.Focus();
            source.Select(index, search.Text.Length);
            source.ScrollToLine(source.GetLineIndexFromCharacterIndex(index));
            status.Text = "Text selected. Type to replace it.";
        }

        void RequireHtml()
        {
            if (file == null || !Regex.IsMatch(Path.GetExtension(file), @"^\.html?$", RegexOptions.IgnoreCase))
                throw new InvalidOperationException("Choose an HTML page first.");
        }

        void ReplacePageText()
        {
            RequireHtml();
            string selected = source.SelectedText;
            if (String.IsNullOrWhiteSpace(selected) || selected.Contains("<") || selected.Contains(">"))
                throw new InvalidOperationException("Select the page text you want to replace. Keep the surrounding HTML tags outside the selection.");
            var dialog = new Window {
                Owner = this, Title = "Replace page text", Width = 510, Height = 230,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Background, Foreground = Foreground
            };
            var panel = new DockPanel { Margin = new Thickness(20) };
            dialog.Content = panel;
            var apply = new Button { Content = "Replace text", Padding = new Thickness(10), Margin = new Thickness(0, 8, 0, 0) };
            DockPanel.SetDock(apply, Dock.Bottom);
            panel.Children.Add(apply);
            var text = new TextBox { Text = System.Net.WebUtility.HtmlDecode(selected), AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            System.Windows.Automation.AutomationProperties.SetName(text, "Replacement text");
            panel.Children.Add(text);
            apply.Click += delegate { dialog.DialogResult = true; };
            if (dialog.ShowDialog() != true) return;
            source.SelectedText = System.Net.WebUtility.HtmlEncode(text.Text);
            source.Focus();
            status.Text = "Text replaced. Save the file to apply it.";
        }

        string PickImage(string prefix,Window owner=null) {
            var picker = new OpenFileDialog { Filter = "Website images|*.png;*.jpg;*.jpeg;*.webp;*.gif;*.svg;*.ico;*.avif" };
            if (picker.ShowDialog(owner??this) != true) return null;
            string extension = Path.GetExtension(picker.FileName).ToLowerInvariant();
            if (!Images.Contains(extension)) throw new InvalidOperationException("Select a supported image file.");
            string assetDirectory = Path.Combine(root, "manual-assets");
            Directory.CreateDirectory(assetDirectory);
            RequirePlainPath(assetDirectory);
            string name = prefix + "-" + Guid.NewGuid().ToString("N").Substring(0, 12) + extension;
            File.Copy(picker.FileName, Path.Combine(assetDirectory, name));
            return "/manual-assets/" + name;
        }

        void InsertWidget()
        {
            RequireHtml();
            var dialog = new Window {
                Owner = this, Title = "Insert HTML widget", Width = 560, Height = 330,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Background, Foreground = Foreground
            };
            var panel = new DockPanel { Margin = new Thickness(20) };
            dialog.Content = panel;
            var hint = new TextBlock { Text = "Paste widget HTML or edit this example.", Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(hint, Dock.Top);
            panel.Children.Add(hint);
            var insert = new Button { Content = "Insert widget", IsDefault = true, Padding = new Thickness(10), Margin = new Thickness(0, 8, 0, 0) };
            DockPanel.SetDock(insert, Dock.Bottom);
            panel.Children.Add(insert);
            var markup = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Text = "<details>\r\n  <summary>Read more</summary>\r\n  <p>Your text here.</p>\r\n</details>" };
            panel.Children.Add(markup);
            insert.Click += delegate { if (!String.IsNullOrWhiteSpace(markup.Text)) dialog.DialogResult = true; };
            if (dialog.ShowDialog() != true) return;
            source.SelectedText = markup.Text;
            source.Focus();
            status.Text = "Widget inserted. Save the file to apply it.";
        }

        // Turn a preview-only build into a publishable one: point temporary Sign up buttons at the real signup link
        // (when given), remove the preview notice, and lift the preview noindex / robots.txt block.
        // Returns pages whose own text still talks about the preview, for the owner to review.
        internal static List<string> MakeProductionReady(string project,string signupUrl,out int changedFiles) {
            changedFiles=0;
            var review=new List<string>();
            string encoded=signupUrl==null?null:System.Net.WebUtility.HtmlEncode(signupUrl);
            foreach(string path in SiteFiles(project).Where(p=>Regex.IsMatch(p,@"\.html?$",RegexOptions.IgnoreCase))) {
                string html=File.ReadAllText(path), before=html;
                if(encoded!=null) {
                    html=Regex.Replace(html,@"<a\b[^>]*\sdata-agentic-signup-preview(?:=(?:""[^""]*""|'[^']*'|[^\s>]*))?[^>]*>",tag=>{
                        string t=Regex.Replace(tag.Value,@"\sdata-agentic-signup-preview(?:=(?:""[^""]*""|'[^']*'|[^\s>]*))?","",RegexOptions.IgnoreCase);
                        t=Regex.Replace(t,@"\saria-describedby=(?:""signup-status""|'signup-status')","",RegexOptions.IgnoreCase);
                        t=Regex.Replace(t,@"\shref=(?:""[^""]*""|'[^']*'|[^\s>]+)"," href=\""+encoded+"\"",RegexOptions.IgnoreCase);
                        return t.Contains(" href=")?t:t.Insert(2," href=\""+encoded+"\"");
                    },RegexOptions.IgnoreCase);
                    html=Regex.Replace(html,@"<section\b[^>]*\bid=(?:""signup-preview""|'signup-preview')[^>]*>[\s\S]*?</section\s*>\s*","",RegexOptions.IgnoreCase);
                    html=Regex.Replace(html,@"<(p|div|span)\b[^>]*\bid=(?:""signup-status""|'signup-status')[^>]*>[\s\S]*?</\1\s*>\s*","",RegexOptions.IgnoreCase);
                }
                if(!Regex.IsMatch(html,@"<a\b[^>]*\sdata-agentic-signup-preview",RegexOptions.IgnoreCase))
                    html=Regex.Replace(html,@"<meta\b(?=[^>]*\bname=[""']?robots)[^>]*\b(?:noindex|nofollow)\b[^>]*>\s*","",RegexOptions.IgnoreCase);
                if(html!=before){File.WriteAllText(path,html);changedFiles++;}
                string text=Regex.Replace(Regex.Replace(html,@"<(script|style)\b[\s\S]*?</\1\s*>|<[^>]+>"," ",RegexOptions.IgnoreCase),@"\s+"," ");
                if(Regex.IsMatch(text,@"preview notice|preview-only|registration is (?:not )?(?:unavailable|available here)|signup preview",RegexOptions.IgnoreCase))
                    review.Add(path.Substring(project.Length+1).Replace('\\','/'));
            }
            string robots=Path.Combine(project,"robots.txt");
            if(File.Exists(robots)&&Regex.IsMatch(File.ReadAllText(robots),@"^\s*Disallow:\s*/\s*$",RegexOptions.Multiline|RegexOptions.IgnoreCase)) {
                string sitemap="";
                Uri canonical;
                string home=Path.Combine(project,"index.html");
                if(File.Exists(Path.Combine(project,"sitemap.xml"))&&File.Exists(home)&&Uri.TryCreate(SitePageField.PageCanonical(File.ReadAllText(home)),UriKind.Absolute,out canonical))
                    sitemap="\nSitemap: "+canonical.GetLeftPart(UriPartial.Authority)+"/sitemap.xml";
                File.WriteAllText(robots,"User-agent: *\nAllow: /"+sitemap+"\n");
                changedFiles++;
            }
            return review;
        }

        internal static void CheckProduction(string project,string blogPath="/blog/")
        {
            string route=(blogPath??"").Trim().Trim('/');
            bool checkBlog=Regex.IsMatch(route,@"\A[a-zA-Z0-9_-]+(?:/[a-zA-Z0-9_-]+)*\z")&&
                (File.Exists(Path.Combine(project,route,"index.html"))||File.Exists(Path.Combine(project,route+".html")));
            foreach (string path in SiteFiles(project))
            {
                string name = Path.GetFileName(path);
                if (Regex.IsMatch(name, @"\.html?$", RegexOptions.IgnoreCase)) {
                    string html=File.ReadAllText(path);
                    string relative=path.Substring(project.Length+1);
                    if(Regex.IsMatch(html,@"<a\b[^>]*\sdata-agentic-signup-preview(?:\s|=|>)",RegexOptions.IgnoreCase))
                        throw new InvalidOperationException(relative+" has a temporary signup link. Add an approved signup destination before publishing.");
                    if(Regex.Matches(html,@"<meta\b[^>]*>",RegexOptions.IgnoreCase).Cast<Match>()
                        .Any(meta=>Regex.IsMatch(meta.Value,@"\b(?:noindex|nofollow)\b",RegexOptions.IgnoreCase)))
                        throw new InvalidOperationException("Production is blocked by preview indexing directives in "+relative+". Edit those directives or choose Preview.");
                    if(checkBlog) {
                        var menu=SitePageField.PrimaryMenuLinks(html).ToList();
                        Uri origin;
                        if(!Uri.TryCreate(SitePageField.PageCanonical(html),UriKind.Absolute,out origin)||
                            (origin.Scheme!="https"&&origin.Scheme!="http"))origin=new Uri("https://local.invalid/");
                        string pagePath="/"+relative.Replace('\\','/');
                        Uri page=new Uri(origin,pagePath);
                        int blogLinks=menu.Count(field=> {
                            Uri target;
                            return Uri.TryCreate(page,field,out target)&&target.Host==page.Host&&
                                (target.AbsolutePath.Trim('/')==route||target.AbsolutePath=="/"+route+"/index.html"||
                                target.AbsolutePath=="/"+route+".html");
                        });
                        if(menu.Count>0&&blogLinks!=1)
                            throw new InvalidOperationException(relative+" must have one Blog link (/"+route+"/) in its menu before publishing.");
                    }
                }
                if (String.Equals(name, "robots.txt", StringComparison.OrdinalIgnoreCase) &&
                    Regex.IsMatch(File.ReadAllText(path), @"^\s*Disallow\s*:\s*/\s*(?:#.*)?$", RegexOptions.IgnoreCase | RegexOptions.Multiline))
                    throw new InvalidOperationException("Production is blocked by Disallow: / in robots.txt. Review the crawl rules or choose Preview.");
            }
        }
    }
}
