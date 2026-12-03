using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace AgenticStudio {
    internal sealed class VercelDeployWindow : Window {
        sealed class Project {
            internal string Name, Id, Scope;
            public override string ToString() { return Name+" · "+Scope; }
        }

        readonly string folder, artifacts, suggested, blogPath, jobDirectory, siteDomain;
        readonly TextBlock connection, readiness, feedback, result;
        readonly TextBox resultUrl=new TextBox {IsReadOnly=true,TextWrapping=TextWrapping.Wrap};
        readonly ScrollViewer scroll;
        readonly ComboBox projects = new ComboBox { MinWidth=260, Margin=new Thickness(0,6,0,6) };
        readonly TextBox team = new TextBox { MaxLength=100, Padding=new Thickness(6), Margin=new Thickness(0,5,0,5) };
        readonly CheckBox productionConsent = new CheckBox { Content="Yes, update my real website now." };
        readonly RadioButton preview = new RadioButton { Content="Test link first · a private preview only you see", IsChecked=true };
        readonly RadioButton production = new RadioButton { Content="Live · update my real website" };
        readonly StackPanel connectControls = new StackPanel(), resultPanel = new StackPanel(), fixPanel = new StackPanel();
        readonly TextBox signupBox = new TextBox { Padding=new Thickness(7), Margin=new Thickness(0,4,0,6), MaxLength=500 };
        TextBlock fixText; Button fixButton; bool signupFix;
        readonly Button deploy, link, createProject, switchToPreview, reload, signIn, open, copy;
        readonly ProgressBar progress = new ProgressBar { Height=4, IsIndeterminate=true, Visibility=Visibility.Collapsed };
        Project linked;
        string deploymentUrl, loadedScope;
        bool matchingProject;
        bool busy, signedIn;

        internal VercelDeployWindow(string folder,string jobDirectory,string siteName,
            Func<string,Action,Button> button,Brush panel,Brush ink,Brush muted,Brush gold,Action login,string blogPath,string domain) {
            this.folder=folder;
            this.blogPath=String.IsNullOrWhiteSpace(blogPath)?"/blog/":blogPath;
            artifacts=Path.Combine(jobDirectory,"artifacts");
            this.jobDirectory=jobDirectory;
            siteDomain=domain??"";
            suggested=ProjectSlug((String.IsNullOrWhiteSpace(domain)?siteName:domain).Split('.')[0]);
            Title="Publish website";
            Width=660; Height=690; MinHeight=460;
            MaxHeight=SystemParameters.WorkArea.Height-35;
            WindowStartupLocation=WindowStartupLocation.CenterOwner;
            Background=panel;Foreground=ink;
            var body=new StackPanel { Margin=new Thickness(22) };
            scroll=new ScrollViewer { Content=body, VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
            Content=scroll;
            body.Children.Add(new TextBlock { Text="Publish "+siteName, FontSize=25, Foreground=ink, TextWrapping=TextWrapping.Wrap });
            body.Children.Add(Note("This publishes your website exactly as it is in the editor, including your saved edits. Make a test link first if you want to check it, then publish it live.",muted));

            body.Children.Add(Heading("1. Connect your Vercel project",gold));
            connection=Note("",ink);
            body.Children.Add(connection);
            var accountActions=new WrapPanel { Margin=new Thickness(0,4,0,4) };
            body.Children.Add(accountActions);
            signIn=button("Sign in to Vercel",delegate {
                login();
                connection.Text="Finish signing in with Vercel, then choose Check connection.";
            });
            accountActions.Children.Add(signIn);
            reload=button("Check connection",async delegate { await CheckConnection(); });
            reload.Margin=new Thickness(7,0,0,0);
            accountActions.Children.Add(reload);
            AutomationProperties.SetName(projects,"Existing Vercel project");
            connectControls.Children.Add(projects);
            link=button("Connect selected project",async delegate { await LinkSelected(); });
            link.HorizontalAlignment=HorizontalAlignment.Left;
            var projectActions=new WrapPanel();
            projectActions.Children.Add(link);
            createProject=button("Create project & preview",async delegate {
                if(!CanCreateProject)return;
                preview.IsChecked=true;
                await CreateProjectAndPreview();
            });
            createProject.Margin=new Thickness(7,0,0,0);
            createProject.Background=gold;createProject.Foreground=panel;
            projectActions.Children.Add(createProject);
            connectControls.Children.Add(projectActions);
            var alternate=new StackPanel();
            alternate.Children.Add(Note("If your project is on a different Vercel team, enter that team’s slug.",muted));
            AutomationProperties.SetName(team,"Vercel team slug");
            alternate.Children.Add(team);
            alternate.Children.Add(button("Load projects from team",async delegate { await CheckConnection(); }));
            connectControls.Children.Add(new Expander { Header="Project on another team?", Content=alternate, Margin=new Thickness(0,6,0,0) });
            body.Children.Add(connectControls);

            body.Children.Add(Heading("2. Choose where to deploy",gold));
            foreach(var target in new[]{preview,production}) {
                target.GroupName="VercelDeploymentTarget";
                target.Margin=new Thickness(0,6,0,6);
                target.Foreground=ink;
                body.Children.Add(target);
            }
            productionConsent.Foreground=ink;
            productionConsent.Margin=new Thickness(0,5,0,5);
            body.Children.Add(productionConsent);
            readiness=Note("",muted);
            body.Children.Add(readiness);
            // One-click fix for preview-only builds: real signup link + let search engines in.
            fixText=Note("",ink);
            fixPanel.Children.Add(fixText);
            fixPanel.Children.Add(signupBox);
            AutomationProperties.SetName(signupBox,"Your real sign-up link");
            fixButton=button("Fix it and get ready to publish",delegate { FixForProduction(); });
            fixButton.HorizontalAlignment=HorizontalAlignment.Left;
            fixButton.Background=gold; fixButton.Foreground=panel;
            fixPanel.Children.Add(fixButton);
            fixPanel.Margin=new Thickness(0,6,0,6);
            fixPanel.Visibility=Visibility.Collapsed;
            body.Children.Add(fixPanel);
            switchToPreview=button("Switch to Preview",delegate {preview.IsChecked=true;});
            switchToPreview.HorizontalAlignment=HorizontalAlignment.Left;
            switchToPreview.Margin=new Thickness(0,6,0,0);
            switchToPreview.Visibility=Visibility.Collapsed;
            body.Children.Add(switchToPreview);
            deploy=button("Create preview",async delegate { await Deploy(); });
            deploy.HorizontalAlignment=HorizontalAlignment.Left;
            deploy.Background=gold; deploy.Foreground=panel;
            deploy.Margin=new Thickness(0,8,0,8);
            body.Children.Add(deploy);
            body.Children.Add(progress);
            feedback=Note("",ink);
            AutomationProperties.SetName(feedback,"Deployment status");
            body.Children.Add(feedback);
            result=Note("",ink);
            result.FontWeight=FontWeights.SemiBold;
            resultPanel.Children.Add(result);
            AutomationProperties.SetName(resultUrl,"Vercel deployment URL");
            resultUrl.Margin=new Thickness(0,6,0,8);
            resultUrl.Padding=new Thickness(8);
            resultPanel.Children.Add(resultUrl);
            var resultActions=new WrapPanel();
            resultPanel.Children.Add(resultActions);
            open=button("Open deployment",delegate { if(deploymentUrl!=null)Process.Start(new ProcessStartInfo(deploymentUrl){UseShellExecute=true}); });
            copy=button("Copy link",delegate { if(deploymentUrl!=null){ Clipboard.SetText(deploymentUrl);feedback.Text="Deployment link copied."; } });
            copy.Margin=new Thickness(7,0,0,0);
            resultActions.Children.Add(open); resultActions.Children.Add(copy);
            body.Children.Insert(2,new Border {Child=resultPanel,BorderBrush=gold,BorderThickness=new Thickness(1),
                CornerRadius=new CornerRadius(5),Padding=new Thickness(12),Margin=new Thickness(0,12,0,0)});
            var close=button("Close",Close);
            close.HorizontalAlignment=HorizontalAlignment.Left;
            close.Margin=new Thickness(0,12,0,0);
            body.Children.Add(close);
            projects.SelectionChanged+=delegate { UpdateButtons(); };
            preview.Checked+=delegate { productionConsent.IsChecked=false; UpdateButtons(); ShowSavedResult(); };
            production.Checked+=delegate { productionConsent.IsChecked=false; UpdateButtons(); ShowSavedResult(); };
            productionConsent.Checked+=delegate { UpdateButtons(); };
            productionConsent.Unchecked+=delegate { UpdateButtons(); };
            Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e) { e.Cancel=busy; };
            Loaded+=async delegate { ShowSavedResult(); await CheckConnection(); };
            UpdateButtons();
        }

        static TextBlock Note(string value,Brush brush) {
            return new TextBlock { Text=value, Foreground=brush, TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,4,0,4) };
        }
        static TextBlock Heading(string value,Brush brush) {
            return new TextBlock { Text=value, Foreground=brush, FontSize=17, FontWeight=FontWeights.SemiBold, Margin=new Thickness(0,14,0,3) };
        }

        bool IsProduction { get { return production.IsChecked==true; } }
        bool CanCreateProject { get { return !busy&&signedIn&&linked==null&&
            !matchingProject&&SafeIdentifier(loadedScope)&&suggested!=""; } }
        string RecordPath { get { return Path.Combine(artifacts,IsProduction?"manual-deployment-production.json":"manual-deployment-preview.json"); } }
        void UpdateButtons() {
            preview.IsEnabled=production.IsEnabled=!busy;
            productionConsent.Visibility=IsProduction?Visibility.Visible:Visibility.Collapsed;
            productionConsent.IsEnabled=!busy;
            signIn.IsEnabled=reload.IsEnabled=!busy;
            connectControls.Visibility=linked==null&&signedIn?Visibility.Visible:Visibility.Collapsed;
            connectControls.IsEnabled=!busy;
            link.IsEnabled=!busy&&projects.SelectedItem!=null;
            createProject.IsEnabled=CanCreateProject;
            createProject.Visibility=matchingProject?Visibility.Collapsed:Visibility.Visible;
            progress.Visibility=busy?Visibility.Visible:Visibility.Collapsed;
            deploy.Content=IsProduction?"Publish live now":"Make a test link";
            deploy.IsEnabled=!busy&&linked!=null&&signedIn;
            switchToPreview.Visibility=Visibility.Collapsed;
            readiness.Text=linked==null?"Connect a project to continue.":
                IsProduction?"Publishing live updates your real website (Vercel project "+linked.Name+").":"A test link is a private copy for checking. Your real website does not change.";
            if(CanCreateProject&&!IsProduction)readiness.Text="Create project & preview will create "+suggested+" in "+loadedScope+".";
            if(IsProduction) {
                fixPanel.Visibility=Visibility.Collapsed;
                try { SiteEditor.CheckProduction(folder,blogPath); }
                catch(Exception error) {
                    readiness.Text=(linked==null?"":"Vercel is connected. ")+error.Message;
                    signupFix=error.Message.Contains("temporary signup link");
                    if(signupFix||error.Message.Contains("indexing directives")) {
                        readiness.Text=(linked==null?"":"Vercel is connected. ")+(signupFix
                            ?"This website was built as a private preview: its Sign up button opens a placeholder, and search engines are told to stay away."
                            :"This website is still marked \"don't show in search engines\" from its preview.");
                        fixText.Text=signupFix?"Paste your real sign-up link (it starts with https://). Agentic points every Sign up button to it, removes the preview notice and lets search engines in.":
                            "Agentic can remove the preview's \"don't show in search engines\" marks so Google can index your website.";
                        signupBox.Visibility=signupFix?Visibility.Visible:Visibility.Collapsed;
                        if(signupFix&&signupBox.Text=="")signupBox.Text=SavedSignupUrl();
                        fixButton.Content=signupFix?"Use this link and get ready to publish":"Let search engines index this website";
                        fixButton.IsEnabled=!busy;
                        fixPanel.Visibility=Visibility.Visible;
                    }
                    switchToPreview.Visibility=Visibility.Visible;
                    switchToPreview.IsEnabled=!busy;
                    deploy.IsEnabled=false;
                }
                deploy.IsEnabled=deploy.IsEnabled&&productionConsent.IsChecked==true;
            }
        }

        string SavedSignupUrl() {
            try { return Data.Get(Data.Read(Path.Combine(jobDirectory,"brief.json")),"signup_url"); } catch { return ""; }
        }

        void FixForProduction() {
            string url=null;
            if(signupFix) {
                url=signupBox.Text.Trim();
                Uri address;
                if(!Uri.TryCreate(url,UriKind.Absolute,out address)||address.Scheme!="https"||address.IsLoopback||address.UserInfo!=""||!address.Host.Contains(".")) {
                    fixText.Text="Enter the full sign-up link, starting with https:// (for example https://example.com/register).";
                    signupBox.Focus();
                    return;
                }
                url=address.AbsoluteUri;
            }
            int changed;
            var review=SiteEditor.MakeProductionReady(folder,url,out changed);
            if(url!=null) {
                try {
                    string briefFile=Path.Combine(jobDirectory,"brief.json");
                    var brief=Data.Read(briefFile); brief["signup_url"]=url; Data.Save(briefFile,brief);
                } catch { }
            }
            UpdateButtons();
            feedback.Text="Done: "+changed+" file(s) updated."+(review.Count>0
                ?" Please read these pages before publishing, because their text still mentions the preview: "+String.Join(", ",review)+" (Edit website)."
                :" Your website is ready to publish live.");
        }

        async Task CheckConnection() {
            if(busy)return;
            busy=true; signedIn=false; loadedScope=null; matchingProject=false;
            connection.Text="Checking your Vercel connection…"; UpdateButtons();
            try {
                string account=(await Task.Run(()=>Run("whoami",null,20000))).Trim();
                signedIn=true;
                linked=ReadBinding(folder);
                if(linked!=null) {
                    connection.Text="Connected to "+linked.Name+".";
                    return;
                }
                string scope=team.Text.Trim();
                if(scope!=""&&!SafeIdentifier(scope)) throw new InvalidOperationException("Enter a valid Vercel team slug.");
                string scopeArg=scope==""?"":" --scope "+scope;
                var list=await Task.Run(()=>RunCompatible(new[]{"project ls --json --limit 100","project ls --json","project ls --format json"},scopeArg,30000));
                var available=ReadProjects(list,out loadedScope);
                projects.ItemsSource=available;
                projects.SelectedItem=available.FirstOrDefault(project=>String.Equals(project.Name,suggested,StringComparison.OrdinalIgnoreCase));
                matchingProject=projects.SelectedItem!=null;
                connection.Text=(SafeIdentifier(account)?"Signed in as "+account+". ":"Signed in to Vercel. ")+
                    (matchingProject?"Connect the matching Vercel project.":"Connect an existing project, or create "+suggested+" in "+loadedScope+".");
            } catch(Exception error) { connection.Text=error.Message; }
            finally { busy=false;UpdateButtons(); }
        }

        async Task LinkSelected() {
            var selected=projects.SelectedItem as Project;
            if(busy||selected==null)return;
            busy=true; connection.Text="Connecting to "+selected.Name+"…";UpdateButtons();
            try {
                if(ReadBinding(folder)!=null)throw new InvalidOperationException("This folder is already connected. Use Check connection.");
                await Task.Run(()=>Run("link --project "+selected.Id+" --team "+selected.Scope+" --yes",folder,45000));
                var actual=ReadBinding(folder);
                if(actual==null||actual.Id!=selected.Id)throw new InvalidOperationException("Vercel did not confirm the selected project.");
                linked=actual;
                connection.Text="Connected to "+selected.Name+".";
            } catch(Exception error) { connection.Text=error.Message; }
            finally { busy=false;UpdateButtons(); }
        }

        async Task CreateProjectAndPreview() {
            if(!CanCreateProject)return;
            string scope=loadedScope;
            busy=true;
            feedback.Text="Creating "+suggested+" in "+scope+"…";
            UpdateButtons();
            try {
                if(ReadBinding(folder)!=null)throw new InvalidOperationException("This folder is already connected. Use Check connection.");
                await Task.Run(()=>Run("project add "+suggested+" --scope "+scope,null,45000));
                matchingProject=true;
                await Task.Run(()=>Run("link --project "+suggested+" --scope "+scope+" --yes",folder,45000));
                var actual=ReadBinding(folder);
                if(actual==null||!String.Equals(actual.Name,suggested,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The Vercel project connection could not be confirmed.");
                linked=actual;
                connection.Text="Connected to "+linked.Name+".";
            } catch(Exception error) {
                feedback.Text=error.Message+" Choose Check connection before retrying.";
                loadedScope=null;
            } finally {busy=false;UpdateButtons();}
            if(linked!=null)await Deploy();
        }

        async Task Deploy() {
            if(busy||linked==null||!signedIn)return;
            bool live=IsProduction,deployedLive=false;
            if(live&&productionConsent.IsChecked!=true)return;
            var project=linked;
            string record=RecordPath;
            ShowSavedResult();
            busy=true;feedback.Text=live?"Publishing to "+project.Name+"…":"Uploading and waiting for the preview build…";
            UpdateButtons();
            try {
                var actual=ReadBinding(folder);
                if(actual==null||actual.Id!=project.Id||actual.Scope!=project.Scope)
                    throw new InvalidOperationException("The project connection changed. Check the connection before deploying.");
                if(live)SiteEditor.CheckProduction(folder,blogPath);
                if(live&&siteDomain.Trim()!=""){ // the site's stable IndexNow key must ship with this deploy
                    string keyOrigin=siteDomain.Trim().StartsWith("http",StringComparison.OrdinalIgnoreCase)?siteDomain.Trim():"https://"+siteDomain.Trim();
                    await Task.Run(()=>Studio.RunSeoAgent("indexnow-key","--project",folder,"--origin",keyOrigin));
                    try { SchemaTools.RefreshAll(folder); SitePageField.RefreshCtas(folder); } catch { } // product/app cards in the current format (own heading, article width)
                    // Canonicals, complete sitemap with dates, robots.txt, homepage links to new posts and the blog feed.
                    await Task.Run(()=>Studio.RunSeoAgent(120000,"prepare-live","--job",jobDirectory,"--project",folder,"--origin",keyOrigin,"--blog-path",String.IsNullOrWhiteSpace(blogPath)?"/blog/":blogPath));
                    await Task.Run(()=>Studio.RunSeoAgent(90000,"google-prepare","--project",folder,"--origin",keyOrigin)); // lets Agentic add the site to the user's Search Console
                }
                string output=await Task.Run(()=>Run("deploy --yes --project "+project.Id+" --scope "+project.Scope+
                    (live?" --prod":""),folder,480000));
                string url=DeploymentUrl(output);
                ShowResult(live?"Your website is live":"Your test link is ready",url);
                scroll.ScrollToTop();
                feedback.Text=live?"Done. Open your website to check it.":"Open the test link to check your changes. When you are happy, choose Live and publish.";
                try {
                    Directory.CreateDirectory(artifacts);
                    Data.Save(record,new Dictionary<string,object>{{"status","ready"},{"target",live?"production":"preview"},
                        {"url",url},{"project",project.Name},{"project_id",project.Id},{"saved_at",DateTimeOffset.Now.ToString("o")}});
                } catch(Exception) { feedback.Text+=" The result could not be saved locally. Copy the link to keep it."; }
                deployedLive=live;
            } catch(Exception error) { feedback.Text=error.Message; }
            finally { busy=false;UpdateButtons(); }
            if(deployedLive)await SubmitToSearchEngines();
        }

        // Automatic indexing after a user-approved production deploy: live crawl check, then IndexNow + Google Search Console.
        async Task SubmitToSearchEngines() {
            if(!File.Exists(Path.Combine(jobDirectory,"brief.json")))return;
            string domain=siteDomain.Trim();
            if(domain==""){feedback.Text+=" Set the production domain in the brief to submit it to search engines automatically.";return;}
            if(!domain.StartsWith("http",StringComparison.OrdinalIgnoreCase))domain="https://"+domain;
            feedback.Text+=" Checking the live site and submitting it to search engines…";
            await Task.Run(()=>Studio.RunSeoAgent(600000,"runtime-index","--job",jobDirectory,"--project",folder,"--origin",domain,"--after-production-deploy"));
            try {
                var report=Data.Read(Path.Combine(artifacts,"indexing-runtime.json"));
                string status=Data.Get(report,"status");
                string summary=status=="submitted"?"Google and other search engines were told about your pages. Each search engine decides when to show them; check again in about a week under Google & search engines."
                    :status=="not_authorized"?"Search engine submission is turned off for this site."
                    :status=="blocked"?"Search engines were not notified because they could not open your live pages yet. Open Google & search engines in the main window to see why."
                    :status=="submission_failed"?"Your pages can be opened, but no search engine accepted them yet. Open Google & search engines in the main window for details (Google may need you to sign in under Setup)."
                    :"Indexing step finished: "+status+".";
                feedback.Text=feedback.Text.Replace(" Checking the live site and submitting it to search engines…","")+" "+summary;
            } catch(Exception) { feedback.Text+=" The indexing step did not save a result."; }
        }

        void ShowSavedResult() {
            ((Border)resultPanel.Parent).Visibility=Visibility.Collapsed;
            deploymentUrl=null;
            try {
                if(!File.Exists(RecordPath))return;
                var saved=Data.Read(RecordPath);
                string url=DeploymentUrl(Data.Get(saved,"url"));
                DateTimeOffset time;
                string when=DateTimeOffset.TryParse(Data.Get(saved,"saved_at"),out time)?" · "+time.ToLocalTime().ToString("g"):"";
                string savedProject=Data.Get(saved,"project");
                ShowResult("Last successful "+(IsProduction?"production deployment":"preview")+
                    (savedProject==""?"":" for "+savedProject)+when,url);
            } catch (Exception) { }
        }

        void ShowResult(string title,string url) {
            deploymentUrl=url;
            result.Text=title;
            resultUrl.Text=url;
            ((Border)resultPanel.Parent).Visibility=Visibility.Visible;
        }

        internal static string SavedUrl(string directory,string target) {
            string path=Path.Combine(directory,"artifacts","manual-deployment-"+target+".json");
            if(!File.Exists(path))return null;
            try {return DeploymentUrl(Data.Get(Data.Read(path),"url"));}
            catch(Exception) {return null;}
        }

        static bool SafeIdentifier(string value) {
            return value!=null&&Regex.IsMatch(value,@"\A[A-Za-z0-9][A-Za-z0-9_.-]{0,99}\z");
        }

        internal static bool ReuseWebsiteBinding(string directory,IEnumerable<string> candidates) {
            if(ReadBinding(directory)!=null)return false;
            var projects=candidates.Select(ReadBinding).Where(project=>project!=null)
                .GroupBy(project=>project.Id+"/"+project.Scope,StringComparer.Ordinal).Select(group=>group.First()).ToArray();
            if(projects.Length==0)return false;
            if(projects.Length>1)
                throw new InvalidOperationException("This website has multiple saved Vercel project connections. Open its existing builds and check which project serves the domain.");
            var selected=projects[0];
            string binding=Path.Combine(directory,".vercel","project.json");
            Directory.CreateDirectory(Path.GetDirectoryName(binding));
            var metadata=new Dictionary<string,object>{{"projectId",selected.Id},{"orgId",selected.Scope},{"projectName",selected.Name}};
            string json=new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(metadata);
            using(var file=new FileStream(binding,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using(var writer=new StreamWriter(file))writer.Write(json);
            return true;
        }

        static Project ReadBinding(string directory) {
            string path=Path.Combine(directory,".vercel","project.json");
            if(!File.Exists(path)) return null;
            var binding=Data.Read(path);
            string id=Data.Get(binding,"projectId"), scope=Data.Get(binding,"orgId"), name=Data.Get(binding,"projectName");
            if(!SafeIdentifier(id)||!id.StartsWith("prj_",StringComparison.Ordinal)||!SafeIdentifier(scope))
                throw new InvalidOperationException("The Vercel project link is incomplete. Check it before deploying.");
            return new Project { Name=name==""?id:name, Id=id, Scope=scope };
        }

        static string ProjectSlug(string name) {
            string slug=Regex.Replace(name.ToLowerInvariant(),@"[^a-z0-9]+","-").Trim('-');
            return slug.Length>64?slug.Substring(0,64).TrimEnd('-'):slug;
        }

        static List<Project> ReadProjects(string output,out string scope) {
            // Some Vercel versions print notices around the JSON; read only the JSON object.
            int start=(output??"").IndexOf('{'),end=(output??"").LastIndexOf('}');
            if(start<0||end<=start)throw new InvalidOperationException("Vercel did not return the project list. Close this window and reopen agenticPower to refresh the Vercel tool, then try again.");
            var data=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Dictionary<string,object>>(output.Substring(start,end-start+1));
            scope=Data.Get(data,"contextName");
            if(!SafeIdentifier(scope))throw new InvalidOperationException("Vercel did not identify the project team.");
            string teamScope=scope;
            return Data.Rows(data,"projects").Select(item=>new Project {Name=Data.Get(item,"name"),Id=Data.Get(item,"id"),Scope=teamScope})
                .Where(item=>SafeIdentifier(item.Id)&&item.Id.StartsWith("prj_",StringComparison.Ordinal)&&item.Name!="")
                .OrderBy(item=>item.Name,StringComparer.OrdinalIgnoreCase).ToList();
        }

        // Vercel may print other lines besides the deployment link; take the last line that is exactly a *.vercel.app link.
        static string DeploymentUrl(string output) {
            foreach(string line in (output??"").Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).Reverse()) {
                string candidate=Regex.Replace(line.Trim(),@"^(?:Production|Preview|Deployment|Inspect|Ready|✅)?[:\s]*","",RegexOptions.IgnoreCase);
                Uri url;
                if(Uri.TryCreate(candidate,UriKind.Absolute,out url)&&url.Scheme=="https"&&url.IsDefaultPort&&
                    url.UserInfo==""&&url.Host.EndsWith(".vercel.app",StringComparison.OrdinalIgnoreCase)&&url.AbsolutePath=="/"&&
                    url.Query==""&&url.Fragment==""&&!url.Host.StartsWith("vercel.app",StringComparison.OrdinalIgnoreCase))
                    return url.GetLeftPart(UriPartial.Authority);
            }
            throw new InvalidOperationException("Vercel did not send back the website link, so Agentic cannot confirm the publish. Open vercel.com → your project → Deployments to see whether it finished, then try again.");
        }

        // Vercel CLI versions differ in the options they accept. Try the preferred form first, then simpler ones.
        static string RunCompatible(string[] commands,string suffix,int timeout) {
            Exception last=null;
            foreach(string command in commands) {
                try { return Run(command+suffix,null,timeout); }
                catch(Exception error) {
                    last=error;
                    if(!System.Text.RegularExpressions.Regex.IsMatch(error.Message,"unknown or unexpected option|unknown option|unexpected argument|invalid option",System.Text.RegularExpressions.RegexOptions.IgnoreCase))throw;
                }
            }
            throw new InvalidOperationException("This PC's Vercel tool is too old for Agentic. Close this window and reopen agenticPower; it installs a current Vercel tool automatically. ("+last.Message+")");
        }

        static string Run(string command,string directory,int timeout) {
            var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cmd.exe"),
                "/d /v:off /c vercel.cmd "+command+" --no-color --non-interactive"+
                (directory==null?"":" --cwd \"%AGENTIC_VERCEL_FOLDER%\"")) {
                WorkingDirectory=Environment.SystemDirectory, UseShellExecute=false, CreateNoWindow=true,
                RedirectStandardOutput=true, RedirectStandardError=true
            };
            info.EnvironmentVariables["NODE_USE_SYSTEM_CA"]="1";
            info.EnvironmentVariables.Remove("VERCEL_ORG_ID");
            info.EnvironmentVariables.Remove("VERCEL_PROJECT_ID");
            if(directory!=null)info.EnvironmentVariables["AGENTIC_VERCEL_FOLDER"]=directory;
            using(var process=Process.Start(info)) {
                var stdout=new StringBuilder();
                var errors=new Queue<string>();
                process.OutputDataReceived+=delegate(object sender,DataReceivedEventArgs e) {
                    if(e.Data!=null&&stdout.Length<524288)stdout.AppendLine(e.Data);
                };
                process.ErrorDataReceived+=delegate(object sender,DataReceivedEventArgs e) {
                    if(e.Data==null)return;
                    if(errors.Count==12)errors.Dequeue();
                    errors.Enqueue(e.Data.Length>400?e.Data.Substring(0,400):e.Data);
                };
                process.BeginOutputReadLine();process.BeginErrorReadLine();
                if(!process.WaitForExit(timeout)) {
                    try { using(var kill=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"taskkill.exe"),
                        "/PID "+process.Id+" /T /F"){UseShellExecute=false,CreateNoWindow=true})) kill.WaitForExit(3000); }
                    catch(InvalidOperationException) { }
                    throw new InvalidOperationException("Vercel is taking longer than expected. Check its dashboard before retrying.");
                }
                process.WaitForExit();
                if(process.ExitCode==9009)throw new InvalidOperationException("Vercel CLI is missing. Install it, then reopen Agentic Studio.");
                if(process.ExitCode!=0) {
                    string detail=errors.LastOrDefault(line=>line.StartsWith("Error:",StringComparison.OrdinalIgnoreCase));
                    if(detail==null)detail="Vercel couldn’t complete this request. Check the connection and try again.";
                    if(!String.IsNullOrEmpty(info.EnvironmentVariables["VERCEL_TOKEN"]))
                        detail=detail.Replace(info.EnvironmentVariables["VERCEL_TOKEN"],"[redacted]");
                    throw new InvalidOperationException(detail);
                }
                return stdout.ToString();
            }
        }

        internal static string SelfCheck() {
            string scope;
            var projects=ReadProjects("{\"contextName\":\"existing-team\",\"projects\":[{\"name\":\"example\",\"id\":\"prj_Example\"},{\"name\":\"invalid\",\"id\":\"prj_x&exit\"}]}",out scope);
            var noisy=ReadProjects("Vercel CLI 39.1.0\n> Fetching projects\n{\"contextName\":\"old-cli\",\"projects\":[{\"name\":\"site\",\"id\":\"prj_Site\"}]}\n",out scope);
            if(noisy.Count!=1||scope!="old-cli")throw new Exception("Project list with notices around the JSON was not read.");
            var empty=ReadProjects("{\"contextName\":\"new-team\",\"projects\":[]}",out scope);
            if(empty.Count!=0||scope!="new-team"||ProjectSlug(" MagicJili & Blog ")!="magicjili-blog")
                throw new Exception("New project name or Vercel team detection failed.");
            if(projects.Count!=1||projects[0].Scope!="existing-team"||
                DeploymentUrl("https://example-build.vercel.app\n")!="https://example-build.vercel.app"||
                DeploymentUrl("Vercel CLI 48.1.0\nUploading...\nhttps://example-two.vercel.app\n")!="https://example-two.vercel.app")
                throw new Exception("Vercel project or URL parsing failed.");
            try { DeploymentUrl("Deployed to https://example.vercel.app/path then"); throw new Exception("Accepted a link inside other text."); }
            catch(InvalidOperationException) { }
            try { DeploymentUrl("https://vercel.app.example.org/"); }
            catch(InvalidOperationException) { return "PASS: Vercel project listing and deploy URL validation."; }
            throw new Exception("Accepted an invalid deployment URL.");
        }
    }
}
