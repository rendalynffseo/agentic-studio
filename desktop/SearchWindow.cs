using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace AgenticStudio {
    // Per-website "Search engines" window: plain-language checklist, one-click submission, IndexNow file export.
    internal sealed class SearchWindow : Window {
        readonly string jobDirectory, projectPath;
        string origin;
        readonly TextBlock heading;
        readonly StackPanel domainPanel = new StackPanel { Margin = new Thickness(0, 10, 0, 4) };
        readonly TextBox domainBox = new TextBox { Padding = new Thickness(8), Margin = new Thickness(0, 6, 0, 6), MaxLength = 200, FontSize = 14 };
        // Guided "Add to Google Search Console" card
        readonly TextBlock gscStep1, gscStep2, gscStep3;
        readonly Button gscSignIn, gscConnect, gscPublish, gscOpen;
        readonly Action openSetup, publish;
        readonly Func<string> websiteFolder;
        readonly Func<string,Action,Button> button;
        readonly Brush ink, muted;
        readonly StackPanel list = new StackPanel();
        readonly TextBlock feedback;
        readonly List<Button> actions = new List<Button>();
        string indexNowKey = "";

        internal SearchWindow(string jobDirectory,string domain,string projectPath,Func<string,Action,Button> button,
            Brush panel,Brush ink,Brush muted,Action openSetup,Func<string> websiteFolder=null,Action publish=null) {
            this.openSetup=openSetup; this.websiteFolder=websiteFolder; this.publish=publish;
            this.jobDirectory=jobDirectory; this.projectPath=projectPath??""; this.button=button; this.ink=ink; this.muted=muted;
            origin=String.IsNullOrWhiteSpace(domain)?"":(domain.StartsWith("http",StringComparison.OrdinalIgnoreCase)?domain.Trim():"https://"+domain.Trim());
            Title="Search engines"; Width=640; Height=680; MinHeight=420;
            MaxHeight=SystemParameters.WorkArea.Height-35;
            WindowStartupLocation=WindowStartupLocation.CenterOwner; Background=panel; Foreground=ink;
            var body=new StackPanel{Margin=new Thickness(22)};
            Content=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            heading=Text(origin==""?"Search engines":"Search engines for "+origin.Replace("https://",""),24,ink);
            body.Children.Add(heading);
            body.Children.Add(Text("Agentic tells Google, Bing, Yandex, Naver, Seznam and Yep about your pages automatically after every live publish. ✔ is ready, ⏳ means Google is still working on it (nothing to fix), and ! or ✖ shows how to fix it.",13,muted));
            // No address yet: ask for it right here (website details may be locked once the AI has started).
            domainPanel.Children.Add(Text("Which address is this website live at?",15,ink));
            domainPanel.Children.Add(Text("Type the domain you connected in Vercel, for example magicjjili.com. Agentic saves it for this website and its other tasks.",12,muted));
            System.Windows.Automation.AutomationProperties.SetName(domainBox,"Website address");
            domainPanel.Children.Add(domainBox);
            var saveDomain=button("Save address",delegate { SaveDomain(); });
            saveDomain.HorizontalAlignment=HorizontalAlignment.Left;
            domainPanel.Children.Add(saveDomain);
            domainPanel.Visibility=origin==""?Visibility.Visible:Visibility.Collapsed;
            body.Children.Add(domainPanel);
            var gsc=new StackPanel();
            var gscTitle=Text("Google Search Console",17,ink); gscTitle.FontWeight=FontWeights.SemiBold; gsc.Children.Add(gscTitle);
            gsc.Children.Add(Text("Three easy steps. No codes to copy: Agentic proves to Google that the website is yours.",12,muted));
            gscStep1=Text("1.  Checking your Google sign-in…",13,ink); gsc.Children.Add(gscStep1);
            gscStep2=Text("",13,ink); gsc.Children.Add(gscStep2);
            gscStep3=Text("",13,ink); gsc.Children.Add(gscStep3);
            var gscButtons=new WrapPanel{Margin=new Thickness(0,4,0,0)};
            gscSignIn=button("Sign in with Google",delegate { openSetup(); RefreshGoogle(); });
            gscConnect=button("Add to Google Search Console",delegate { ConnectGoogle(); });
            gscConnect.Background=new SolidColorBrush(Color.FromRgb(241,194,119)); gscConnect.Foreground=panel;
            gscPublish=button("Publish now",delegate { if(publish!=null)publish(); RefreshGoogle(); Check(); });
            gscOpen=button("Open Search Console",delegate { Process.Start(new ProcessStartInfo("https://search.google.com/search-console"){UseShellExecute=true}); });
            foreach(var b in new[]{gscSignIn,gscConnect,gscPublish,gscOpen}){b.Margin=new Thickness(0,0,6,6);b.Visibility=Visibility.Collapsed;gscButtons.Children.Add(b);}
            gsc.Children.Add(gscButtons);
            body.Children.Add(new Border{Child=gsc,BorderBrush=new SolidColorBrush(Color.FromRgb(140,117,75)),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(6),
                Padding=new Thickness(14,10,14,10),Margin=new Thickness(0,10,0,4),Background=new SolidColorBrush(Color.FromRgb(58,64,45))});
            list.Margin=new Thickness(0,14,0,8);
            body.Children.Add(list);
            feedback=Text("",13,ink); feedback.Margin=new Thickness(0,4,0,10);
            body.Children.Add(feedback);
            var bar=new WrapPanel();
            body.Children.Add(bar);
            Add(bar,"Check again",delegate { Check(); });
            Add(bar,"Submit now",delegate { Submit(); });
            Add(bar,"Save IndexNow file",SaveKey);
            Add(bar,"Open report",delegate {
                string report=Path.Combine(jobDirectory,"artifacts","indexing-live-check.md");
                if(File.Exists(report))Process.Start(new ProcessStartInfo("notepad.exe",Data.Quote(report)){UseShellExecute=true});
            });
            var close=button("Close",delegate { Close(); }); close.IsCancel=true; close.Margin=new Thickness(0,12,0,0);
            body.Children.Add(close);
            body.Children.Add(Text("Submitting asks search engines to crawl your pages. Each search engine decides whether a page is indexed and where it ranks.",11,muted));
            Loaded+=delegate { RefreshGoogle(); Check(); };
        }

        async void RefreshGoogle() {
            string output=await Task.Run(()=>origin==""?Studio.RunSeoAgent("status"):Studio.RunSeoAgent("status","--origin",origin));
            Dictionary<string,object> data=null;
            try{data=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(output);}catch{}
            var g=data!=null&&data.ContainsKey("google")?data["google"] as Dictionary<string,object>:null;
            bool signedIn=g!=null&&true.Equals(g.ContainsKey("connected")?g["connected"]:null);
            string property=g==null?"":Data.Get(g,"property_for_origin");
            gscStep1.Text=signedIn?"1.  ✔  Signed in with Google as "+Data.Get(g,"email"):"1.  ✖  Sign in with Google (one time, in your browser)";
            gscStep2.Text=origin==""?"2.  ✖  Type your website address above and select Save address":"2.  ✔  Website address: "+origin.Replace("https://","");
            if(property!="") gscStep3.Text="3.  ✔  "+origin.Replace("https://","")+" is in your Google Search Console. Agentic sends your sitemap after every publish.";
            else if(gscPublish.Visibility!=Visibility.Visible) gscStep3.Text="3.  Add your website to Google Search Console";
            gscSignIn.Visibility=signedIn?Visibility.Collapsed:Visibility.Visible;
            gscConnect.Visibility=signedIn&&origin!=""&&property==""?Visibility.Visible:Visibility.Collapsed;
            gscOpen.Visibility=property!=""?Visibility.Visible:Visibility.Collapsed;
            if(property!="")gscPublish.Visibility=Visibility.Collapsed;
        }

        async void ConnectGoogle() {
            if(origin==""){feedback.Text="Type your website's address above first.";return;}
            gscConnect.IsEnabled=false;
            gscStep3.Text="3.  Working on it… asking Google to confirm the website is yours.";
            string folder=null;
            try { folder=websiteFolder==null?null:websiteFolder(); } catch { folder=null; }
            var args=new List<string>{"google-connect","--origin",origin};
            if(!String.IsNullOrEmpty(folder)){args.Add("--project");args.Add(folder);}
            string output=await Task.Run(()=>Studio.RunSeoAgent(120000,args.ToArray()));
            gscConnect.IsEnabled=true;
            Dictionary<string,object> data=null;
            try{data=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(output);}catch{}
            string step=data==null?"error":Data.Get(data,"step");
            if(step=="done") {
                gscStep3.Text="3.  ✔  Added to your Google Search Console"+(true.Equals(data.ContainsKey("sitemap_submitted")?data["sitemap_submitted"]:null)?" and your sitemap was sent to Google.":".");
                gscPublish.Visibility=Visibility.Collapsed;
                RefreshGoogle(); Check();
            } else if(step=="publish") {
                gscStep3.Text="3.  Almost done! Google needs to see a small proof file on your live website. Select Publish now and choose Live. Agentic finishes adding the site to Search Console automatically right after publishing.";
                gscPublish.Visibility=publish==null?Visibility.Collapsed:Visibility.Visible;
            } else if(step=="sign_in") {
                gscStep3.Text="3.  Sign in with Google first (step 1).";
                openSetup(); RefreshGoogle();
            } else gscStep3.Text="3.  Google did not confirm it yet: "+(data==null?output.Trim():Data.Get(data,"message"))+" Try again in a few minutes.";
        }

        void SaveDomain() {
            string input=domainBox.Text.Trim();
            Uri url;
            if(!Uri.TryCreate(input.Contains("://")?input:"https://"+input,UriKind.Absolute,out url)||url.HostNameType!=UriHostNameType.Dns||!url.Host.Contains(".")||url.UserInfo!=""||
                (url.Scheme!="https"&&url.Scheme!="http")) { feedback.Text="Enter just the address, for example magicjjili.com."; domainBox.Focus(); return; }
            string host=url.IdnHost.TrimEnd('.').ToLowerInvariant();
            if(host.EndsWith(".vercel.app")) { feedback.Text="That is a Vercel test address. Enter your own domain (the one search engines should show)."; return; }
            int updated=0;
            try {
                var current=Data.Read(Path.Combine(jobDirectory,"brief.json"));
                string baseName=Data.Get(current,"project_name").Split(new[]{" - "},StringSplitOptions.None)[0].Trim();
                foreach(string job in Directory.GetDirectories(Path.GetDirectoryName(jobDirectory))) {
                    string briefFile=Path.Combine(job,"brief.json");
                    if(!File.Exists(briefFile))continue;
                    var brief=Data.Read(briefFile);
                    bool same=String.Equals(Path.GetFullPath(job),Path.GetFullPath(jobDirectory),StringComparison.OrdinalIgnoreCase)||
                        (baseName!=""&&Data.Get(brief,"domain")==""&&Data.Get(brief,"existing_site")==""&&
                         String.Equals(Data.Get(brief,"project_name").Split(new[]{" - "},StringSplitOptions.None)[0].Trim(),baseName,StringComparison.OrdinalIgnoreCase));
                    if(!same)continue;
                    brief["domain"]=host; Data.Save(briefFile,brief); updated++;
                }
            } catch(Exception error) { feedback.Text="Could not save the address: "+error.Message; return; }
            origin="https://"+host;
            heading.Text="Search engines for "+host;
            domainPanel.Visibility=Visibility.Collapsed;
            feedback.Text="Saved "+host+(updated>1?" for "+updated+" tasks of this website":"")+". Checking your live site…";
            RefreshGoogle();
            Check();
        }

        void Add(Panel bar,string label,Action action){var b=button(label,action);b.Margin=new Thickness(0,0,6,6);bar.Children.Add(b);actions.Add(b);}
        TextBlock Text(string value,double size,Brush color){return new TextBlock{Text=value,FontSize=size,Foreground=color,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,6)};}
        void Busy(bool busy,string message){foreach(var b in actions)b.IsEnabled=!busy;if(message!=null)feedback.Text=message;}

        async void Check() {
            if(origin==""){feedback.Text="Type your website's address above (for example magicjjili.com), then select Save address.";domainBox.Focus();return;}
            Busy(true,"Checking your live site and asking Google what it has read and indexed… this can take up to a minute.");
            string output=await Task.Run(()=>Studio.RunSeoAgent(180000,"site-status","--job",jobDirectory,"--origin",origin));
            Busy(false,"");
            Dictionary<string,object> data;
            try{data=new JavaScriptSerializer{MaxJsonLength=4000000}.Deserialize<Dictionary<string,object>>(output);}catch{feedback.Text=output.Trim();return;}
            indexNowKey=Data.Get(data,"indexnow_key");
            list.Children.Clear();
            foreach(var item in ((IEnumerable)data["items"]).Cast<object>().OfType<Dictionary<string,object>>()) {
                string state=Data.Get(item,"state");
                var row=new StackPanel{Margin=new Thickness(0,0,0,12)};
                var head=new StackPanel{Orientation=Orientation.Horizontal};
                head.Children.Add(new TextBlock{Text=state=="ok"?"✔":state=="warn"?"!":state=="wait"?"⏳":"✖",FontSize=15,FontWeight=FontWeights.Bold,Width=24,
                    Foreground=new SolidColorBrush(state=="ok"?Color.FromRgb(98,196,120):state=="warn"?Color.FromRgb(232,184,72):state=="wait"?Color.FromRgb(160,187,169):Color.FromRgb(230,96,90))});
                head.Children.Add(new TextBlock{Text=Data.Get(item,"label"),FontSize=14,FontWeight=FontWeights.SemiBold,Foreground=ink,TextWrapping=TextWrapping.Wrap,MaxWidth=540});
                row.Children.Add(head);
                var detail=Text(Data.Get(item,"detail"),12,muted); detail.Margin=new Thickness(24,2,0,0); row.Children.Add(detail);
                string fix=Data.Get(item,"fix");
                if(fix!=""){var how=Text("How to fix: "+fix,12,ink);how.Margin=new Thickness(24,2,0,0);row.Children.Add(how);}
                list.Children.Add(row);
            }
            feedback.Text=true.Equals(data.ContainsKey("ready")?data["ready"]:null)?"Everything is ready. New pages are submitted automatically after each production publish.":"";
        }

        async void Submit() {
            if(origin=="")return;
            if(Popup.Show(this,"Ask search engines to crawl the live pages of "+origin+" now?\n\nOnly pages that pass the crawl check are sent.","Submit to search engines",
                MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
            Busy(true,"Submitting to search engines…");
            var args=new List<string>{"runtime-index","--job",jobDirectory,"--origin",origin,"--user-approved"};
            await Task.Run(()=>Studio.RunSeoAgent(600000,args.ToArray()));
            Busy(false,"");
            Check();
        }

        void SaveKey() {
            if(indexNowKey==""){feedback.Text="Select Check again first.";return;}
            var picker=new SaveFileDialog{Title="Save the IndexNow file into your website's main folder",FileName=indexNowKey+".txt",Filter="IndexNow key file|*.txt"};
            if(projectPath!=""&&Directory.Exists(projectPath))picker.InitialDirectory=projectPath;
            if(picker.ShowDialog(this)!=true)return;
            File.WriteAllText(picker.FileName,indexNowKey);
            feedback.Text="Saved "+Path.GetFileName(picker.FileName)+". Keep this exact file name. It must be in the folder that holds your homepage (index.html) or in public/, so it opens at "+origin+"/"+indexNowKey+".txt. Publish your site, then select Check again.";
        }
    }
}
