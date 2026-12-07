using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace AgenticStudio {
    public static class Data {
        public static string StationName(string key){switch(key){case "dock":return "Intake";case "planning":return "Planning";case "research":return "Research";case "work":return "Production";case "review":return "Review";case "complete":return "Release";default:return "All stages";}}
        public static readonly string Root=AppDomain.CurrentDomain.BaseDirectory;
        static readonly JavaScriptSerializer Json=new JavaScriptSerializer{MaxJsonLength=4000000};
        public static Dictionary<string,object> Read(string file){return Json.Deserialize<Dictionary<string,object>>(File.ReadAllText(file));}
        public static string Get(Dictionary<string,object> d,string key){return d.ContainsKey(key)&&d[key]!=null?Convert.ToString(d[key]):"";}
        public static List<Dictionary<string,object>> Rows(Dictionary<string,object> d,string key){return ((IEnumerable)d[key]).Cast<object>().Select(x=>(Dictionary<string,object>)x).ToList();}
        public static void Save(string file,Dictionary<string,object> data){File.WriteAllText(file+".tmp",Json.Serialize(data),new UTF8Encoding(false));if(File.Exists(file))File.Replace(file+".tmp",file,null);else File.Move(file+".tmp",file);}
        public static string Queue(params string[] args){
            var info=new ProcessStartInfo("node.exe",Quote(Path.Combine(Root,"workflow.mjs"))+" "+String.Join(" ",args.Select(Quote))){WorkingDirectory=Root,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            using(var process=Process.Start(info)){string output=process.StandardOutput.ReadToEnd();string error=process.StandardError.ReadToEnd();if(!process.WaitForExit(15000)){process.Kill();throw new Exception("Queue operation timed out.");}if(process.ExitCode!=0)throw new Exception(error.Trim());return output;}
        }
        // Arguments are passed directly to Node, never through a command shell.
        public static string Quote(string value){var result=new StringBuilder("\"");int slashes=0;foreach(char c in value){if(c=='\\'){slashes++;continue;}if(c=='\"'){result.Append('\\',slashes*2+1);result.Append(c);slashes=0;continue;}result.Append('\\',slashes);slashes=0;result.Append(c);}result.Append('\\',slashes*2);result.Append('"');return result.ToString();}
        public static string Group(string id){int n=Int32.Parse(id);if(n==1)return "dock";if(n<=3)return "planning";if(n<=5)return "research";if(n<=8)return "work";if(n==9)return "review";return "complete";}
        public static string TaskGroup(Dictionary<string,object> task){string station=Get(task,"station");return station==""?Group(Get(task,"id")):station;}
        public static string TaskTitle(Dictionary<string,object> task){string title=Get(task,"title");int index;return title!=""?title:Int32.TryParse(Get(task,"id"),out index)&&index>0&&index<=Titles.Length?Titles[index-1]:Get(task,"agent");}
        public static string TaskDescription(Dictionary<string,object> task){string text=Get(task,"responsibility");int index;return text!=""?text:Int32.TryParse(Get(task,"id"),out index)&&index>0&&index<=Descriptions.Length?Descriptions[index-1]:"Read the assigned role instructions and prior handoffs.";}
        public static readonly string[] Titles={"Queue & intake","Planning","Project setup","SERP research","Site architecture","Content & snippets","Design & development","Technical SEO","Quality review","Release","Measurement"};
        public static readonly string[] Descriptions={"Understand the brief and collect the details needed to begin.","Define the scope, priorities, and acceptance checks.","Prepare the technology, workspace, and preview.","Research search intent and the current search landscape.","Map pages, primary queries, and internal links.","Write useful page content and accurate search snippets.","Build the responsive website and its interactions.","Verify crawlability, metadata, and structured data.","Review the actual site and verify the supporting evidence.","Prepare the release or verify an authorized deployment.","Measure actual search performance and plan improvements."};
    }
    public class Studio : Window {
        readonly Brush Bg=B("#242820"),Panel=B("#343A29"),Line=B("#8C754B"),Muted=B("#E0D4B7"),Ink=B("#FFF0D6"),Gold=B("#F1C277");
        readonly StackPanel overview = new StackPanel();
        readonly StackPanel inspector=new StackPanel(),activity=new StackPanel();
        readonly OfficeScene office;
        readonly ComboBox projects=new ComboBox();
        readonly ComboBox websiteBuilds=new ComboBox();
        readonly Expander websiteHistory=new Expander {Visibility=Visibility.Collapsed};
        readonly ScrollViewer taskScroll=new ScrollViewer { VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
        readonly TextBlock syncText=new TextBlock();
        readonly TextBlock villageSelection=new TextBlock();
        readonly TextBlock notice=new TextBlock();
        readonly DispatcherTimer timer=new DispatcherTimer();
        List<Dictionary<string,object>> tasks=new List<Dictionary<string,object>>();
        Dictionary<string,object> state,brief;
        WorkerWindow workerWindow; // the most recently opened one
        readonly Dictionary<string,WorkerWindow> workerWindows=new Dictionary<string,WorkerWindow>(StringComparer.OrdinalIgnoreCase);
        bool AnyWorkerBusy { get { return workerWindows.Values.Any(w=>w.Busy); } }
        string job="",fingerprint="",filter="all",websiteListSignature="",selectedAgent="",panelMode="";
        ColumnDefinition rightColumn;Border rightPanel;FrameworkElement websiteSelector;TextBlock panelTitle,websiteChipText,websiteProgressText;
        bool loading=false,taskToolsExpanded,detailsExpanded;
        public Studio(){
            Title="Agentic Studio";Background=Bg;Foreground=Ink;FontFamily=new FontFamily("Segoe UI");FontSize=12;
            Width=Math.Min(1540,SystemParameters.WorkArea.Width-50);Height=Math.Min(960,SystemParameters.WorkArea.Height-45);MinWidth=1080;MinHeight=700;WindowStartupLocation=WindowStartupLocation.CenterScreen;WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.CanResizeWithGrip;
            var outer=new Border{BorderBrush=Line,BorderThickness=new Thickness(1),Background=Bg};Content=outer;
            var layout=new Grid();layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(43)});layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(30)});outer.Child=layout;
            var title=new Grid{Background=B("#3C422D")};title.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});title.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            title.MouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e){if(e.ClickCount==2)WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;else if(e.LeftButton==MouseButtonState.Pressed)DragMove();};
            var titleText=T("◈   AGENTIC STUDIO",11,Ink);titleText.FontWeight=FontWeights.SemiBold;titleText.Margin=new Thickness(20,0,0,0);titleText.VerticalAlignment=VerticalAlignment.Center;title.Children.Add(titleText);
            var controls=new StackPanel{Orientation=Orientation.Horizontal};var min=Button("—",delegate{WindowState=WindowState.Minimized;});var max=Button("□",delegate{WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;});var close=Button("×",delegate{Close();});foreach(var b in new[]{min,max,close}){b.Width=43;b.Padding=new Thickness(0);b.Background=Brushes.Transparent;b.BorderThickness=new Thickness(0);controls.Children.Add(b);}Grid.SetColumn(controls,1);title.Children.Add(controls);layout.Children.Add(title);
            var body=new Grid();body.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(126)});body.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});rightColumn=new ColumnDefinition{Width=new GridLength(0)};body.ColumnDefinitions.Add(rightColumn);Grid.SetRow(body,1);layout.Children.Add(body);
            var rail=new StackPanel{Margin=new Thickness(10,24,10,0)};var railBorder=new Border{BorderBrush=Line,BorderThickness=new Thickness(0,0,1,0),Background=B("#2B3023"),Child=rail};body.Children.Add(railBorder);
            var logo=T("◆",28,Gold);logo.HorizontalAlignment=HorizontalAlignment.Center;logo.Margin=new Thickness(0,0,0,24);rail.Children.Add(logo);
            var center = new Grid();
            var workView = new ScrollViewer { Content = overview, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed };
            overview.Margin = new Thickness(28, 24, 28, 24);
            var village = new Grid { Margin = new Thickness(24) };
            village.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            village.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            village.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var heading = new StackPanel();
            var mapTitle = T("Office", 34, Ink);
            mapTitle.FontFamily = new FontFamily("Georgia");
            heading.Children.Add(mapTitle);
            var mapHint = T("Your AI team at work. Click a person to see their task. Drag people or furniture to move them, drag the floor to rotate, right-drag to pan, scroll to zoom, or drag the Camera onto an agent or room.", 13, Muted);
            mapHint.Margin = new Thickness(0, 8, 0, 14);
            heading.Children.Add(mapHint);
            office = new OfficeScene();
            office.ShowAgentCard = false;   // the agent's task opens in the task panel instead
            office.LayoutFile = Path.Combine(Data.Root, "desktop", "office-layout.json");   // moved furniture and panels
            office.AgentSelected += delegate(string role) {
                selectedAgent = role; filter = "all";
                OpenPanel(role == "" ? (panelMode == "agent" ? "" : panelMode) : "agent");
                Render(); taskScroll.ScrollToTop();
            };
            office.AgentDetails += delegate(string role) { string group = StationOf(role); if (group != "all") ShowStation(group); };
            var legend = new WrapPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12,0,0,16) };
            foreach (var entry in new[] { new[]{"#6fcf97","Working"}, new[]{"#f2b84b","Needs you"}, new[]{"#d9cfb6","Waiting"}, new[]{"#8fb8d8","Done"} }) {
                var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0,0,12,0) };
                item.Children.Add(new System.Windows.Shapes.Ellipse { Width = 9, Height = 9, Fill = B(entry[0]), Margin = new Thickness(0,0,5,0), VerticalAlignment = VerticalAlignment.Center });
                item.Children.Add(T(entry[1], 11, Muted));
                legend.Children.Add(item);
            }
            var villageHeader = new DockPanel { Margin = new Thickness(0,0,0,12) };
            var headerTools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12,0,0,16) };
            websiteChipText = T("No website yet", 12, Ink); websiteChipText.TextWrapping = TextWrapping.NoWrap; websiteChipText.MaxWidth = 230; websiteChipText.TextTrimming = TextTrimming.CharacterEllipsis;
            websiteProgressText = T("", 11, Muted); websiteProgressText.TextWrapping = TextWrapping.NoWrap; websiteProgressText.Margin = new Thickness(10,0,0,0); websiteProgressText.VerticalAlignment = VerticalAlignment.Center;
            var chipContent = new StackPanel { Orientation = Orientation.Horizontal };
            chipContent.Children.Add(new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Fill = Gold, Margin = new Thickness(0,0,8,0), VerticalAlignment = VerticalAlignment.Center });
            chipContent.Children.Add(websiteChipText);
            chipContent.Children.Add(websiteProgressText);
            var websiteChip = Button("", delegate { OpenWebsitePanel(); });
            websiteChip.Content = chipContent; websiteChip.Margin = new Thickness(0,0,8,0); websiteChip.ToolTip = "Show this website's details and tools";
            System.Windows.Automation.AutomationProperties.SetName(websiteChip, "Website details");
            headerTools.Children.Add(websiteChip);
            var menuButton = Button("☰   Menu", delegate { });
            System.Windows.Automation.AutomationProperties.SetName(menuButton, "Menu");
            var menu = new ContextMenu { Background = B("#2F3426"), Foreground = Ink, BorderBrush = Line, Padding = new Thickness(4) };
            Action<string,Action> addItem = delegate(string text, Action action) {
                var item = new MenuItem { Header = text, Foreground = Ink, Padding = new Thickness(10,7,18,7), FontSize = 12 };
                item.Click += delegate { try { action(); } catch (Exception error) { Popup.Show(this, error.Message, "Agentic Studio", MessageBoxButton.OK, MessageBoxImage.Warning); } };
                menu.Items.Add(item);
            };
            addItem("Website details and tools", OpenWebsitePanel);
            addItem("Start or watch the AI team", StartWork);
            addItem("Publish website", delegate { if (String.IsNullOrEmpty(job)) throw new Exception("Create a website first."); ShowDeployer(); });
            addItem("Edit website", delegate { if (String.IsNullOrEmpty(job) || !CanEditSite) throw new Exception("The website can be edited once the AI team has built it."); OpenSiteEditor(); });
            menu.Items.Add(new Separator { Background = Line });
            addItem("New website", delegate { EditBrief(true); });
            addItem("Setup", ShowSetup);
            menuButton.ContextMenu = menu;
            menuButton.Click += delegate { menu.PlacementTarget = menuButton; menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom; menu.IsOpen = true; };
            headerTools.Children.Add(menuButton);
            headerTools.Margin = new Thickness(12,0,0,0); headerTools.VerticalAlignment = VerticalAlignment.Center;
            heading.Children.Remove(mapTitle);
            var titleRow = new DockPanel();
            DockPanel.SetDock(headerTools,Dock.Right); titleRow.Children.Add(headerTools); titleRow.Children.Add(mapTitle);
            heading.Children.Insert(0, titleRow);
            villageHeader.Children.Add(heading);
            village.Children.Add(villageHeader);
            var viewport = new Border { Child = office, BorderBrush = Gold, BorderThickness = new Thickness(2),
                Padding = new Thickness(0), Background = Panel, CornerRadius = new CornerRadius(4), ClipToBounds = true };
            Grid.SetRow(viewport, 1);
            village.Children.Add(viewport);

            var mapActions = new WrapPanel();
            var commandBar = new Border { Child = mapActions, Background = Panel, BorderBrush = Line,
                BorderThickness = new Thickness(1), Padding = new Thickness(9,7,9,3), Margin = new Thickness(0,12,0,0),
                CornerRadius = new CornerRadius(4) };
            Grid.SetRow(commandBar, 2);
            village.Children.Add(commandBar);
            var allStages = Button("All stages", delegate { filter = "all"; selectedAgent = ""; office.SelectRole(""); Render(); taskScroll.ScrollToTop(); });
            var zoomOut = Button("Zoom out", delegate { office.SetZoom(office.ZoomPercent / 100 / 1.12); });
            var zoomIn = Button("Zoom in", delegate { office.SetZoom(office.ZoomPercent / 100 * 1.12); });
            var reset = Button("Reset view", delegate { office.ResetView(); });
            Button motion = null;
            motion = Button("Pause motion", delegate { office.ToggleMotion(); motion.Content = office.MotionEnabled ? "Pause motion" : "Resume motion"; });
            Button names = null;
            names = Button(office.ShowNames ? "Hide names" : "Show names", delegate { office.ShowNames = !office.ShowNames; });
            office.ViewChanged += delegate { names.Content = office.ShowNames ? "Hide names" : "Show names"; };
            foreach (var button in new[]{allStages, zoomOut, zoomIn, reset, motion, names}) {
                button.Margin = new Thickness(0, 0, 8, 4);
                mapActions.Children.Add(button);
            }
            var zoomLevel = T("100%", 13, Muted);
            zoomLevel.VerticalAlignment = VerticalAlignment.Center;
            System.Windows.Automation.AutomationProperties.SetAutomationId(zoomLevel,"VillageZoomStatus");
            mapActions.Children.Add(zoomLevel);
            var cameraLabel = T("", 13, Muted);
            cameraLabel.VerticalAlignment = VerticalAlignment.Center; cameraLabel.Margin = new Thickness(10,0,0,0);
            System.Windows.Automation.AutomationProperties.SetAutomationId(cameraLabel,"OfficeCameraStatus");
            mapActions.Children.Add(cameraLabel);
            villageSelection.Text="Showing all stages";
            villageSelection.Foreground=Gold;
            villageSelection.FontSize=13;
            villageSelection.VerticalAlignment=VerticalAlignment.Center;
            villageSelection.Margin=new Thickness(14,0,0,4);
            mapActions.Children.Add(villageSelection);
            legend.Margin = new Thickness(18,0,0,4); legend.VerticalAlignment = VerticalAlignment.Center;
            mapActions.Children.Add(legend);
            Action updateZoom = delegate {
                zoomLevel.Text = office.ZoomPercent.ToString("0") + "%";
                zoomOut.IsEnabled = office.ZoomPercent > 60.5;
                zoomIn.IsEnabled = office.ZoomPercent < 299.5;
                cameraLabel.Text = office.CameraView == "" ? "" : "Camera: " + office.CameraView;
            };
            office.ViewChanged += updateZoom;
            updateZoom();
            Button villageNav = null, overviewNav = null;
            Action<bool> showVillage = delegate(bool open) {
                workView.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
                village.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                villageNav.BorderBrush = open ? Gold : Line;
                overviewNav.BorderBrush = open ? Line : Gold;
                if (!open) { filter = "all"; selectedAgent = ""; office.SelectRole(""); OpenPanel("website"); Render(); }
                else if (panelMode == "website") OpenPanel("");
            };
            villageNav = Rail(rail, "Office", delegate { showVillage(true); });
            overviewNav = Rail(rail, "Overview", delegate { showVillage(false); });
            showVillage(true);
            var newTaskNav = Rail(rail, "New website", delegate { EditBrief(true); });
            newTaskNav.Background = Gold;
            newTaskNav.Foreground = Bg;
            Rail(rail, "AI worker", StartWork);
            Rail(rail, "Setup", ShowSetup);
            Grid.SetColumn(center, 1);
            body.Children.Add(center);
            center.Children.Add(workView);
            center.Children.Add(village);
            var right=new Border{Background=Panel,BorderBrush=Line,BorderThickness=new Thickness(1,0,0,0),Visibility=Visibility.Collapsed,RenderTransform=new TranslateTransform()};Grid.SetColumn(right,2);body.Children.Add(right);rightPanel=right;
            var rightGrid=new Grid();rightGrid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});rightGrid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});rightGrid.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});right.Child=rightGrid;
            var panelHead=new DockPanel{Background=B("#2F3426"),Height=46};
            var closePanel=Button("×",delegate{ClosePanel();});closePanel.FontSize=16;closePanel.Width=46;closePanel.Padding=new Thickness(0);closePanel.Background=Brushes.Transparent;closePanel.BorderThickness=new Thickness(0);closePanel.ToolTip="Close";
            System.Windows.Automation.AutomationProperties.SetName(closePanel,"Close panel");
            DockPanel.SetDock(closePanel,Dock.Right);panelHead.Children.Add(closePanel);
            panelTitle=T("",11,Muted);panelTitle.FontWeight=FontWeights.SemiBold;panelTitle.VerticalAlignment=VerticalAlignment.Center;panelTitle.Margin=new Thickness(23,0,0,0);panelHead.Children.Add(panelTitle);
            rightGrid.Children.Add(panelHead);
            var selector=new StackPanel{Margin=new Thickness(23,18,23,17)};websiteSelector=selector;Grid.SetRow(selector,1);
            selector.Children.Add(T("Your website",14,Ink));
            ConfigureWebsitePicker(projects,"Select a website");
            selector.Children.Add(projects);
            var historyContent=new StackPanel();
            historyContent.Children.Add(T("Every task for a domain works on the same website. Pick a task to see its progress.",11,Muted));
            ConfigureWebsitePicker(websiteBuilds,"Build or deployment history");
            historyContent.Children.Add(websiteBuilds);
            websiteHistory.Header="Tasks for this website";
            websiteHistory.Content=historyContent;
            websiteHistory.Foreground=Ink;
            websiteHistory.Margin=new Thickness(0,10,0,0);
            projects.SelectionChanged+=delegate {
                var selected=projects.SelectedItem as ComboBoxItem;
                if(loading||selected==null)return;
                SelectWebsiteJob(PreferredWebsiteJob((List<WebsiteJob>)selected.Tag).Id);
            };
            websiteBuilds.SelectionChanged+=delegate {
                var selected=websiteBuilds.SelectedItem as ComboBoxItem;
                if(!loading&&selected!=null)SelectWebsiteJob((string)selected.Tag);
            };
            selector.Children.Add(websiteHistory);
            rightGrid.Children.Add(selector);
            taskScroll.Content=inspector;Grid.SetRow(taskScroll,2);rightGrid.Children.Add(taskScroll);inspector.Margin=new Thickness(23,0,23,25);
            OpenPanel(village.Visibility==Visibility.Visible?"":"website");
            var status=new Grid{Background=B("#2B3023")};status.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});status.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});Grid.SetRow(status,2);layout.Children.Add(status);var statusText=T("●  Saved on this computer  ·  Updates automatically",9,B("#D5BB84"));statusText.VerticalAlignment=VerticalAlignment.Center;statusText.Margin=new Thickness(18,0,0,0);status.Children.Add(statusText);syncText.Foreground=Muted;syncText.FontSize=9;syncText.VerticalAlignment=VerticalAlignment.Center;syncText.Margin=new Thickness(0,0,17,0);Grid.SetColumn(syncText,1);status.Children.Add(syncText);
            timer.Interval=TimeSpan.FromSeconds(2);timer.Tick+=delegate{Refresh(false);};Loaded+=delegate{Refresh(true);timer.Start();if(Environment.GetCommandLineArgs().Length<=1)Prerequisites.EnsureAll(this);};Closed+=delegate{timer.Stop();};Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e){if(AnyWorkerBusy){var busyWindow=workerWindows.Values.First(w=>w.Busy);e.Cancel=true;busyWindow.Show();busyWindow.Activate();Popup.Show(this,"An agent is working. Pause after the current agent or stop the worker before closing the app.","AI worker active");}};
        }
        string StationOf(string role){var task=tasks.FirstOrDefault(t=>Data.Get(t,"agent")==role&&Data.Get(t,"status")=="running")??tasks.FirstOrDefault(t=>Data.Get(t,"agent")==role&&Data.Get(t,"status")!="done")??tasks.LastOrDefault(t=>Data.Get(t,"agent")==role);return task==null?"all":Data.TaskGroup(task);}
        static SolidColorBrush B(string value){return new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));}
        TextBlock T(string value,double size,Brush color){return new TextBlock{Text=value,FontSize=size,Foreground=color,TextWrapping=TextWrapping.Wrap};}
        TextBlock Eyebrow(string value){return T(value,10,Muted);}
        Button Button(string title,Action action){
            var b=new Button{Content=title,Foreground=Ink,Background=B("#484831"),BorderBrush=Line,BorderThickness=new Thickness(1),Padding=new Thickness(13,9,13,9),Cursor=Cursors.Hand,FontSize=11};
            var template=new ControlTemplate(typeof(Button));var border=new FrameworkElementFactory(typeof(Border));border.SetValue(Border.CornerRadiusProperty,new CornerRadius(5));border.SetBinding(Border.BackgroundProperty,new System.Windows.Data.Binding("Background"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)});border.SetBinding(Border.BorderBrushProperty,new System.Windows.Data.Binding("BorderBrush"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)});border.SetBinding(Border.BorderThicknessProperty,new System.Windows.Data.Binding("BorderThickness"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)});var content=new FrameworkElementFactory(typeof(ContentPresenter));content.SetValue(ContentPresenter.HorizontalAlignmentProperty,HorizontalAlignment.Center);content.SetValue(ContentPresenter.VerticalAlignmentProperty,VerticalAlignment.Center);content.SetBinding(ContentPresenter.MarginProperty,new System.Windows.Data.Binding("Padding"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)});border.AppendChild(content);template.VisualTree=border;var focus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
            focus.Setters.Add(new Setter(Border.BorderBrushProperty, Gold, "ButtonFrame"));
            focus.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(1), "ButtonFrame"));
            border.Name = "ButtonFrame";
            template.Triggers.Add(focus);
            b.Template=template;
            b.MouseEnter+=delegate{b.Opacity=.8;};b.MouseLeave+=delegate{b.Opacity=b.IsEnabled?1:.4;};b.IsEnabledChanged+=delegate{b.Opacity=b.IsEnabled?1:.4;};b.Click+=delegate{try{action();}catch(Exception error){Popup.Show(this,error.Message,"Agentic Studio",MessageBoxButton.OK,MessageBoxImage.Warning);}};return b;
        }
        Button Rail(StackPanel parent, string label, Action action)
        {
            var button = Button(label, action);
            button.FontSize = 13;
            button.MinHeight = 40;
            button.Margin = new Thickness(0, 0, 0, 7);
            parent.Children.Add(button);
            return button;
        }
        Button Primary(string label, Action action)
        {
            var button = Button(label, action);
            button.Background = Gold;
            button.Foreground = Bg;
            button.FontSize = 14;
            button.FontWeight = FontWeights.SemiBold;
            button.HorizontalAlignment = HorizontalAlignment.Left;
            return button;
        }
        void RenderOverview(Dictionary<string, object> current, int done, int running, int failed)
        {
            overview.Children.Clear();
            var heading = T("Website workspace", 32, Ink);
            heading.FontFamily = new FontFamily("Georgia");
            heading.FontWeight = FontWeights.SemiBold;
            heading.Margin = new Thickness(0, 0, 0, 18);
            overview.Children.Add(heading);

            string status = current == null ? "" : Data.Get(current, "status");
            var next = new StackPanel();
            next.Children.Add(T(state == null ? "Create your first website task" : ProjectName(state), 23, Ink));
            string detail = state == null ? "Enter your website name, topic, and offer to get started." :
                current == null ? "All stages are complete. Review the saved deliverables in your task folder." :
                status == "failed" ? Data.Get(current, "failure") :
                Data.TaskTitle(current) + (status == "running" ? " is running." : " is ready to start.");
            var description = T(detail, 14, Muted);
            description.Margin = new Thickness(0, 10, 0, 16);
            next.Children.Add(description);
            next.Children.Add(state == null ? Primary("Create task", delegate { EditBrief(true); }) :
                current == null ? Primary("Open task folder", OpenFolder) :
                status == "failed" ? Primary("Review and retry", Retry) : Primary("Open AI worker", StartWork));
            overview.Children.Add(Card(next, Line));
            if (state == null) return;

            var counts = T(done + " of " + tasks.Count + " complete  |  " + running + " running  |  " + failed + " need attention", 14, Muted);
            counts.Margin = new Thickness(0, 8, 0, 10);
            overview.Children.Add(counts);
            var progress = new ProgressBar { Maximum = tasks.Count, Value = done, Height = 6, Foreground = Gold, Background = Line };
            System.Windows.Automation.AutomationProperties.SetName(progress, "Workflow progress");
            overview.Children.Add(progress);
            var title = T("Workflow stages", 19, Ink);
            title.Margin = new Thickness(0, 20, 0, 12);
            overview.Children.Add(title);
            foreach (var task in tasks)
            {
                string stageStatus = Data.Get(task, "status");
                var row = new DockPanel();
                var label = T(stageStatus == "failed" ? "Needs attention" : stageStatus == "running" ? "Running" : stageStatus == "done" ? "Complete" : "Queued",
                    12, stageStatus == "failed" ? Gold : stageStatus == "done" ? B("#a7d6bb") : Muted);
                label.Margin = new Thickness(14, 0, 0, 0);
                DockPanel.SetDock(label, Dock.Right);
                row.Children.Add(label);
                row.Children.Add(T(Data.TaskTitle(task), 14, Ink));
                overview.Children.Add(Card(row, task == current ? Gold : Line));
            }
        }
        void ShowSetup()
        {
            var window = new Window {
                Title = "Setup - Agentic Studio", Owner = this, Width = 560, SizeToContent = SizeToContent.Height,
                MaxHeight = SystemParameters.WorkArea.Height - 35,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Panel, Foreground = Ink
            };
            var panel = new StackPanel { Margin = new Thickness(26) };
            window.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            panel.Children.Add(T("Setup", 26, Ink));
            var intro = T("Do these once. A green tick means that part is ready.", 13, Muted);
            intro.Margin = new Thickness(0, 6, 0, 0);
            panel.Children.Add(intro);
            var runtime = new StackPanel();
            runtime.Children.Add(T("1.  App helper (Node.js)", 17, Ink));
            var result = T("Checking Node.js...", 14, Muted);
            result.Margin = new Thickness(0, 8, 0, 12);
            runtime.Children.Add(result);
            var runtimeActions = new WrapPanel();
            runtime.Children.Add(runtimeActions);
            Action check = null;
            var recheck = Button("Check again", delegate { if (check != null) check(); });
            runtimeActions.Children.Add(recheck);
            var download = Button("Install automatically", delegate { Prerequisites.EnsureAll(window, true, delegate { if (check != null) check(); }); });
            download.Margin = new Thickness(8, 0, 0, 0);
            runtimeActions.Children.Add(download);
            var runtimeCard = Card(runtime, Line);
            runtimeCard.Margin = new Thickness(0, 18, 0, 12);
            panel.Children.Add(runtimeCard);

            var engine = new StackPanel();
            engine.Children.Add(T("2.  AI account (ChatGPT)", 17, Ink));
            var instructions = T("The AI team runs on your ChatGPT account. Open the AI worker and sign in once; it remembers you.", 14, Muted);
            instructions.Margin = new Thickness(0, 8, 0, 12);
            engine.Children.Add(instructions);
            var openWorker = Primary("Open AI worker", delegate { window.Close(); StartWork(); });
            engine.Children.Add(openWorker);
            panel.Children.Add(Card(engine, Line));
            panel.Children.Add(IndexingSetupCard());
            var close = Button("Close", delegate { window.Close(); });
            close.IsCancel = true;
            close.HorizontalAlignment = HorizontalAlignment.Right;
            panel.Children.Add(close);

            check = async delegate {
                recheck.IsEnabled = false;
                openWorker.IsEnabled = false;
                result.Text = "Checking Node.js...";
                string version = await System.Threading.Tasks.Task.Run(new Func<string>(CheckNode));
                result.Text = version == null ? "✖  Not installed yet. Select Install automatically; agenticPower downloads and sets it up for you (no admin needed)." : "✔  Ready (" + version + ")";
                result.Foreground = version == null ? Gold : B("#99c2a8");
                download.Visibility = version == null ? Visibility.Visible : Visibility.Collapsed;
                openWorker.IsEnabled = version != null;
                recheck.IsEnabled = true;
            };
            window.Loaded += delegate { check(); };
            window.ShowDialog();
        }
        // Search engine indexing: IndexNow is automatic; Google is one "Sign in with Google" click per user.
        static Process googleSignIn;
        static bool googleSignInCancelled;
        UIElement IndexingSetupCard()
        {
            var box = new StackPanel();
            box.Children.Add(T("3.  Search engines (optional)", 17, Ink));
            var auto = T("✔  Bing, Yandex, Naver, Seznam and Yep: automatic. No account needed.", 13, Ink);
            auto.Margin = new Thickness(0, 8, 0, 4);
            box.Children.Add(auto);
            var google = T("Google: checking…", 13, Ink);
            google.Margin = new Thickness(0, 0, 0, 10);
            box.Children.Add(google);
            var hint = T("Opens your browser. Choose the Google account you use for your websites and select Allow. After that, every site you publish to production is added to your Google Search Console and submitted automatically.", 12, Muted);
            hint.Margin = new Thickness(0, 8, 0, 6);
            var row = new WrapPanel();
            Button signIn = null, cancel = null, check = null, signOut = null;
            Action<string> mode = null;
            Action refresh = null;
            Action<string> show = delegate(string output) {
                Dictionary<string, object> data = null;
                try { data = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(output); } catch { }
                var g = data != null && data.ContainsKey("google") ? data["google"] as Dictionary<string, object> : null;
                if (g == null) { google.Text = "Google: " + FriendlyGoogleError(output.Trim()); mode("signed-out"); return; }
                bool connected = true.Equals(g.ContainsKey("connected") ? g["connected"] : null);
                bool available = true.Equals(g.ContainsKey("sign_in_available") ? g["sign_in_available"] : null);
                string email = Data.Get(g, "email"), error = Data.Get(g, "error");
                int sites = g.ContainsKey("properties") && g["properties"] is IEnumerable ? ((IEnumerable)g["properties"]).Cast<object>().Count() : 0;
                if (connected && error == "") google.Text = "✔  Google: connected as " + email + (sites > 0 ? " · " + sites + " site" + (sites == 1 ? "" : "s") + " in your Search Console." : ".");
                else if (connected) google.Text = "Google: connected as " + email + ", but " + FriendlyGoogleError(error);
                else google.Text = available ? "Google: not connected yet." : "Google: Sign in with Google is not enabled in this build yet. Use Advanced below.";
                signIn.IsEnabled = available;
                mode(connected ? "signed-in" : "signed-out");
            };
            mode = delegate(string state) {
                bool waiting = state == "waiting", inside = state == "signed-in";
                signIn.Visibility = !waiting && !inside ? Visibility.Visible : Visibility.Collapsed;
                cancel.Visibility = waiting ? Visibility.Visible : Visibility.Collapsed;
                check.Visibility = waiting ? Visibility.Collapsed : Visibility.Visible;
                signOut.Visibility = inside ? Visibility.Visible : Visibility.Collapsed;
                hint.Visibility = inside ? Visibility.Collapsed : Visibility.Visible;
            };
            refresh = async delegate {
                if (googleSignIn != null) { google.Text = "Waiting for you to finish signing in with Google in your browser…"; mode("waiting"); return; }
                google.Text = "Google: checking…";
                show(await System.Threading.Tasks.Task.Run(new Func<string>(() => RunSeoAgent("status"))));
            };
            signIn = Primary("Sign in with Google", async delegate {
                if (googleSignIn != null) return;
                google.Text = "Waiting for you to finish signing in with Google in your browser…";
                mode("waiting");
                string result = await System.Threading.Tasks.Task.Run(new Func<string>(RunGoogleSignIn));
                if (!result.TrimStart().StartsWith("{")) { google.Text = "Google: " + FriendlyGoogleError(result.Trim()); mode("signed-out"); return; }
                refresh();
            });
            cancel = Button("Cancel", delegate {
                googleSignInCancelled = true;
                try { if (googleSignIn != null && !googleSignIn.HasExited) googleSignIn.Kill(); } catch { }
            });
            check = Button("Check again", delegate { refresh(); });
            signOut = Button("Sign out", async delegate {
                if (Popup.Show("Disconnect Google from Agentic Studio on this computer? Your websites and Search Console are not changed.", "Sign out of Google", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                google.Text = "Signing out…";
                await System.Threading.Tasks.Task.Run(new Func<string>(() => RunSeoAgent("google-logout")));
                refresh();
            });
            foreach (var b in new[] { signIn, cancel, check, signOut }) { b.Margin = new Thickness(0, 0, 8, 6); row.Children.Add(b); }
            box.Children.Add(row);
            box.Children.Add(hint);
            var advanced = new StackPanel();
            advanced.Children.Add(T("For agencies or automation: connect a Google service-account key instead of signing in.", 12, Muted));
            var keyButton = Button("Use a service-account key…", async delegate {
                var picker = new Microsoft.Win32.OpenFileDialog { Title = "Select the service-account JSON key", Filter = "Google service-account key|*.json", CheckFileExists = true };
                if (picker.ShowDialog() != true) return;
                string file = picker.FileName;
                google.Text = "Connecting…";
                await System.Threading.Tasks.Task.Run(new Func<string>(() => RunSeoAgent("setup", "--key-file", file)));
                refresh();
            });
            keyButton.HorizontalAlignment = HorizontalAlignment.Left;
            keyButton.Margin = new Thickness(0, 6, 0, 0);
            advanced.Children.Add(keyButton);
            box.Children.Add(new Expander { Header = "Advanced", Content = advanced, Foreground = Muted, Margin = new Thickness(0, 4, 0, 0) });
            mode("signed-out");
            box.Loaded += delegate { refresh(); };
            return Card(box, Line);
        }
        // One sign-in at a time; Cancel stops the waiting browser hand-off.
        static string RunGoogleSignIn()
        {
            googleSignInCancelled = false;
            try {
                var info = new ProcessStartInfo("node.exe", Data.Quote(Path.Combine(Data.Root, "lib", "seo-agent.mjs")) + " google-login") {
                    WorkingDirectory = Data.Root, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
                };
                googleSignIn = Process.Start(info);
                var stdout = googleSignIn.StandardOutput.ReadToEndAsync(); var stderr = googleSignIn.StandardError.ReadToEndAsync();
                if (!googleSignIn.WaitForExit(330000)) { try { googleSignIn.Kill(); } catch { } return "Sign-in timed out. Select Sign in with Google to try again."; }
                if (googleSignInCancelled) return "Sign-in cancelled.";
                string err = stderr.Result.Replace("Opening Google sign-in in your browser…", "").Trim();
                return googleSignIn.ExitCode == 0 ? stdout.Result : (err != "" ? err : stdout.Result);
            } catch (Exception error) { return error.Message; }
            finally { googleSignIn = null; }
        }
        static string FriendlyGoogleError(string error)
        {
            if (error.Contains("has not been used in project") || error.Contains("it is disabled"))
                return "Google services for this app are not turned on yet. Publisher: enable Google Search Console API and Site Verification API in Google Cloud, wait a few minutes, then select Check again.";
            if (error.Contains("Sign in with Google again") || error.Contains("invalid_grant"))
                return "your Google sign-in expired. Select Sign in with Google again.";
            if (error.Contains("fetch failed") || error.Contains("ENOTFOUND") || error.Contains("ETIMEDOUT"))
                return "Agentic can't reach Google. Check your internet connection and select Check again.";
            if (error.Contains("access_denied") || error.Contains("cancelled")) return "Sign-in was cancelled.";
            return error;
        }
        internal static string RunSeoAgent(params string[] args) { return RunSeoAgent(60000, args); }
        internal static string RunSeoAgent(int timeout, params string[] args)
        {
            try {
                var info = new ProcessStartInfo("node.exe", Data.Quote(Path.Combine(Data.Root, "lib", "seo-agent.mjs")) + " " + String.Join(" ", args.Select(Data.Quote))) {
                    WorkingDirectory = Data.Root, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
                };
                using (var process = Process.Start(info)) {
                    var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
                    if (!process.WaitForExit(timeout)) { process.Kill(); return "Timed out contacting search engines."; }
                    return process.ExitCode == 0 ? stdout.Result : (stderr.Result.Trim() != "" ? stderr.Result : stdout.Result);
                }
            } catch (Exception error) { return error.Message; }
        }
        static string CheckNode()
        {
            try
            {
                var info = new ProcessStartInfo("node.exe", "--version") {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
                };
                using (var process = Process.Start(info))
                {
                    if (!process.WaitForExit(4000))
                    {
                        process.Kill();
                        return null;
                    }
                    string output = process.StandardOutput.ReadToEnd().Trim();
                    Version version;
                    return process.ExitCode == 0 && Version.TryParse(output.TrimStart('v'), out version) && version.Major >= 18 ? output : null;
                }
            }
            catch (System.ComponentModel.Win32Exception) { return null; }
            catch (InvalidOperationException) { return null; }
        }
        string JobDirectory {get {return Path.Combine(Data.Root,"jobs",job);}}
        const string DeletedTaskMarker=".deleted-task";
        string ProjectName(Dictionary<string,object> d){string n=Data.Get(d,"project_name");return n=="Replace with your website name"?"Your first website":n;}

        sealed class WebsiteJob {
            internal string Id, Name, Domain;
        }

        void ConfigureWebsitePicker(ComboBox picker,string label) {
            System.Windows.Automation.AutomationProperties.SetName(picker,label);
            picker.Margin=new Thickness(0,8,0,0);
            picker.Padding=new Thickness(10,8,10,8);
            picker.Background=B("#484831");
            picker.Foreground=Ink;
            picker.BorderBrush=Line;
            picker.FontSize=12;
        }

        void SelectWebsiteJob(string id) {
            job=id;
            filter="all";
            fingerprint="";
            Refresh(true);
        }

        static string WebsiteDomain(Dictionary<string,object> brief) {
            foreach(string value in new[]{Data.Get(brief,"domain"),Data.Get(brief,"existing_site")}) {
                string input=value.Trim();
                Uri url;
                if(input==""||!Uri.TryCreate(input.Contains("://")?input:"https://"+input,UriKind.Absolute,out url)||
                    (url.Scheme!="https"&&url.Scheme!="http")||url.HostNameType!=UriHostNameType.Dns||
                    !url.Host.Contains(".")||url.UserInfo!="")continue;
                string host=url.IdnHost.TrimEnd('.').ToLowerInvariant();
                return host.StartsWith("www.",StringComparison.Ordinal)?host.Substring(4):host;
            }
            return "";
        }

        static WebsiteJob PreferredWebsiteJob(List<WebsiteJob> jobs) {
            return jobs.FirstOrDefault(item=>!item.Id.StartsWith("deploy-",StringComparison.OrdinalIgnoreCase))??jobs[0];
        }

        void PopulateWebsitePickers(List<WebsiteJob> valid) {
            loading=true;
            projects.Items.Clear();
            websiteBuilds.Items.Clear();
            if(!valid.Any(item=>item.Id==job))job="";
            var groups=valid.GroupBy(item=>item.Domain==""?"job:"+item.Id:item.Domain).Select(group=>group.ToList()).ToList();
            if(job==""&&groups.Count>0)job=PreferredWebsiteJob(groups[0]).Id;
            foreach(var group in groups) {
                var first=group[0];
                var option=new ComboBoxItem {Content=first.Domain==""?first.Name:first.Domain,Tag=group,Foreground=Ink};
                projects.Items.Add(option);
                if(!group.Any(item=>item.Id==job))continue;
                projects.SelectedItem=option;
                if(group.Count>1)foreach(var item in group) {
                    var build=new ComboBoxItem {Content=item.Name,Tag=item.Id,Foreground=Ink};
                    websiteBuilds.Items.Add(build);
                    if(item.Id==job)websiteBuilds.SelectedItem=build;
                }
            }
            websiteHistory.Visibility=websiteBuilds.Items.Count>1?Visibility.Visible:Visibility.Collapsed;
            loading=false;
        }

        List<WebsiteJob> ReadWebsiteJobs() {
            string directory=Path.Combine(Data.Root,"jobs");
            if(!Directory.Exists(directory))Directory.CreateDirectory(directory);
            var folders=Directory.GetDirectories(directory).Where(path=>File.Exists(Path.Combine(path,"state.json"))&&
                !File.Exists(Path.Combine(path,DeletedTaskMarker))).OrderByDescending(Directory.GetCreationTimeUtc);
            var valid=new List<WebsiteJob>();
            foreach(string folder in folders) {
                try {
                    var record=Data.Read(Path.Combine(folder,"state.json"));
                    var savedBrief=Data.Read(Path.Combine(folder,"brief.json"));
                    valid.Add(new WebsiteJob {Id=Path.GetFileName(folder),Name=ProjectName(record),Domain=WebsiteDomain(savedBrief)});
                } catch {}
            }
            return valid;
        }

        void Refresh(bool force){
            try{
                var valid=ReadWebsiteJobs();
                string ids=String.Join("|",valid.Select(item=>item.Id+"\n"+item.Domain+"\n"+item.Name));
                if(force||ids!=websiteListSignature) {
                    PopulateWebsitePickers(valid);
                    websiteListSignature=ids;
                }
                if(String.IsNullOrEmpty(job)){state=null;brief=null;fingerprint="";if(websiteChipText!=null){websiteChipText.Text="No website yet";websiteProgressText.Text="";}office.Update(new List<OfficeTask>());RenderOverview(null,0,0,0);inspector.Children.Clear();inspector.Children.Add(T("No tasks yet.",22,Ink));inspector.Children.Add(T("Create a task to begin your website workflow.",12,Muted));inspector.Children.Add(Button("＋  New task",delegate{EditBrief(true);}));return;}
                string stateFile=Path.Combine(JobDirectory,"state.json"),briefFile=Path.Combine(JobDirectory,"brief.json");string eventsFile=Path.Combine(JobDirectory,"worker-events.jsonl");string signature=(selectedAgent!=""&&File.Exists(eventsFile)?new FileInfo(eventsFile).Length.ToString():"")+File.ReadAllText(stateFile)+File.ReadAllText(briefFile)+String.Join("|",Directory.GetFiles(Path.Combine(JobDirectory,"artifacts")).Select(p=>p+File.GetLastWriteTimeUtc(p).Ticks));
                if(force||signature!=fingerprint){state=Data.Read(stateFile);brief=Data.Read(briefFile);tasks=Data.Rows(state,"tasks");fingerprint=signature;Render();}
                syncText.Text="Up to date · "+DateTime.Now.ToString("HH:mm");
            }catch(Exception error){loading=false;syncText.Text="Could not refresh: "+error.Message;}
        }
        void Rule(StackPanel parent){parent.Children.Add(new Border{Height=1,Background=Line,Margin=new Thickness(0,18,0,18)});}
        Border Card(UIElement content,Brush border){return new Border{Background=B("#3A402D"),BorderBrush=border,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(3),Padding=new Thickness(14),Margin=new Thickness(0,0,0,12),Child=content};}
        void Render(){
            if(state==null)return;
            int done=tasks.Count(t=>Data.Get(t,"status")=="done"),running=tasks.Count(t=>Data.Get(t,"status")=="running"),failed=tasks.Count(t=>Data.Get(t,"status")=="failed");
            var stationStates=tasks.GroupBy(t=>Data.TaskGroup(t)).ToDictionary(g=>g.Key,g=>g.Any(t=>Data.Get(t,"status")=="running")?"running":g.Any(t=>Data.Get(t,"status")=="failed")?"failed":g.All(t=>Data.Get(t,"status")=="done")?"done":"pending");
            office.Update(tasks.Select(t=>new OfficeTask{Role=Data.Get(t,"agent"),Status=Data.Get(t,"status"),Title=OfficeScene.FriendlyTaskTitle(Data.Get(t,"agent"),Data.TaskTitle(t)),Description=Data.TaskDescription(t),Group=Data.TaskGroup(t)}).ToList());
            villageSelection.Text = filter=="all" ? "Showing all stages" : "Showing "+Data.StationName(filter);
            inspector.Children.Clear();var current=tasks.FirstOrDefault(t=>Data.Get(t,"status")!="done");RenderOverview(current, done, running, failed);string status=current==null?"Complete":Data.Get(current,"status")=="failed"?"Needs input":Data.Get(current,"status")=="running"?"Running":"Queued";
            bool started=tasks.Any(t=>Data.Get(t,"status")=="done"||Data.Get(t,"status")=="running");
            if(websiteChipText!=null){websiteChipText.Text=ProjectName(state);websiteChipText.ToolTip=ProjectName(state);websiteProgressText.Text=done+" of "+tasks.Count+" done";}
            if(selectedAgent!=""&&panelMode=="agent"&&tasks.Any(t=>Data.Get(t,"agent")==selectedAgent)){RenderAgentPanel(selectedAgent,started);return;}
            if(panelMode=="agent"){selectedAgent="";office.SelectRole("");OpenPanel("");}
            string liveUrl=VercelDeployWindow.SavedUrl(JobDirectory,"production"), previewUrl=VercelDeployWindow.SavedUrl(JobDirectory,"preview");
            bool canEdit=CanEditSite;
            // Plain-language status: what is happening and what to do next.
            string statusLine, statusDetail; Brush statusColor=B("#a0bba9");
            if(status=="Complete"){statusLine="✔  Finished";statusColor=B("#99c2a8");
                statusDetail=liveUrl!=null?"Your website is live. Edit it any time, then publish your changes.":"Your website is built. Check it, then publish it to make it live.";}
            else if(status=="Running"){statusLine="●  AI is working on it";statusDetail="Now: "+Data.TaskTitle(current)+". Progress is saved, so you can close this window.";}
            else if(status=="Needs input"){statusLine="!  Needs your help";statusColor=Gold;statusDetail=Data.Get(current,"failure");}
            else if(started&&WorkerActive(JobDirectory)){status="Running";statusLine="●  AI is working on it";statusDetail="Finishing the last step and moving on to: "+Data.TaskTitle(current)+". Progress is saved, so you can close this window.";}
            else if(started){statusLine="●  Paused";statusDetail="Next step: "+Data.TaskTitle(current)+". Select Continue with AI to carry on.";}
            else {statusLine="●  Ready to start";statusDetail="Select Start with AI. The AI team plans, writes, builds and checks your website step by step, and you can follow along.";}
            var heading=T(ProjectName(state),23,Ink);heading.FontWeight=FontWeights.SemiBold;heading.Margin=new Thickness(0,0,0,8);inspector.Children.Add(heading);
            var badge=T(statusLine,13,statusColor);badge.FontWeight=FontWeights.SemiBold;inspector.Children.Add(badge);
            var detailText=T(statusDetail,12,status=="Needs input"?Ink:Muted);detailText.LineHeight=19;detailText.Margin=new Thickness(0,4,0,10);inspector.Children.Add(detailText);
            var progress=new ProgressBar{Minimum=0,Maximum=Math.Max(1,tasks.Count),Value=done,Height=5,Foreground=Gold,Background=B("#303937"),BorderThickness=new Thickness(0),Margin=new Thickness(0,0,0,5)};inspector.Children.Add(progress);
            inspector.Children.Add(T(done+" of "+tasks.Count+" steps done"+(running>0?" · 1 in progress":""),10,Muted));
            // One main button for the next thing to do.
            Button nextAction;
            if(status=="Complete") nextAction=canEdit&&liveUrl!=null?Primary("Edit website",OpenSiteEditor):Primary(liveUrl!=null?"Publish changes":"Publish website",ShowDeployer);
            else if(status=="Needs input") nextAction=Primary("Fix and try again",Retry);
            else if(status=="Running") nextAction=Primary("See what the AI is doing",StartWork);
            else nextAction=Primary(started?"Continue with AI":"Start with AI",StartWork);
            nextAction.Margin=new Thickness(0,14,0,10);
            inspector.Children.Add(nextAction);
            string shownUrl=liveUrl??previewUrl;
            if(shownUrl!=null) {
                var links=new WrapPanel{Margin=new Thickness(0,0,0,6)};
                string kind=liveUrl!=null?"live website":"preview";
                var openLink=Button("Open "+kind+" ↗",delegate{Process.Start(new ProcessStartInfo(shownUrl){UseShellExecute=true});});openLink.Margin=new Thickness(0,0,6,6);links.Children.Add(openLink);
                var copyLink=Button("Copy link",delegate{Clipboard.SetText(shownUrl);});copyLink.Margin=new Thickness(0,0,6,6);links.Children.Add(copyLink);
                inspector.Children.Add(links);
            }
            Func<string,string,WrapPanel> group=delegate(string title,string hint){
                var label=T(title,13,Ink);label.FontWeight=FontWeights.SemiBold;label.Margin=new Thickness(0,14,0,2);inspector.Children.Add(label);
                if(hint!=""){var h=T(hint,11,Muted);h.Margin=new Thickness(0,0,0,6);inspector.Children.Add(h);}
                var holder=new WrapPanel();inspector.Children.Add(holder);return holder;};
            Action<Panel,Button> add=delegate(Panel holder,Button b){b.Margin=new Thickness(0,0,6,6);holder.Children.Add(b);};
            var siteGroup=group("Website tools","");
            if(canEdit&&!(status=="Complete"&&liveUrl!=null))add(siteGroup,Button("Edit website",OpenSiteEditor));
            if(status!="Complete")add(siteGroup,Button("Publish website",ShowDeployer));
            else if(liveUrl!=null)add(siteGroup,Button("Publish changes",ShowDeployer));
            if(canEdit)add(siteGroup,Button("Change design",ShowDesignChooser));
            add(siteGroup,Button("Google & search engines",delegate {
                new SearchWindow(JobDirectory,WebsiteDomain(brief),Data.Get(brief,"project_path"),Button,Panel,Ink,Muted,ShowSetup,
                    delegate { Refresh(true); return CanEditSite?PrepareWebsite():null; },delegate { Refresh(true); ShowDeployer(); }){Owner=this}.ShowDialog();
            }));
            var contentGroup=group("Add content","Each choice starts a small AI task for this website.");
            add(contentGroup,Button("Write new blog posts",delegate { EditBrief(true,true); }));
            add(contentGroup,Button("Affiliate links",delegate {
                EditBrief(tasks.Any(t=>Data.Get(t,"status")=="running"||Data.Get(t,"status")=="done"),false,true);
            }));
            add(contentGroup,Button("Use my own text",EditContent));
            var notes=new List<string>();
            if(brief.ContainsKey("blog_enabled")&&Convert.ToBoolean(brief["blog_enabled"]))notes.Add("Blog: "+Data.Get(brief,"blog_post_count")+" posts at "+Data.Get(brief,"blog_path"));
            string contentMode=Data.Get(brief,"content_mode");if(contentMode!=""&&contentMode!="agent")notes.Add(contentMode=="provided"?"Uses your exact text":"Uses your text; AI fills the gaps");
            if(notes.Count>0){var note=T(String.Join("  ·  ",notes),11,Gold);note.Margin=new Thickness(0,2,0,0);inspector.Children.Add(note);}
            var more=new WrapPanel{Margin=new Thickness(0,8,0,0)};
            add(more,Button("Edit website details", delegate { EditBrief(false); }));
            add(more,Button("AI agents",ShowAgentTeam));
            if (Data.Get(state,"workflow_team")!="specialist"&&!started)add(more,Button("Use specialist team", UpgradeTeam));
            if(status=="Needs input"&&Data.Get(brief,"deployment_provider")=="vercel")add(more,Button("Vercel setup", ShowVercelSetup));
            add(more,Button("Open task folder", OpenFolder));
            add(more,Button("Delete task", DeleteSelectedTask));
            var taskTools = new Expander { Header = "More options", Content = more, IsExpanded = taskToolsExpanded, Foreground = Ink, Margin = new Thickness(0,14,0,0) };
            taskTools.Expanded += delegate { taskToolsExpanded = true; };
            taskTools.Collapsed += delegate { taskToolsExpanded = false; };
            inspector.Children.Add(taskTools);
            // Technical details stay available, folded away.
            var details=new StackPanel();
            var detailsBox=new Expander{Header="Details for experts: each AI step, saved files and activity",Content=details,IsExpanded=detailsExpanded||filter!="all",Foreground=Muted,Margin=new Thickness(0,10,0,0)};
            detailsBox.Expanded+=delegate{detailsExpanded=true;};detailsBox.Collapsed+=delegate{detailsExpanded=false;};
            inspector.Children.Add(detailsBox);
            var handoffTitle = Eyebrow(filter=="all"?"AI STEPS":"STATION / "+Data.StationName(filter).ToUpperInvariant());
            handoffTitle.Margin = new Thickness(0,18,0,0);
            details.Children.Add(handoffTitle);
            if(filter!="all"&&!stationStates.ContainsKey(filter)) {
                var emptyStation = T("This task has no stages at this station.",12,Muted);
                emptyStation.Margin = new Thickness(0,8,0,0);
                details.Children.Add(emptyStation);
            }
            foreach(var task in tasks.Where(t=>filter=="all"||Data.TaskGroup(t)==filter)){
                int index=tasks.IndexOf(task);string stageStatus=Data.Get(task,"status");var stack=new StackPanel();var row=new DockPanel();var st=T(stageStatus=="failed"?"Needs input":stageStatus=="done"?"Complete":stageStatus=="running"?"Running":"Queued",9,stageStatus=="failed"?Gold:stageStatus=="done"?B("#99c2a8"):Muted);DockPanel.SetDock(st,Dock.Right);row.Children.Add(st);row.Children.Add(T((index+1).ToString("00")+"   "+Data.TaskTitle(task),12,Ink));stack.Children.Add(row);var desc=T(Data.TaskDescription(task),10,Muted);desc.LineHeight=17;desc.Margin=new Thickness(0,9,0,8);stack.Children.Add(desc);stack.Children.Add(T(Data.Get(task,"agent")+" · "+Data.Get(task,"attempts")+" attempts",9,B("#73837b")));
                stack.Children.Add(T("Handoff to: "+(index+1<tasks.Count?Data.Get(tasks[index+1],"agent"):"You - workflow finished"),10,Muted));
                string artifact=Path.Combine(JobDirectory,Data.Get(task,"artifact").Replace('/',Path.DirectorySeparatorChar));if(File.Exists(artifact)){string capture=artifact;var view=Button("View handoff ↗",delegate{ReadFile(capture);});view.Margin=new Thickness(0,12,0,0);view.HorizontalAlignment=HorizontalAlignment.Left;stack.Children.Add(view);}var card=Card(stack,stageStatus=="failed"?B("#655438"):Line);card.Margin=new Thickness(0,12,0,0);details.Children.Add(card);
            }
            Rule(details);details.Children.Add(Eyebrow("SAVED FILES"));
            var files=Directory.GetFiles(Path.Combine(JobDirectory,"artifacts"));if(files.Length==0){var empty=T("Agent outputs will appear here when saved.",11,Muted);empty.Margin=new Thickness(0,12,0,0);details.Children.Add(empty);}foreach(string file in files.OrderBy(p=>p)){string capture=file;var b=Button("▤  "+Path.GetFileName(file),delegate{ReadFile(capture);});b.Margin=new Thickness(0,10,0,0);b.HorizontalContentAlignment=HorizontalAlignment.Left;details.Children.Add(b);}
            Rule(details);details.Children.Add(Eyebrow("ACTIVITY"));
            foreach(var evt in Data.Rows(state,"events").AsEnumerable().Reverse().Take(12)){
                var e=T(Data.Get(evt,"action").Replace('_',' ').ToUpperInvariant()+"  ·  STAGE "+Data.Get(evt,"stage"),10,Ink);e.Margin=new Thickness(0,15,0,5);details.Children.Add(e);string reason=Data.Get(evt,"reason");if(reason!="")details.Children.Add(T(reason,10,Muted));DateTime at;if(DateTime.TryParse(Data.Get(evt,"at"),out at)){var date=T(at.ToLocalTime().ToString("MMM d · HH:mm:ss"),9,B("#67776f"));date.Margin=new Thickness(0,5,0,0);details.Children.Add(date);}
            }
        }
        // ---- Change design: instant colors & fonts, or a new template rebuilt by the AI team ----
        void ShowDesignChooser() {
            if(!CanEditSite) throw new Exception("Finish building the website first. Then you can change its colors, fonts or design.");
            var window=new Window{Title="Change design",Owner=this,Width=580,SizeToContent=SizeToContent.Height,Background=Panel,Foreground=Ink,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            var panel=new StackPanel{Margin=new Thickness(26)};window.Content=panel;
            panel.Children.Add(T("Change the design",23,Ink));
            var intro=T("Choose how big a change you want. Nothing goes live until you publish.",12,Muted);intro.Margin=new Thickness(0,6,0,14);panel.Children.Add(intro);
            var quick=new StackPanel();
            quick.Children.Add(T("Colors & fonts",17,Ink));
            var quickText=T("Instant. Pick a ready-made theme (black & gold, royal purple, light & clean …) or your own colors, and a font. Applies to every page; reset any time.",12,Muted);quickText.Margin=new Thickness(0,6,0,10);quick.Children.Add(quickText);
            quick.Children.Add(Primary("Change colors & fonts",delegate {
                window.Close();
                string folder=PrepareWebsite();
                if(folder==null)return;
                new ThemeWindow(folder,WebsiteDomain(brief)!=""?WebsiteDomain(brief):ProjectName(state),Button,Panel,Ink,Muted,Gold){Owner=this}.ShowDialog();
            }));
            panel.Children.Add(Card(quick,Line));
            var full=new StackPanel();
            full.Children.Add(T("New design template",17,Ink));
            var fullText=T("The AI team rebuilds the look with another of the 13 templates. Your pages, web addresses, text, images, links and blog posts stay the same. It takes a while, and you review the changes before publishing.",12,Muted);fullText.Margin=new Thickness(0,6,0,10);full.Children.Add(fullText);
            var choose=Button("Choose a template",delegate { window.Close(); ShowTemplatePicker(); });choose.HorizontalAlignment=HorizontalAlignment.Left;full.Children.Add(choose);
            panel.Children.Add(Card(full,Line));
            var close=Button("Close",delegate{window.Close();});close.IsCancel=true;close.HorizontalAlignment=HorizontalAlignment.Right;panel.Children.Add(close);
            window.ShowDialog();
        }

        void ShowTemplatePicker() {
            var catalog=Data.Read(Path.Combine(Data.Root,"config","template-catalog.json"));
            string catalogUrl=Data.Get(catalog,"catalog_url").TrimEnd('/');
            var templates=Data.Rows(catalog,"templates");
            string current=Data.Get(brief,"design_selected_template_id");if(current==""||current=="auto")current=Data.Get(brief,"design_template_id");
            var window=new Window{Title="Choose a design template",Owner=this,Width=640,Height=680,MaxHeight=SystemParameters.WorkArea.Height-35,Background=Panel,Foreground=Ink,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            var layout=new DockPanel{Margin=new Thickness(24)};window.Content=layout;
            var top=new StackPanel();DockPanel.SetDock(top,Dock.Top);layout.Children.Add(top);
            top.Children.Add(T("Choose a design template",23,Ink));
            var hint=T("Open a demo to see a template, then choose Use this design. Your content stays; only the look changes.",12,Muted);hint.Margin=new Thickness(0,6,0,12);top.Children.Add(hint);
            var list=new StackPanel();
            layout.Children.Add(new ScrollViewer{Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
            foreach(var template in templates) {
                string id=Data.Get(template,"id"),name=Data.Get(template,"name"),style=Data.Get(template,"style");
                var row=new StackPanel();
                var title=T(name+(id==current?"   ✔ current design":""),15,id==current?Gold:Ink);title.FontWeight=FontWeights.SemiBold;row.Children.Add(title);
                var description=T(style,12,Muted);description.Margin=new Thickness(0,3,0,8);row.Children.Add(description);
                var buttons=new WrapPanel();
                var demo=Button("See demo ↗",delegate{Process.Start(new ProcessStartInfo(catalogUrl+"/demos/"+id+"/"){UseShellExecute=true});});demo.Margin=new Thickness(0,0,6,0);buttons.Children.Add(demo);
                if(id!=current) {
                    string chosenId=id,chosenName=name;
                    buttons.Children.Add(Button("Use this design",delegate { if(CreateRedesignTask(chosenId,chosenName))window.Close(); }));
                }
                row.Children.Add(buttons);
                var card=Card(row,id==current?Gold:Line);card.Margin=new Thickness(0,0,0,10);list.Children.Add(card);
            }
            window.ShowDialog();
        }

        bool CreateRedesignTask(string templateId,string templateName) {
            if(tasks.Any(t=>Data.Get(t,"status")=="running"))throw new Exception("Wait for the AI to finish its current step, then try again.");
            if(Popup.Show(this,"Create a task that rebuilds the look of "+(WebsiteDomain(brief)!=""?WebsiteDomain(brief):ProjectName(state))+" with the \""+templateName+"\" template?\n\nYour pages, text, images, links and blog posts stay. Nothing is published until you review it and choose Publish.",
                "New design",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return false;
            var input=new Dictionary<string,object>(brief);
            CleanCopiedBrief(input);
            input["project_name"]=Data.Get(brief,"project_name")+" - New design";
            input["request"]="Redesign the existing website with the "+templateName+" design template ("+templateId+"). Keep every page, web address, heading, text, image, link, blog post, affiliate link, structured data and SEO setting exactly as it is. Change only the visual design: layout, styles, colors, fonts and components. Keep the site accessible, responsive and indexable.";
            input["additional_instructions"]=(Data.Get(input,"additional_instructions")+"\nDesign-only task: do not write, rewrite, add or remove content or pages.").Trim();
            input["homepage_scope"]="preserve";
            input["blog_enabled"]=false;
            input["design_template_id"]=templateId;
            input["design_template_name"]=templateName;
            input.Remove("design_selected_template_id");
            input["deployment_authorized"]=false;
            input["workflow_team"]="specialist";
            string domain=WebsiteDomain(input);
            string website=domain!=""?WebsiteCopy.Folder(Data.Root,domain):EditableSite;
            if(!File.Exists(Path.Combine(website,"index.html"))){string prepared=PrepareWebsite();if(prepared==null)return false;website=prepared;}
            input["website_folder"]=website.Substring(Data.Root.Length+1).Replace('\\','/');
            string id="site-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,4);
            string temp=Path.Combine(Data.Root,"desktop","brief-"+Guid.NewGuid().ToString("N")+".json");
            Data.Save(temp,input);
            try{Data.Queue("init","--brief",temp,"--job",Path.Combine(Data.Root,"jobs",id));}finally{File.Delete(temp);}
            WebsiteCopy.SaveBaseline(Path.Combine(Data.Root,"jobs",id),website);
            job=id;fingerprint="";Refresh(true);
            Popup.Show(this,"New design task created.\n\nOpen the AI worker and select Start or continue. When it finishes, Agentic shows you exactly which files changed before anything is published.","New design",MessageBoxButton.OK,MessageBoxImage.Information);
            return true;
        }

        // Plain-language updates (messages, handoffs, status) written by the given agents, oldest first.
        static List<Tuple<DateTime,string,string>> AgentUpdates(string directory,ICollection<string> agents,List<Dictionary<string,object>> steps) {
            var lines=new List<Tuple<DateTime,string,string>>();
            string eventsFile=Path.Combine(directory,"worker-events.jsonl");
                    if(File.Exists(eventsFile)) {
                        string[] raw;
                        try{using(var stream=new FileStream(eventsFile,FileMode.Open,FileAccess.Read,FileShare.ReadWrite))using(var reader=new StreamReader(stream))raw=reader.ReadToEnd().Split('\n');}catch{raw=new string[0];}
                        string currentAgent="";
                        foreach(string line in raw) {
                            if(line.Trim()=="")continue;
                            Dictionary<string,object> e;
                            try{e=new System.Web.Script.Serialization.JavaScriptSerializer{MaxJsonLength=8000000}.Deserialize<Dictionary<string,object>>(line);}catch{continue;}
                            string type=Data.Get(e,"type"),message=Data.Get(e,"message").Trim(),agent=Data.Get(e,"agent");
                            if(type=="status"&&agent!="")currentAgent=agent;
                            var handoffAgent=System.Text.RegularExpressions.Regex.Match(message,@"^([a-z-]+-agent) completed");
                            // Parallel agents tag their own messages; older single-agent logs use the last status.
                            if(type=="status"&&message.StartsWith("Working: ")&&message.Contains(", ")){
                                // Several agents started together: each one's feed gets its own "Started" line.
                                DateTime started;DateTime.TryParse(Data.Get(e,"at"),out started);
                                foreach(string name in message.Substring(9).Split(new[]{", "},StringSplitOptions.RemoveEmptyEntries))
                                    if(agents.Contains(name)&&steps.Any(t=>Data.Get(t,"agent")==name))lines.Add(Tuple.Create(started.ToLocalTime(),type,"Started: "+Data.TaskTitle(steps.First(t=>Data.Get(t,"agent")==name))));
                                continue;
                            }
                            string owner=handoffAgent.Success?handoffAgent.Groups[1].Value:type!="status"&&agent!=""?agent:currentAgent;
                            if(!agents.Contains(owner))continue;
                            if(type!="status"&&agent!="")message=System.Text.RegularExpressions.Regex.Replace(message,@"^\[[a-z-]+\] ","");
                            if(type!="message"&&type!="handoff"&&!(type=="status"&&message!=""))continue;
                            if(message.StartsWith("Working: "))message="Started: "+Data.TaskTitle(steps.First(t=>Data.Get(t,"agent")==owner));
                            DateTime at;DateTime.TryParse(Data.Get(e,"at"),out at);
                            lines.Add(Tuple.Create(at.ToLocalTime(),type,message.Length>420?message.Substring(0,417)+"…":message));
                        }
                    }
            return lines;
        }
        UIElement FeedEntry(Tuple<DateTime,string,string> item) {
            var entry=new StackPanel{Margin=new Thickness(0,0,0,8)};
            TimeSpan ago=DateTime.Now-item.Item1;
            string when=item.Item1.Year<2000?"":ago.TotalMinutes<1?"just now":ago.TotalMinutes<60?(int)ago.TotalMinutes+" min ago":ago.TotalHours<24?(int)ago.TotalHours+" h ago":item.Item1.ToString("MMM d, HH:mm");
            entry.Children.Add(T((item.Item2=="handoff"?"✔ ":item.Item2=="status"?"● ":"💬 ")+when,10,B("#8fa196")));
            var text=T(item.Item3,12,item.Item2=="handoff"?B("#99c2a8"):Ink);text.LineHeight=18;entry.Children.Add(text);
            return entry;
        }
        // ---- Right panel: closed by default so the office fills the window. "website" = details and tools, "agent" = one agent's task.
        void OpenPanel(string mode){
            if(rightPanel==null){panelMode=mode;return;}
            bool wasOpen=panelMode!=""&&rightPanel.Visibility==Visibility.Visible;panelMode=mode;
            if(mode==""){rightColumn.Width=new GridLength(0);rightPanel.Visibility=Visibility.Collapsed;return;}
            rightColumn.Width=new GridLength(400);rightPanel.Visibility=Visibility.Visible;
            websiteSelector.Visibility=mode=="website"?Visibility.Visible:Visibility.Collapsed;
            panelTitle.Text=mode=="agent"?"AGENT TASK":"WEBSITE DETAILS";
            if(!wasOpen){
                var ease=new System.Windows.Media.Animation.CubicEase{EasingMode=System.Windows.Media.Animation.EasingMode.EaseOut};
                ((TranslateTransform)rightPanel.RenderTransform).BeginAnimation(TranslateTransform.XProperty,new System.Windows.Media.Animation.DoubleAnimation(70,0,TimeSpan.FromMilliseconds(200)){EasingFunction=ease});
                rightPanel.BeginAnimation(UIElement.OpacityProperty,new System.Windows.Media.Animation.DoubleAnimation(0,1,TimeSpan.FromMilliseconds(200)));
            }
        }
        void ClosePanel(){if(panelMode=="agent"){selectedAgent="";office.SelectRole("");}OpenPanel("");Render();}
        void OpenWebsitePanel(){selectedAgent="";office.SelectRole("");OpenPanel("website");Render();taskScroll.ScrollToTop();}
        TextBlock Section(string text){var label=T(text,10,B("#B9AD8E"));label.FontWeight=FontWeights.SemiBold;label.Margin=new Thickness(0,20,0,8);inspector.Children.Add(label);return label;}
        UIElement Meta(string key,string value){var row=new DockPanel{Margin=new Thickness(0,6,0,0)};var v=T(value,12,Ink);v.TextWrapping=TextWrapping.NoWrap;DockPanel.SetDock(v,Dock.Right);row.Children.Add(v);row.Children.Add(T(key,12,Muted));return row;}
        UIElement PersonRow(string label,string role){
            var row=new DockPanel{Margin=new Thickness(0,4,0,4)};
            bool you=role=="";string name=you?"You":OfficeScene.NameFor(role);
            var dot=new Border{Width=30,Height=30,CornerRadius=new CornerRadius(15),Background=you?Gold:new SolidColorBrush(OfficeScene.ColorFor(role)),Margin=new Thickness(0,0,12,0),
                Child=new TextBlock{Text=name.Substring(0,1),FontSize=13,FontWeight=FontWeights.SemiBold,Foreground=you?Bg:Brushes.White,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}};
            DockPanel.SetDock(dot,Dock.Left);row.Children.Add(dot);
            var text=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            text.Children.Add(T(label,10,Muted));
            var who=T(you?(label.StartsWith("Receives")?"Your website details":"The finished website"):name+"  ·  "+OfficeScene.JobTitleFor(role),12,Ink);who.FontWeight=FontWeights.SemiBold;text.Children.Add(who);
            row.Children.Add(text);return row;
        }
        // The task panel for one agent, opened by clicking them in the office.
        void RenderAgentPanel(string role,bool started) {
            var mine=tasks.Where(t=>Data.Get(t,"agent")==role).ToList();
            var current=mine.FirstOrDefault(t=>Data.Get(t,"status")=="running")??mine.FirstOrDefault(t=>Data.Get(t,"status")=="failed")??mine.FirstOrDefault(t=>Data.Get(t,"status")!="done")??mine.Last();
            string st=Data.Get(current,"status"),name=OfficeScene.NameFor(role);
            int index=tasks.IndexOf(current),before=tasks.Take(Math.Max(0,index)).Count(t=>Data.Get(t,"status")!="done");
            var tone=B(st=="running"?"#6FCF97":st=="failed"?"#F2B84B":st=="done"?"#8FB8D8":"#D9CFB6");
            // Profile
            var profile=new DockPanel{Margin=new Thickness(0,20,0,14)};
            var avatar=new Border{Width=60,Height=60,CornerRadius=new CornerRadius(30),Background=new SolidColorBrush(OfficeScene.ColorFor(role)),BorderBrush=tone,BorderThickness=new Thickness(3),Margin=new Thickness(0,0,16,0),
                Child=new TextBlock{Text=name.Substring(0,1),FontSize=26,FontWeight=FontWeights.SemiBold,Foreground=Brushes.White,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}};
            DockPanel.SetDock(avatar,Dock.Left);profile.Children.Add(avatar);
            var names=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            var nameText=T(name,22,Ink);nameText.FontWeight=FontWeights.SemiBold;names.Children.Add(nameText);
            names.Children.Add(T(OfficeScene.JobTitleFor(role),12,Muted));
            var pillContent=new StackPanel{Orientation=Orientation.Horizontal};
            pillContent.Children.Add(new System.Windows.Shapes.Ellipse{Width=7,Height=7,Fill=tone,Margin=new Thickness(0,0,6,0),VerticalAlignment=VerticalAlignment.Center});
            var pillText=T(st=="running"?"Working now":st=="failed"?"Needs your help":st=="done"?"Finished":"Waiting",11,tone);pillText.FontWeight=FontWeights.SemiBold;pillContent.Children.Add(pillText);
            var toneColor=((SolidColorBrush)tone).Color;
            names.Children.Add(new Border{Child=pillContent,CornerRadius=new CornerRadius(11),Padding=new Thickness(9,3,11,4),Margin=new Thickness(0,8,0,0),HorizontalAlignment=HorizontalAlignment.Left,
                Background=new SolidColorBrush(Color.FromArgb(38,toneColor.R,toneColor.G,toneColor.B)),BorderBrush=tone,BorderThickness=new Thickness(1)});
            profile.Children.Add(names);inspector.Children.Add(profile);
            string detail=st=="running"?name+" is "+OfficeScene.PlaceFor(role)+" working on this now. Progress is saved as they go, so you can close the app.":
                st=="failed"?name+" paused and needs something from you before the team can continue.":
                st=="done"?name+" finished this task and handed the work to the next person.":
                before==0?(started?name+" is next in line. Continue with AI to let them start.":name+" starts when you select Start with AI."):
                name+" is waiting in the lounge. Their turn comes after "+before+" more task"+(before==1?"":"s")+".";
            var info=T(detail,12,Muted);info.LineHeight=19;inspector.Children.Add(info);
            if(st=="running")inspector.Children.Add(new ProgressBar{IsIndeterminate=true,Height=4,Foreground=tone,Background=B("#303937"),BorderThickness=new Thickness(0),Margin=new Thickness(0,12,0,0)});
            // Task
            Section(st=="done"?"COMPLETED TASK":st=="pending"?"UPCOMING TASK":"CURRENT TASK");
            var task=new StackPanel();
            var taskTitle=T(OfficeScene.FriendlyTaskTitle(role,Data.TaskTitle(current)),17,Ink);taskTitle.FontWeight=FontWeights.SemiBold;task.Children.Add(taskTitle);
            var what=T(Data.TaskDescription(current),12,Muted);what.LineHeight=19;what.Margin=new Thickness(0,6,0,10);task.Children.Add(what);
            task.Children.Add(new Border{Height=1,Background=Line,Opacity=.6,Margin=new Thickness(0,0,0,4)});
            task.Children.Add(Meta("Step",(index+1)+" of "+tasks.Count));
            task.Children.Add(Meta("Stage",Data.StationName(Data.TaskGroup(current))));
            string attempts=Data.Get(current,"attempts");if(attempts!=""&&attempts!="0"&&attempts!="1")task.Children.Add(Meta("Attempts",attempts));
            inspector.Children.Add(Card(task,st=="running"||st=="failed"?tone:Line));
            if(st=="failed"){
                var need=new StackPanel();var needTitle=T("What's needed",13,Gold);needTitle.FontWeight=FontWeights.SemiBold;need.Children.Add(needTitle);
                var why=T(Data.Get(current,"failure"),12,Ink);why.LineHeight=19;why.Margin=new Thickness(0,6,0,0);need.Children.Add(why);
                inspector.Children.Add(new Border{Child=need,Background=B("#3D3825"),BorderBrush=Gold,BorderThickness=new Thickness(3,0,0,0),Padding=new Thickness(14,12,14,12),Margin=new Thickness(0,0,0,12)});
            }
            string artifact=Path.Combine(JobDirectory,Data.Get(current,"artifact").Replace('/',Path.DirectorySeparatorChar));
            if(st=="done"&&File.Exists(artifact)){
                string summary="";
                try{var handoff=Data.Read(artifact);summary=Data.Get(handoff,"summary");if(summary=="")summary=Data.Get(handoff,"handoff");}catch{}
                Section("RESULT");
                var result=new StackPanel();
                if(summary!=""){var said=T(summary.Length>420?summary.Substring(0,417)+"…":summary,12,Ink);said.LineHeight=19;result.Children.Add(said);}
                string capture=artifact;var read=Button("Read the full handoff  →",delegate{ReadFile(capture);});read.HorizontalAlignment=HorizontalAlignment.Left;read.Margin=new Thickness(0,summary!=""?12:0,0,0);result.Children.Add(read);
                inspector.Children.Add(Card(result,Line));
            }
            // Main action
            Button main=st=="failed"?Primary("Fix and try again",Retry):st=="running"?Primary("Watch "+name+" work",StartWork):st=="pending"&&before==0?Primary(started?"Continue with AI":"Start with AI",StartWork):null;
            if(main!=null){main.HorizontalAlignment=HorizontalAlignment.Stretch;main.Margin=new Thickness(0,4,0,4);inspector.Children.Add(main);}
            // Workflow
            Section("WORKFLOW");
            var flow=new StackPanel();
            string fromRole=index>0?Data.Get(tasks[index-1],"agent"):"",toRole=index+1<tasks.Count?Data.Get(tasks[index+1],"agent"):"";
            flow.Children.Add(PersonRow("Receives work from",fromRole));
            flow.Children.Add(new Border{Width=2,Height=12,Background=Line,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(14,0,0,0)});
            flow.Children.Add(PersonRow("Hands work to",toRole));
            inspector.Children.Add(Card(flow,Line));
            if(mine.Count>1){
                Section("ALL TASKS FOR "+name.ToUpperInvariant());
                var list=new StackPanel();
                foreach(var t in mine){string ts=Data.Get(t,"status");var row=new DockPanel{Margin=new Thickness(0,3,0,3)};var chip=T(ts=="done"?"Done":ts=="running"?"Now":ts=="failed"?"Needs help":"Waiting",11,ts=="done"?B("#8FB8D8"):ts=="pending"?Muted:Gold);DockPanel.SetDock(chip,Dock.Right);row.Children.Add(chip);row.Children.Add(T(OfficeScene.FriendlyTaskTitle(role,Data.TaskTitle(t)),12,Ink));list.Children.Add(row);}
                inspector.Children.Add(Card(list,Line));
            }
            // Activity
            Section(st=="running"?"LIVE ACTIVITY":"ACTIVITY");
            var updates=AgentUpdates(JobDirectory,new HashSet<string>{role},mine);
            if(updates.Count==0){var none=T(st=="running"?name+" has just started. Updates appear here as they work.":st=="pending"?"Nothing yet. Updates appear here when "+name+" starts.":"No saved updates for this task.",12,Muted);inspector.Children.Add(none);}
            foreach(var item in updates.Skip(Math.Max(0,updates.Count-6)).Reverse())inspector.Children.Add(FeedEntry(item));
            // Secondary actions
            var more=new WrapPanel{Margin=new Thickness(0,18,0,0)};
            var follow=Button("Follow in the office",delegate{office.Follow(role);});follow.Margin=new Thickness(0,0,8,8);more.Children.Add(follow);
            string group=Data.TaskGroup(current);
            var live=Button("Open live view",delegate{ShowStation(group);});live.Margin=new Thickness(0,0,8,8);more.Children.Add(live);
            inspector.Children.Add(more);
        }
        // ---- Workshop popup: what this station does, each AI step, and live updates while it works ----
        Window stationWindow;
        void ShowStation(string station) {
            if(String.IsNullOrEmpty(job)||station=="all")return;
            if(stationWindow!=null){stationWindow.Close();stationWindow=null;}
            string name=Data.StationName(station);
            string directory=JobDirectory;
            var window=new Window{Title=name+" workshop",Owner=this,Width=560,Height=640,MinHeight=360,MaxHeight=SystemParameters.WorkArea.Height-35,
                Background=Panel,Foreground=Ink,WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false};
            stationWindow=window;
            var layout=new DockPanel{Margin=new Thickness(22)};window.Content=layout;
            var head=new StackPanel();DockPanel.SetDock(head,Dock.Top);layout.Children.Add(head);
            var title=T(name+" workshop",24,Ink);title.FontWeight=FontWeights.SemiBold;head.Children.Add(title);
            var badge=T("",13,Ink);badge.FontWeight=FontWeights.SemiBold;badge.Margin=new Thickness(0,6,0,4);head.Children.Add(badge);
            var busy=new ProgressBar{IsIndeterminate=true,Height=4,Foreground=Gold,Background=B("#303937"),BorderThickness=new Thickness(0),Margin=new Thickness(0,4,0,8)};head.Children.Add(busy);
            var bottom=new WrapPanel{Margin=new Thickness(0,12,0,0)};DockPanel.SetDock(bottom,Dock.Bottom);layout.Children.Add(bottom);
            var body=new StackPanel();
            var scroll=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};layout.Children.Add(scroll);
            var dots=new[]{"●  ○  ○","○  ●  ○","○  ○  ●"};int frame=0;
            string fingerprintShown="";
            Action refresh=null;
            refresh=delegate {
                Dictionary<string,object> latest;
                try{latest=Data.Read(Path.Combine(directory,"state.json"));}catch{return;}
                var steps=Data.Rows(latest,"tasks").Where(t=>Data.TaskGroup(t)==station).ToList();
                bool working=steps.Any(t=>Data.Get(t,"status")=="running"), failed=steps.Any(t=>Data.Get(t,"status")=="failed");
                bool done=steps.Count>0&&steps.All(t=>Data.Get(t,"status")=="done");
                frame=(frame+1)%dots.Length;
                badge.Text=steps.Count==0?"This task has no steps in this workshop.":working?"AI is working here now   "+dots[frame]:failed?"!  Needs your help":done?"✔  Finished":"⏳  Waiting for its turn";
                badge.Foreground=working?Gold:failed?Gold:done?B("#99c2a8"):Muted;
                busy.Visibility=working?Visibility.Visible:Visibility.Collapsed;
                // Rebuild the step list and live feed only when something changed.
                string eventsFile=Path.Combine(directory,"worker-events.jsonl");
                long size=File.Exists(eventsFile)?new FileInfo(eventsFile).Length:0;
                string print=String.Join("|",steps.Select(t=>Data.Get(t,"id")+Data.Get(t,"status")+Data.Get(t,"attempts")))+"|"+size;
                if(print==fingerprintShown)return;
                fingerprintShown=print;
                body.Children.Clear();
                int doneCount=steps.Count(t=>Data.Get(t,"status")=="done");
                if(steps.Count>0){var progress=T(doneCount+" of "+steps.Count+" steps in this workshop are done.",12,Muted);progress.Margin=new Thickness(0,0,0,10);body.Children.Add(progress);}
                foreach(var step in steps) {
                    string state=Data.Get(step,"status");
                    var card=new StackPanel();
                    var row=new DockPanel();
                    var chip=T(state=="done"?"✔ Done":state=="running"?"● Working now":state=="failed"?"! Needs help":"⏳ Waiting",11,state=="done"?B("#99c2a8"):state=="running"||state=="failed"?Gold:Muted);
                    DockPanel.SetDock(chip,Dock.Right);row.Children.Add(chip);
                    var stepTitle=T(Data.TaskTitle(step),15,Ink);stepTitle.FontWeight=FontWeights.SemiBold;row.Children.Add(stepTitle);
                    card.Children.Add(row);
                    var what=T(Data.TaskDescription(step),12,Muted);what.Margin=new Thickness(0,4,0,4);what.LineHeight=18;card.Children.Add(what);
                    card.Children.Add(T("AI helper: "+Data.Get(step,"agent").Replace("-agent","").Replace('-',' ')+(Data.Get(step,"attempts")!=""&&Data.Get(step,"attempts")!="0"&&Data.Get(step,"attempts")!="1"?" · try "+Data.Get(step,"attempts"):""),11,B("#8fa196")));
                    if(state=="failed"){var why=T(Data.Get(step,"failure"),12,Ink);why.Margin=new Thickness(0,6,0,0);card.Children.Add(why);}
                    string artifact=Path.Combine(directory,Data.Get(step,"artifact").Replace('/',Path.DirectorySeparatorChar));
                    if(state=="done"&&File.Exists(artifact)) {
                        string summary="";
                        try{var handoff=Data.Read(artifact);summary=Data.Get(handoff,"summary");if(summary=="")summary=Data.Get(handoff,"handoff");}catch{}
                        if(summary!=""){var said=T("What it did: "+(summary.Length>320?summary.Substring(0,317)+"…":summary),12,Ink);said.Margin=new Thickness(0,6,0,0);said.LineHeight=18;card.Children.Add(said);}
                        string capture=artifact;
                        var view=Button("Read the full handoff",delegate{ReadFile(capture);});view.HorizontalAlignment=HorizontalAlignment.Left;view.Margin=new Thickness(0,8,0,0);card.Children.Add(view);
                    }
                    var border=Card(card,state=="running"?Gold:state=="failed"?B("#655438"):Line);border.Margin=new Thickness(0,0,0,10);body.Children.Add(border);
                }
                // Live updates from the AI (its own plain-language messages, handoffs and status).
                if(working||steps.Any(t=>Data.Get(t,"status")=="done")) {
                    var feedTitle=T(working?"Live from the AI":"Latest updates",15,Ink);feedTitle.FontWeight=FontWeights.SemiBold;feedTitle.Margin=new Thickness(0,8,0,6);body.Children.Add(feedTitle);
                    var agents=new HashSet<string>(steps.Select(t=>Data.Get(t,"agent")));
                    var lines=AgentUpdates(directory,agents,steps);
                    if(lines.Count==0)body.Children.Add(T(working?"The AI has just started. Its updates appear here as it works.":"No saved updates for this workshop.",12,Muted));
                    foreach(var item in lines.Skip(Math.Max(0,lines.Count-10)).Reverse()) body.Children.Add(FeedEntry(item));
                }
            };
            var openWorker=Primary("Open AI worker",StartWork);openWorker.Margin=new Thickness(0,0,8,0);bottom.Children.Add(openWorker);
            var close=Button("Close",delegate{window.Close();});close.IsCancel=true;bottom.Children.Add(close);
            var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1.2)};
            timer.Tick+=delegate{refresh();};
            window.Loaded+=delegate{refresh();timer.Start();};
            window.Closed+=delegate{timer.Stop();if(stationWindow==window)stationWindow=null;};
            window.Show();
        }

        // The AI worker for this task is really running (its status says so and its process is alive),
        // even if no stage is marked running at this moment (between two steps).
        static bool WorkerActive(string jobDirectory) {
            try {
                var status=Data.Read(Path.Combine(jobDirectory,"worker-status.json"));
                if(Data.Get(status,"status")!="running")return false;
                int pid;
                if(!Int32.TryParse(Data.Get(status,"pid"),out pid))return false;
                using(var process=Process.GetProcessById(pid))return !process.HasExited;
            } catch { return false; }
        }
        // A new task made from an existing one keeps the owner's notes, but not the previous task's one-off rules
        // ("Design-only task"), stale preview-signup notes once a real signup link exists, or duplicate lines.
        internal static void CleanCopiedBrief(Dictionary<string,object> input) {
            bool realSignup=Data.Get(input,"signup_url").StartsWith("https://",StringComparison.OrdinalIgnoreCase);
            var kept=new List<string>();
            foreach(string raw in Data.Get(input,"additional_instructions").Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)) {
                string line=raw.Trim();
                if(line==""||line.StartsWith("Design-only task",StringComparison.OrdinalIgnoreCase))continue;
                if(realSignup&&System.Text.RegularExpressions.Regex.IsMatch(line,@"preview-only signup|#signup-preview|Live registration is pending",System.Text.RegularExpressions.RegexOptions.IgnoreCase))continue;
                if(!kept.Contains(line,StringComparer.OrdinalIgnoreCase))kept.Add(line);
            }
            input["additional_instructions"]=String.Join("\n",kept);
            input.Remove("website_folder");
        }
        void DeleteSelectedTask() {
            if(state==null||String.IsNullOrEmpty(job))return;
            string directory=JobDirectory;
            string name=ProjectName(state);
            if(!ShowTaskDialog("Delete task?",name,"This removes the task from the list. Its files and any published website will stay in place.",
                "Delete task"))return;
            try {
                var latest=Data.Read(Path.Combine(directory,"state.json"));
                string workerLock=Path.Combine(directory,"worker.lock");
                if(Data.Rows(latest,"tasks").Any(task=>Data.Get(task,"status")=="running")||
                    workerWindows.Values.Any(w=>w.Busy&&String.Equals(w.JobDirectory,directory,StringComparison.OrdinalIgnoreCase))||
                    WorkerActive(directory))
                    throw new InvalidOperationException("Stop the worker for this task before removing it.");
                if((File.GetAttributes(directory)&FileAttributes.ReparsePoint)!=0)
                    throw new InvalidOperationException("This task points to a linked folder and cannot be removed here.");
                WorkerWindow open;
                if(workerWindows.TryGetValue(directory,out open))open.Close();
                string marker=Path.Combine(directory,DeletedTaskMarker);
                if(!File.Exists(marker))using(File.Open(marker,FileMode.CreateNew,FileAccess.Write,FileShare.Read)) {}
                filter="all";
                fingerprint="";
                Refresh(true);
            } catch(Exception error) {
                ShowTaskDialog("Couldn’t delete task",null,error.Message,null);
            }
        }

        bool ShowTaskDialog(string title,string taskName,string message,string confirmLabel) {
            var dialog=new Window {
                Title=title,Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner,
                WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,SizeToContent=SizeToContent.Height,
                Width=440,ShowInTaskbar=false,Background=Panel,Foreground=Ink,
                FontFamily=FontFamily
            };
            var body=new StackPanel {Margin=new Thickness(23,19,23,19)};
            dialog.Content=new Border { Background=Panel,BorderBrush=Line,BorderThickness=new Thickness(1),Child=body };
            var heading=T(title,22,Gold);
            heading.FontWeight=FontWeights.SemiBold;
            body.Children.Add(heading);
            if(!String.IsNullOrWhiteSpace(taskName)) {
                var task=T(taskName,14,Ink);
                task.Margin=new Thickness(0,10,0,0);
                body.Children.Add(task);
            }
            var detail=T(message,13,Muted);
            detail.Margin=new Thickness(0,8,0,18);
            body.Children.Add(detail);
            var actions=new WrapPanel {HorizontalAlignment=HorizontalAlignment.Right};
            var cancel=Button(confirmLabel==null?"Close":"Cancel",dialog.Close);
            cancel.IsCancel=true;
            cancel.IsDefault=true;
            cancel.MinWidth=84;
            actions.Children.Add(cancel);
            if(confirmLabel!=null) {
                var confirm=Button(confirmLabel,delegate {dialog.DialogResult=true;});
                confirm.Foreground=Gold;
                confirm.BorderBrush=Gold;
                confirm.MinWidth=100;
                confirm.Margin=new Thickness(8,0,0,0);
                actions.Children.Add(confirm);
            }
            body.Children.Add(actions);
            dialog.Loaded+=delegate {cancel.Focus();};
            return dialog.ShowDialog()==true;
        }

        void UpgradeTeam(){try{Data.Queue("upgrade-team","--job",JobDirectory);fingerprint="";Refresh(true);}catch(Exception error){Popup.Show(this,error.Message,"Agent team");}}
        void ShowAgentTeam(){
            if(state==null)return;var window=new Window{Title="Agent team - Agentic Studio",Owner=this,Width=760,Height=750,MaxHeight=SystemParameters.WorkArea.Height-40,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Panel,Foreground=Ink};var wrap=new StackPanel{Margin=new Thickness(25)};window.Content=new ScrollViewer{Content=wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};wrap.Children.Add(T(tasks.Count+" agents assigned",24,Ink));wrap.Children.Add(T("One role per agent. Each agent receives saved work from the previous role. Optional specialists follow the brief. The desktop AI worker executes these assignments sequentially.",12,Muted));var next=tasks.FirstOrDefault(t=>Data.Get(t,"status")!="done");
            foreach(var task in tasks){int index=tasks.IndexOf(task);var body=new StackPanel();body.Children.Add(T((index+1).ToString("00")+"  "+Data.TaskTitle(task),16,Ink));body.Children.Add(T(Data.Get(task,"agent")+"  /  "+Data.Get(task,"status"),10,Gold));body.Children.Add(T(Data.TaskDescription(task),12,Muted));body.Children.Add(T("Receives: "+(index==0?"Your brief":Data.Get(tasks[index-1],"agent"))+"   ->   Passes to: "+(index+1<tasks.Count?Data.Get(tasks[index+1],"agent"):"You"),10,Muted));string instructions=Data.Get(task,"instruction_file");if(instructions!=""){string file=Path.Combine(Data.Root,instructions.Replace('/',Path.DirectorySeparatorChar));if(File.Exists(file))body.Children.Add(Button("View role instructions",delegate{ReadFile(file);}));}if(task==next){string assigned=Data.Get(task,"agent");body.Children.Add(Button("Open AI worker",StartWork));}var card=Card(body,task==next?Gold:Line);card.Margin=new Thickness(0,14,0,0);wrap.Children.Add(card);}
            wrap.Children.Add(Button("Close",delegate{window.Close();}));window.ShowDialog();
        }
        // One AI worker window per website, so up to 3 websites can be built at the same time.
        void StartWork(){
            string target=String.IsNullOrEmpty(job)?"":JobDirectory;
            WorkerWindow existing;
            if(workerWindows.TryGetValue(target,out existing)){existing.Show();existing.Activate();workerWindow=existing;return;}
            foreach(var idle in workerWindows.Values.Where(w=>!w.Busy).ToList())idle.Close();
            var window=new WorkerWindow(target){Owner=this};
            workerWindows[target]=window; workerWindow=window;
            window.Closed+=delegate{workerWindows.Remove(target);if(workerWindow==window)workerWindow=workerWindows.Values.LastOrDefault();};
            window.Show();
        }
        void OpenFolder(){if(String.IsNullOrEmpty(job))return;Process.Start(new ProcessStartInfo("explorer.exe","\""+JobDirectory+"\""){UseShellExecute=true});}
        void EditContent(){
            if(brief==null){Popup.Show(this,"Create a website task first, then open Content writer.","Content writer");return;}
            if(tasks.Any(t=>Data.Get(t,"status")=="running")){Popup.Show(this,"Wait for the active agent to finish before changing content.","Content in use");return;}
            var window=new Window{Title="Content writer - Agentic Studio",Owner=this,Width=750,Height=800,MaxHeight=SystemParameters.WorkArea.Height-40,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Panel,Foreground=Ink};
            var wrap=new StackPanel{Margin=new Thickness(28)};window.Content=new ScrollViewer{Content=wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};var heading=T("Your words. The right place.",25,Ink);heading.FontWeight=FontWeights.SemiBold;wrap.Children.Add(heading);var explanation=T("Paste your copy in separate blocks. The agent maps each block to a page and section while keeping its wording exact.",12,Muted);explanation.LineHeight=20;explanation.Margin=new Thickness(0,10,0,0);wrap.Children.Add(explanation);
            var editor=new ContentEditor(brief,Button);wrap.Children.Add(editor);var effect=T("Saving queues the content stage and later checks again. It does not launch workers or deploy a website by itself.",11,Muted);effect.LineHeight=18;effect.Margin=new Thickness(0,22,0,0);wrap.Children.Add(effect);var errorText=T("",11,Gold);errorText.Margin=new Thickness(0,12,0,0);wrap.Children.Add(errorText);
            var buttons=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,18,0,0)};var save=Button("Save & queue content",delegate{
                string file=Path.Combine(Data.Root,"desktop","content-"+Guid.NewGuid().ToString("N")+".json");try{var supplied=editor.Collect();Data.Save(file,supplied);Data.Queue("set-content","--job",JobDirectory,"--input",file);fingerprint="";Refresh(true);window.Close();Popup.Show(this,"Your text is saved. Open the AI worker and select Start or continue; the AI places your exact text on the website and checks it.","Content writer",MessageBoxButton.OK,MessageBoxImage.Information);}catch(Exception error){errorText.Text=error.Message;}finally{if(File.Exists(file))File.Delete(file);}
            });save.Background=Gold;save.Foreground=B("#202723");buttons.Children.Add(save);var cancel=Button("Cancel",delegate{window.Close();});cancel.Margin=new Thickness(10,0,0,0);buttons.Children.Add(cancel);wrap.Children.Add(buttons);window.ShowDialog();
        }
        void Retry(){
            if(String.IsNullOrWhiteSpace(Data.Get(brief,"business"))||String.IsNullOrWhiteSpace(Data.Get(brief,"offer"))||String.IsNullOrWhiteSpace(Data.Get(brief,"project_name"))||Data.Get(brief,"project_name")=="Replace with your website name"){EditBrief(false);return;}
            Data.Queue("retry","--job",JobDirectory);Refresh(true);Popup.Show(this,"Ready to try again.\n\nOpen the AI worker and select Start or continue to run this step again.","Ready to retry",MessageBoxButton.OK,MessageBoxImage.Information);
        }
        void ReadFile(string file){
            var window=new Window{Title=Path.GetFileName(file)+" — Agentic Studio",Owner=this,Width=850,Height=650,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Panel,Foreground=Ink};var grid=new Grid{Margin=new Thickness(22)};grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});grid.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});var title=T(Path.GetFileName(file),20,Ink);title.Margin=new Thickness(0,0,0,18);grid.Children.Add(title);var text=new TextBox{Text=File.ReadAllText(file),IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,FontFamily=new FontFamily("Consolas"),FontSize=12,Foreground=Ink,Background=Bg,BorderBrush=Line,Padding=new Thickness(16)};Grid.SetRow(text,1);grid.Children.Add(text);window.Content=grid;window.ShowDialog();
        }
        string DeploymentFolder(string value)
        {
            string project = Path.GetFullPath(Path.Combine(Data.Root, value.Trim()));
            string sites = Path.GetFullPath(Path.Combine(Data.Root, "sites")) + Path.DirectorySeparatorChar;
            if (!project.StartsWith(sites, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(project))
                throw new Exception("Choose an existing website folder inside this workspace's sites folder.");
            return project;
        }
        void ShowVercelSetup()
        {
            var window = new Window {
                Title = "Vercel setup", Owner = this, Width = 620, SizeToContent = SizeToContent.Height,
                Background = Panel, Foreground = Ink, WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            var panel = new StackPanel { Margin = new Thickness(26) };
            window.Content = panel;
            panel.Children.Add(T(Data.Get(brief, "project_path"), 14, Ink));
            AddVercelSetup(panel, delegate { return DeploymentFolder(Data.Get(brief, "project_path")); });
            var close = Button("Close", delegate { window.Close(); });
            close.IsCancel = true;
            panel.Children.Add(close);
            window.ShowDialog();
        }
        void AddVercelSetup(StackPanel panel, Func<string> projectFolder)
        {
            var setup = new StackPanel();
            setup.Children.Add(T("Vercel connection", 17, Ink));
            var status = T("Sign in, then link the folder to the intended Vercel team and project.", 13, Muted);
            status.Margin = new Thickness(0, 6, 0, 10);
            setup.Children.Add(status);
            var actions = new WrapPanel();
            setup.Children.Add(actions);
            actions.Children.Add(Button("Sign in to Vercel", delegate {
                OpenVercelCommand("vercel.cmd login", Data.Root);
                status.Text = "Finish sign-in in the Vercel window, then select Check setup.";
            }));
            actions.Children.Add(Button("Link project", delegate {
                string project = projectFolder();
                if (File.Exists(Path.Combine(project, ".vercel", "project.json"))) {
                    status.Text = "This folder already has a Vercel binding. Use Check setup to see its project information.";
                    return;
                }
                OpenVercelCommand("vercel.cmd link --cwd \"%AGENTIC_VERCEL_FOLDER%\"", project);
                status.Text = "Choose the intended team and existing project in the Vercel window, then select Check setup.";
            }));
            var check = new Button { Content = "Check setup", Padding = new Thickness(13, 9, 13, 9) };
            actions.Children.Add(check);
            check.Click += async delegate {
                check.IsEnabled = false;
                status.Text = "Checking Vercel authentication...";
                try {
                    string account = await System.Threading.Tasks.Task.Run(new Func<string>(CheckVercelAccount));
                    string project = projectFolder();
                    string binding = Path.Combine(project, ".vercel", "project.json");
                    if (!File.Exists(binding)) {
                        status.Text = account + " This folder still needs a project link.";
                        return;
                    }
                    var projectInfo = Data.Read(binding);
                    string projectName = Data.Get(projectInfo, "projectName");
                    string projectId = Data.Get(projectInfo, "projectId");
                    status.Text = String.IsNullOrWhiteSpace(projectId) ? account + " The project link is incomplete." :
                        account + " Linked project: " + (String.IsNullOrWhiteSpace(projectName) ? projectId : projectName) + ".";
                } catch (Exception error) { status.Text = error.Message; }
                finally { check.IsEnabled = true; }
            };
            panel.Children.Add(Card(setup, Line));
        }
        static void OpenVercelCommand(string command, string directory)
        {
            // Keep command lookup outside the website folder and provide the path as data.
            var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /v:off /k " + command) {
                WorkingDirectory = Environment.SystemDirectory, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Normal
            };
            info.EnvironmentVariables["AGENTIC_VERCEL_FOLDER"] = directory;
            Process.Start(info);
        }
        static string CheckVercelAccount()
        {
            var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c vercel.cmd whoami") {
                WorkingDirectory = Environment.SystemDirectory, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            using (var process = Process.Start(info))
            {
                var output = process.StandardOutput.ReadToEndAsync();
                var errors = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(12000)) {
                    process.Kill();
                    throw new Exception("Vercel did not respond. Check your connection and try again.");
                }
                if (process.ExitCode == 9009)
                    throw new Exception("Vercel CLI is missing from PATH. Install the CLI and reopen Studio.");
                if (process.ExitCode != 0)
                    throw new Exception("Vercel could not verify your sign-in. Sign in again or refresh the token configured for the worker.");
                string account = output.Result.Trim();
                errors.GetAwaiter().GetResult();
                return System.Text.RegularExpressions.Regex.IsMatch(account, @"\A[A-Za-z0-9._-]{1,100}\z")
                    ? "Signed in as " + account + "." : "Vercel sign-in verified.";
            }
        }
        string BuiltSite {
            get { return FindStaticBuild(JobDirectory); }
        }
        internal static string FindStaticBuild(string directory) {
            string site=Path.Combine(directory,"site");
            return new[]{Path.Combine(site,"dist"),Path.Combine(site,"public"),site,
                Path.Combine(directory,"dist"),Path.Combine(directory,"public")}
                .FirstOrDefault(path=>File.Exists(Path.Combine(path,"index.html")));
        }
        // One shared website folder per domain; tasks without a domain keep their own copy.
        string EditableSite { get {
            string domain=brief==null?"":WebsiteDomain(brief);
            return domain==""?Path.Combine(Data.Root,"sites",job+"-manual"):WebsiteCopy.Folder(Data.Root,domain);
        } }
        // Returns the folder to edit or deploy: creates the shared domain website if needed and offers this
        // task's changes (only the files the task added or changed). Null when the user cancels.
        string PrepareWebsite() {
            string domain=WebsiteDomain(brief), folder=EditableSite;
            if(domain=="") { SiteEditor.PrepareCopy(BuiltSite,folder); return folder; }
            var sameDomain=ReadWebsiteJobs().Where(item=>item.Domain==domain).ToList();
            if(!File.Exists(Path.Combine(folder,"index.html"))) {
                if(Directory.Exists(folder)&&Directory.EnumerateFileSystemEntries(folder).Any())
                    throw new Exception("The shared website folder for "+domain+" is missing index.html: "+folder);
                if(Directory.Exists(folder))Directory.Delete(folder);
                var sources=new List<string>();
                foreach(var item in sameDomain) {
                    string directory=Path.Combine(Data.Root,"jobs",item.Id);
                    sources.Add(FindStaticBuild(directory));
                    sources.Add(Path.Combine(Data.Root,"sites",item.Id+"-manual"));
                }
                WebsiteCopy.Seed(folder,sources);
                foreach(var item in sameDomain) {
                    string directory=Path.Combine(Data.Root,"jobs",item.Id), build=FindStaticBuild(directory);
                    if(build!=null)WebsiteCopy.MarkApplied(directory,build,"included-when-shared-website-was-created",new string[0]);
                }
                if(sameDomain.Count>1)Popup.Show(this,"All tasks for "+domain+" now share one website. For every page, the most recently edited version was kept, so your latest edits and every task's new posts are in it.\n\nFrom now on, editing or deploying from any "+domain+" task uses this same website, and a finished task only adds the pages it changed.",
                    "One website for "+domain,MessageBoxButton.OK,MessageBoxImage.Information);
            }
            string built=BuiltSite;
            if(built!=null&&!WebsiteCopy.AlreadyApplied(JobDirectory,built)) {
                var baseline=WebsiteCopy.ReadManifest(Path.Combine(JobDirectory,"artifacts",WebsiteCopy.BaselineFile));
                var changes=WebsiteCopy.Changes(built,folder,baseline,Data.Get(brief,"blog_path"),Data.Get(brief,"homepage_scope")!="preserve");
                List<string> chosen;
                if(!WebsiteCopy.Review(this,ProjectName(state),domain,changes,Button,Panel,Ink,Muted,out chosen))return null;
                WebsiteCopy.Apply(built,folder,chosen,folder+"-backups");
                WebsiteCopy.MarkApplied(JobDirectory,built,chosen.Count>0?"applied":"kept-website",chosen);
            }
            return folder;
        }
        bool CanEditSite {
            get {
                return tasks.Any(t => Data.Get(t, "agent") == "development-agent" && Data.Get(t, "status") == "done") &&
                    !tasks.Any(t => Data.Get(t, "status") == "running") && BuiltSite!=null;
            }
        }
        void OpenSiteEditor()
        {
            if (!CanEditSite) throw new Exception("Finish the static website build and pause active agents before editing.");
            string folder = PrepareWebsite();
            if (folder == null) return;
            var editor = new SiteEditor(folder, WebsiteDomain(brief)!=""?WebsiteDomain(brief):ProjectName(state), Button, Data.Get(brief,"content_mode"),brief,JobDirectory) { Owner = this };
            if (editor.ShowDialog() == true) ShowDeployer(folder);
        }
        void ShowDeployer() {
            string edited=EditableSite;
            if(CanEditSite) {
                if(File.Exists(Path.Combine(edited,"index.html"))||tasks.Any(t=>Data.Get(t,"agent")=="qa-agent"&&Data.Get(t,"status")=="done")) {
                    string website=PrepareWebsite();
                    if(website!=null)ShowDeployer(website);
                    return;
                }
            }
            ShowDeployer(null);
        }
        void ShowDeployer(string manualFolder){
            if(brief==null)return;
            if((manualFolder == null && !tasks.Any(t=>Data.Get(t,"agent")=="qa-agent"&&Data.Get(t,"status")=="done"))||tasks.Any(t=>Data.Get(t,"status")=="running")){Popup.Show(this,"Finish the website build and quality checks before deploying. Your AI worker can complete those first.","Vercel deployer");return;}
            if (manualFolder != null) {
                string folderPath=DeploymentFolder(manualFolder);
                string domain=WebsiteDomain(brief);
                if(domain!="") {
                    var candidates=ReadWebsiteJobs().Where(item=>item.Domain==domain&&item.Id!=job)
                        .Select(item=>Path.Combine(Data.Root,"sites",item.Id+"-manual"));
                    VercelDeployWindow.ReuseWebsiteBinding(folderPath,candidates);
                }
                var manual = new VercelDeployWindow(folderPath,JobDirectory,ProjectName(state),
                    Button,Panel,Ink,Muted,Gold,delegate { OpenVercelCommand("vercel.cmd login",Data.Root); },
                    Data.Get(brief,"blog_path"),domain) { Owner=this };
                manual.ShowDialog();
                return;
            }
            if(String.IsNullOrWhiteSpace(Data.Get(brief,"project_path"))) {
                ShowTaskDialog("Website build unavailable",ProjectName(state),
                    "Agentic Studio could not find a reviewed website build for this task. Open the task folder and check the development handoff for the build output.",null);
                return;
            }
            var window=new Window{Title="Publish website",Owner=this,Width=630,Height=520,Background=Panel,Foreground=Ink,WindowStartupLocation=WindowStartupLocation.CenterOwner};var panel=new StackPanel{Margin=new Thickness(26)};window.Content=panel;panel.Children.Add(T("Deploy your reviewed website",23,Ink));panel.Children.Add(T("The deployer checks your Vercel account, project binding and build, publishes the selected target, and records the actual URL. No terminal or VS Code is needed.",12,Muted));
            panel.Children.Add(T("Website project folder",12,Muted));var folder=new TextBox{Text=Data.Get(brief,"project_path"),Padding=new Thickness(10),Margin=new Thickness(0,8,0,15)};panel.Children.Add(folder);var target=new ComboBox{Margin=new Thickness(0,6,0,15)};target.Items.Add("Preview - test on Vercel");target.Items.Add("Production - publish to live domains");target.SelectedIndex=0;panel.Children.Add(target);var consent=new CheckBox{Content="I authorize deployment of this reviewed website to the selected target.",Foreground=Ink,Margin=new Thickness(0,12,0,15)};panel.Children.Add(consent);var feedback=T("Preview is selected by default. Production also checks canonical URLs and indexing settings.",12,Muted);panel.Children.Add(feedback);
            window.Height = 660;
            window.MaxHeight = SystemParameters.WorkArea.Height - 35;
            window.Content = null;
            window.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            AddVercelSetup(panel, delegate { return DeploymentFolder(folder.Text); });
            panel.Children.Add(Button("Create deployment task",delegate{try{
                if(consent.IsChecked!=true)throw new Exception("Select the authorization checkbox to create a deployment task.");string project=DeploymentFolder(folder.Text);
                var input=new Dictionary<string,object>(brief);input["project_name"]=Data.Get(brief,"project_name")+" - Vercel deployment";input["project_path"]=project;input["request"]="Deploy only the reviewed existing website to Vercel. Follow templates/VERCEL-DEPLOY.md. Do not create new website content or run other roles.";input["deployment_authorized"]=true;input["deployment_provider"]="vercel";input["deployment_target"]=target.SelectedIndex==0?"preview":"production";input["source_job"]=JobDirectory;input["additional_instructions"]="This deployment task supersedes inherited deployment instructions. Use only its selected Vercel target; preserve project binding and stop for missing access or failed verification.";if(target.SelectedIndex==1)input["additional_instructions"]=Data.Get(input,"additional_instructions")+" Production only: before deploying, create the IndexNow key file in the output (templates/INDEXING.md). After the verified release, the separate indexing agent checks the live site and submits it to search engines.";
                string id="deploy-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,4),directory=Path.Combine(Data.Root,"jobs",id),temp=Path.Combine(Data.Root,"desktop","brief-"+Guid.NewGuid().ToString("N")+".json");Data.Save(temp,input);try{Data.Queue("init","--brief",temp,"--job",directory);}finally{File.Delete(temp);}var state=Data.Read(Path.Combine(directory,"state.json"));var release=Data.Rows(state,"tasks").Single(t=>Data.Get(t,"agent")=="release-agent");release["title"]="Vercel deployer";release["responsibility"]="Deploy the reviewed website to Vercel and verify its real URL.";var indexing=Data.Rows(state,"tasks").FirstOrDefault(t=>Data.Get(t,"agent")=="indexing-agent");state["tasks"]=target.SelectedIndex==1&&indexing!=null?new[]{release,indexing}:new[]{release};Data.Save(Path.Combine(directory,"state.json"),state);job=id;fingerprint="";Refresh(true);window.Close();StartWork();
            }catch(Exception error){feedback.Text=error.Message;}}));panel.Children.Add(Button("Cancel",delegate{window.Close();}));window.ShowDialog();
        }
        void EditBrief(bool create,bool blogOnly=false,bool affiliateOnly=false){
            if(!create&&brief==null){EditBrief(true);return;}
            if(!create&&tasks.Any(t=>Data.Get(t,"status")=="running"||Data.Get(t,"status")=="done")){Popup.Show(this,"These details are locked once the AI has started working. To change direction, create a new task for this website.","Details are locked");return;}
            var input=create?Data.Read(Path.Combine(Data.Root,"templates","brief.json")):new Dictionary<string,object>(brief);var existingAuthors=new List<Dictionary<string,object>>();{object authorsValue;if(input.TryGetValue("authors",out authorsValue)&&authorsValue is System.Collections.IEnumerable&&!(authorsValue is string))existingAuthors=((System.Collections.IEnumerable)authorsValue).Cast<object>().OfType<Dictionary<string,object>>().ToList();if(existingAuthors.Count>0){input["author_name"]=Data.Get(existingAuthors[0],"name");input["author_role"]=Data.Get(existingAuthors[0],"job_title");input["author_url"]=Data.Get(existingAuthors[0],"url");}}
            if(blogOnly&&brief!=null){input=new Dictionary<string,object>(brief);CleanCopiedBrief(input);input["homepage_scope"]="preserve";input["project_name"]=Data.Get(brief,"project_name")+" - Blog update";input["request"]="Add blog posts to the existing website. Preserve existing pages and design; inspect the project before editing.";input["existing_site"]=Data.Get(brief,"domain")==""?Data.Get(brief,"existing_site"):Data.Get(brief,"domain");input["blog_enabled"]=true;input["deployment_authorized"]=false;input["content_mode"]="agent";input["content_blocks"]=new object[0];input["workflow_team"]="specialist";}
            if(affiliateOnly&&create&&brief!=null){input=new Dictionary<string,object>(brief);CleanCopiedBrief(input);input["homepage_scope"]="preserve";input["project_name"]=Data.Get(brief,"project_name")+" - Affiliate update";input["request"]="Add or update only the supplied affiliate links in the existing website. Preserve existing pages, wording and design. Inspect existing source first; no publishing is authorized.";input["blog_enabled"]=false;input["content_mode"]="agent";input["content_blocks"]=new object[0];input["deployment_authorized"]=false;}
            var window=new Window{Title=create?"New website — Agentic Studio":"Website details — Agentic Studio",Owner=this,Width=640,Height=790,MaxHeight=SystemParameters.WorkArea.Height-40,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Panel,Foreground=Ink};
            var wrap=new StackPanel{Margin=new Thickness(30)};window.Content=new ScrollViewer{Content=wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};wrap.Children.Add(Eyebrow("NEW WEBSITE"));var title=T(create?"What are we building?":"Update the website details",25,Ink);title.FontWeight=FontWeights.SemiBold;title.Margin=new Thickness(0,12,0,10);wrap.Children.Add(title);wrap.Children.Add(T("1. Describe your task.  2. Add optional links or blog posts.  3. Start your agents.",12,Muted));
            var advancedFields=new StackPanel();var inputs=new Dictionary<string,TextBox>();string[] keys={"project_name","business","offer","audience","conversion_goal","signup_url","target_country","language","domain","existing_site","project_path","author_name","author_role","author_url","additional_instructions"};string[] captions={"Website name *","What is your website about? *","What do you offer visitors? *","Who is it for? (your audience)","What should visitors do? (e.g. sign up, call, buy)","Signup URL (optional, needed for a live Sign up button)","Target country","Language","Your domain (e.g. example.com)","Existing site URL (for updates)","Website folder on this computer (only for updates)","Author name (shown as By … on posts and pages)","Author role or expertise (e.g. Mobile games editor)","Author profile link (optional: an About page or public profile)","Anything else the AI should know?"};
            for(int i=0;i<keys.Length;i++){string key=keys[i];var fieldPanel=(key=="domain"||key=="existing_site"||key=="project_path"||key=="target_country"||key=="language"||key.StartsWith("author_"))?advancedFields:wrap;var label=T(captions[i],11,Muted);label.Margin=new Thickness(0,17,0,7);fieldPanel.Children.Add(label);string value=Data.Get(input,key);if(key=="project_name"&&value=="Replace with your website name")value="";var tb=new TextBox{Text=value,Background=B("#0e1418"),Foreground=Ink,BorderBrush=Line,Padding=new Thickness(11),FontSize=12,CaretBrush=Gold};if(key=="additional_instructions"){tb.AcceptsReturn=true;tb.Height=75;tb.TextWrapping=TextWrapping.Wrap;}System.Windows.Automation.AutomationProperties.SetName(tb,captions[i]);inputs[key]=tb;fieldPanel.Children.Add(tb);}
            wrap.Children.Add(new Expander{Header="Website details (optional)",Content=advancedFields,Foreground=Ink,Margin=new Thickness(0,18,0,0)});
            var publishingEditor=new PublishingEditor(input,Button,blogOnly);
            if(blogOnly)wrap.Children.Insert(3,publishingEditor);else wrap.Children.Add(publishingEditor);
            var autoIndex=new CheckBox{Content=blogOnly?"Tell Google and other search engines about new posts automatically after I publish live":"Tell Google and other search engines about my pages automatically after I publish live",IsChecked=Data.Get(input,"indexing_submission")!="off",Foreground=Ink,Margin=new Thickness(0,16,0,0)};
            System.Windows.Automation.AutomationProperties.SetName(autoIndex,"Automatic search engine submission");
            if(blogOnly)wrap.Children.Insert(4,autoIndex);else wrap.Children.Add(autoIndex);
            // Homepage article length and human writing voice (templates/WRITING-VOICE.md).
            var lengthTargets=new List<int>{2500,3500,4500,5000};
            var lengthLabels=new List<string>{"About 2,500 words (2,000–3,000)","About 3,500 words (3,000–4,000)","About 4,500 words (4,000–5,000) · recommended","Up to 5,000 words (4,500–5,000)"};
            int currentTarget;bool hasTarget=int.TryParse(Data.Get(input,"homepage_word_target"),out currentTarget)&&currentTarget>=2000&&currentTarget<=5000;
            if(hasTarget&&!lengthTargets.Contains(currentTarget)){lengthTargets.Add(currentTarget);lengthLabels.Add("About "+currentTarget.ToString("N0")+" words (custom)");}
            var lengthPicker=new ComboBox();ConfigureWebsitePicker(lengthPicker,"Homepage article length");foreach(var label in lengthLabels)lengthPicker.Items.Add(label);
            lengthPicker.SelectedIndex=lengthTargets.IndexOf(hasTarget?currentTarget:4500);
            var humanVoice=new CheckBox{Content="Write like a real person: no AI-sounding phrases (checked automatically before the website is finished)",IsChecked=Data.Get(input,"writing_voice")!="off",Foreground=Ink,Margin=new Thickness(0,14,0,0)};
            var fastMode=new CheckBox{Content="Fast mode: build in about 15 minutes (several steps per AI session, quicker thinking for simple steps). Untick for the slower, thorough mode.",IsChecked=Data.Get(input,"workflow_speed")!="thorough"&&(create||Data.Get(input,"workflow_speed")=="fast"),Foreground=Ink,Margin=new Thickness(0,10,0,0)};
            System.Windows.Automation.AutomationProperties.SetName(fastMode,"Fast mode");
            System.Windows.Automation.AutomationProperties.SetName(humanVoice,"Human writing voice");
            if(!blogOnly&&!affiliateOnly){var lengthCaption=T("Homepage article length",11,Muted);lengthCaption.Margin=new Thickness(0,17,0,0);wrap.Children.Add(lengthCaption);wrap.Children.Add(lengthPicker);}
            if(blogOnly)wrap.Children.Insert(5,humanVoice);else wrap.Children.Add(humanVoice);
            if(blogOnly)wrap.Children.Insert(6,fastMode);else wrap.Children.Add(fastMode);
            if(affiliateOnly)window.Loaded+=delegate{publishingEditor.BringIntoView();};
            var contentEditor=new ContentEditor(input,Button);wrap.Children.Add(new Expander{Header="Use my own text (optional)",Content=contentEditor,IsExpanded=Data.Get(input,"content_mode")=="provided"||Data.Get(input,"content_mode")=="hybrid",Foreground=Ink,Margin=new Thickness(0,18,0,0)});
            var errorText=T("",11,Gold);errorText.Margin=new Thickness(0,16,0,0);wrap.Children.Add(errorText);
            var buttons=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,20,0,0)};var submit=Button(create?(blogOnly?"Create blog task ↗":affiliateOnly?"Create affiliate task ↗":"Create website ↗"):"Save and continue ↗",delegate{
                try{
                    foreach(string key in keys)input[key]=inputs[key].Text.Trim();
                    // Site author (byline + Person schema on posts and pages)
                    string authorName=Data.Get(input,"author_name");
                    if(authorName!=""){var others=existingAuthors.Skip(1).Where(a=>!String.Equals(Data.Get(a,"name"),authorName,StringComparison.OrdinalIgnoreCase)).Cast<object>().ToList();var first=existingAuthors.Count>0?new Dictionary<string,object>(existingAuthors[0]):new Dictionary<string,object>{{"bio",""}};first["name"]=authorName;first["job_title"]=Data.Get(input,"author_role");first["url"]=Data.Get(input,"author_url");others.Insert(0,first);input["authors"]=others;}
                    else if(existingAuthors.Count>0)input["authors"]=existingAuthors.Skip(1).Cast<object>().ToList();
                    foreach(string key in new[]{"author_name","author_role","author_url"})input.Remove(key);
                    string signup=Data.Get(input,"signup_url");
                    Uri signupAddress;
                    if(signup!=""&&(!Uri.TryCreate(signup,UriKind.Absolute,out signupAddress)||signupAddress.Scheme!="https"||
                        signupAddress.IsLoopback||signupAddress.UserInfo!="")) {
                        errorText.Text="Enter the full HTTPS signup URL, or leave it blank for a preview.";
                        inputs["signup_url"].BringIntoView();
                        inputs["signup_url"].Focus();
                        return;
                    }
                    if(create&&!blogOnly&&!affiliateOnly) {
                        string domain=WebsiteDomain(input);
                        if(domain!="") {
                            var existing=ReadWebsiteJobs().Where(item=>item.Domain==domain).ToList();
                            if(existing.Count>0) {
                                if(Popup.Show(window,domain+" already has a website in Agentic Studio. Open it now?",
                                    "Website already exists",MessageBoxButton.YesNo,MessageBoxImage.Information)==MessageBoxResult.Yes) {
                                    window.Close();
                                    SelectWebsiteJob(PreferredWebsiteJob(existing).Id);
                                }
                                return;
                            }
                        }
                    }
                    if(String.IsNullOrWhiteSpace(Data.Get(input,"project_name"))||String.IsNullOrWhiteSpace(Data.Get(input,"business"))||String.IsNullOrWhiteSpace(Data.Get(input,"offer"))){errorText.Text="Enter a website name, business or topic, and offer.";return;}foreach(var setting in publishingEditor.Collect())input[setting.Key]=setting.Value;foreach(var supplied in contentEditor.Collect())input[supplied.Key]=supplied.Value;
                    input["indexing_submission"]=autoIndex.IsChecked==true?"after_production_deploy":"off";
                    if(!blogOnly&&!affiliateOnly&&lengthPicker.SelectedIndex>=0)input["homepage_word_target"]=lengthTargets[lengthPicker.SelectedIndex];
                    input["writing_voice"]=humanVoice.IsChecked==true?"human":"off";
                    input["workflow_speed"]=fastMode.IsChecked==true?"fast":"thorough";
                    if(create){
                        input["workflow_team"]="specialist";string sharedWebsite=WebsiteDomain(input)==""?"":WebsiteCopy.Folder(Data.Root,WebsiteDomain(input));if(sharedWebsite!=""&&File.Exists(Path.Combine(sharedWebsite,"index.html")))input["website_folder"]=sharedWebsite.Substring(Data.Root.Length+1).Replace('\\','/');else input.Remove("website_folder");string id="site-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,4);string temp=Path.Combine(Data.Root,"desktop","brief-"+Guid.NewGuid().ToString("N")+".json");Data.Save(temp,input);try{Data.Queue("init","--brief",temp,"--job",Path.Combine(Data.Root,"jobs",id));}finally{File.Delete(temp);}if(sharedWebsite!=""&&File.Exists(Path.Combine(sharedWebsite,"index.html")))WebsiteCopy.SaveBaseline(Path.Combine(Data.Root,"jobs",id),sharedWebsite);job=id;
                    }else{
                        var latest=Data.Read(Path.Combine(JobDirectory,"state.json"));var rows=Data.Rows(latest,"tasks");if(rows.Any(t=>Data.Get(t,"status")=="running"||Data.Get(t,"status")=="done"))throw new Exception("An agent has started this job. Reopen intake before revising the brief.");Data.Save(Path.Combine(JobDirectory,"brief.json"),input);latest["project_name"]=Data.Get(input,"project_name");var events=Data.Rows(latest,"events");events.Add(new Dictionary<string,object>{{"at",DateTime.UtcNow.ToString("o")},{"action","brief_updated"},{"stage","01"},{"reason","Website brief saved in Agentic Studio desktop"}});latest["events"]=events;Data.Save(Path.Combine(JobDirectory,"state.json"),latest);if(rows.First(t=>Data.Get(t,"status")!="done")["status"].ToString()=="failed")Data.Queue("retry","--job",JobDirectory);
                    }
                    if(!create&&Data.Get(input,"workflow_team")=="specialist")Data.Queue("upgrade-team","--job",JobDirectory);filter="all";fingerprint="";Refresh(true);window.Close();StartWork();
                }catch(Exception error){errorText.Text=error.Message;}
            });submit.Background=Gold;submit.Foreground=B("#202723");buttons.Children.Add(submit);var cancel=Button("Cancel",delegate{window.Close();});cancel.Margin=new Thickness(10,0,0,0);buttons.Children.Add(cancel);wrap.Children.Add(buttons);window.ShowDialog();
        }
        // Hidden check: render the Search engines window for a domain to a PNG, then exit.
        public void SearchSnapshot(string domain,string file){var w=new SearchWindow(JobDirectory,domain,"",Button,Panel,Ink,Muted,delegate{},null,delegate{}){Owner=this};var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(12)};timer.Tick+=delegate{timer.Stop();var bitmap=new RenderTargetBitmap((int)w.ActualWidth,(int)w.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render((Visual)w.Content);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using(var stream=File.Create(file))encoder.Save(stream);Application.Current.Shutdown();};w.Loaded+=delegate{timer.Start();};w.Show();}
        // Hidden check: open a workshop popup and render it to a PNG, then exit.
        public void StationSnapshot(string station,string file){ShowStation(station);var w=stationWindow;var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3)};timer.Tick+=delegate{timer.Stop();if(w!=null){var bitmap=new RenderTargetBitmap((int)w.ActualWidth,(int)w.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render((Visual)w.Content);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using(var stream=File.Create(file))encoder.Save(stream);}Application.Current.Shutdown();};timer.Start();}
        // Hidden check: render the Colors & fonts window for a folder to a PNG, then exit.
        public void ThemeSnapshot(string folder,string file){var w=new ThemeWindow(folder,"example.com",Button,Panel,Ink,Muted,Gold){Owner=this};var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};timer.Tick+=delegate{timer.Stop();var bitmap=new RenderTargetBitmap((int)w.ActualWidth,(int)w.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render((Visual)w.Content);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using(var stream=File.Create(file))encoder.Save(stream);Application.Current.Shutdown();};w.Loaded+=delegate{timer.Start();};w.Show();}
        // Hidden check: render the website editor for a folder to a PNG, then exit.
        public void EditorSnapshot(string folder,string file){var editor=new SiteEditor(folder,"example.com",Button){Owner=this};var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3)};timer.Tick+=delegate{timer.Stop();var bitmap=new RenderTargetBitmap((int)editor.ActualWidth,(int)editor.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render((Visual)editor.Content);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using(var stream=File.Create(file))encoder.Save(stream);Application.Current.Shutdown();};editor.Loaded+=delegate{timer.Start();};editor.Show();}
        public void Snapshot(string file){var bitmap=new RenderTargetBitmap((int)ActualWidth,(int)ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render((Visual)Content);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using(var stream=File.Create(file))encoder.Save(stream);}
    }
    public static class Program {
        [STAThread]public static void Main(string[] args){
            try{
                RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
                Prerequisites.UseBundledRuntime();
                if(args.Length==1&&args[0]=="--install-dependencies"){Environment.ExitCode=Prerequisites.InstallAllHeadless();return;}
                if(args.Length==2&&args[0]=="--prereq-test"){File.WriteAllText(Path.Combine(args[1],"prereq-test-result.txt"),Prerequisites.SelfTest(args[1]));return;}
                if(args.Length>0&&args[0]=="--vercel-window-test"){File.WriteAllText(Path.Combine(Data.Root,"desktop","vercel-window-test-result.txt"),VercelDeployWindow.SelfCheck());return;}
                if(args.Length>0&&args[0]=="--site-editor-test"){File.WriteAllText(Path.Combine(Data.Root,"desktop","site-editor-test-result.txt"),SiteEditor.SelfCheck());return;}
                if(args.Length>0&&args[0]=="--theme-test"){File.WriteAllText(Path.Combine(Data.Root,"desktop","theme-test-result.txt"),SiteTheme.SelfCheck());return;}
                if(args.Length>0&&args[0]=="--publishing-test"){File.WriteAllText(Path.Combine(Data.Root,"desktop","publishing-test-result.txt"),PublishingEditor.SelfCheck());return;}
                if(args.Length>0&&args[0]=="--scene-test"){File.WriteAllText(Path.Combine(Data.Root,"desktop","scene-test-result.txt"),OfficeScene.SelfCheck());return;}
                if(args.Length>0&&args[0]=="--office-preview"){new Application().Run(OfficeScene.PreviewWindow());return;}
                if(args.Length>0&&args[0]=="--self-test"){
                    var state=Data.Read(Path.Combine(Data.Root,"jobs","first-site","state.json"));var tasks=Data.Rows(state,"tasks");if(tasks.Count!=11)throw new Exception("Expected 11 stages");if(tasks.Select(t=>Data.TaskGroup(t)).Distinct().Count()!=6)throw new Exception("Expected six stations");Data.Queue("status","--job",Path.Combine(Data.Root,"jobs","first-site"));File.WriteAllText(Path.Combine(Data.Root,"desktop","self-test-result.txt"),"PASS: native JSON loading, 11 stages, six station groups, and Node queue interoperability.");return;
                }
                var app=new Application();using(var theme=File.OpenRead(Path.Combine(Data.Root,"desktop","Theme.xaml")))app.Resources.MergedDictionaries.Add((ResourceDictionary)System.Windows.Markup.XamlReader.Load(theme));app.DispatcherUnhandledException+=delegate(object sender,DispatcherUnhandledExceptionEventArgs e){File.WriteAllText(Path.Combine(Data.Root,"desktop","error.log"),e.Exception.ToString());Popup.Show(e.Exception.Message,"Agentic Studio");e.Handled=true;};var window=new Studio();
                if(args.Length==3&&args[0]=="--search-snapshot"){window.Loaded+=delegate{var t=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};t.Tick+=delegate{t.Stop();window.SearchSnapshot(args[1]=="-"?"":args[1],args[2]);};t.Start();};}
                if(args.Length==3&&args[0]=="--station-snapshot"){window.Loaded+=delegate{var t=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};t.Tick+=delegate{t.Stop();window.StationSnapshot(args[1],args[2]);};t.Start();};}
                if(args.Length==3&&args[0]=="--theme-snapshot"){window.Loaded+=delegate{window.ThemeSnapshot(args[1],args[2]);};}
                if(args.Length==3&&args[0]=="--editor-snapshot"){window.Loaded+=delegate{window.EditorSnapshot(args[1],args[2]);};}
                if(args.Length==2&&args[0]=="--snapshot"){var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3)};timer.Tick+=delegate{timer.Stop();window.Snapshot(args[1]);};window.Loaded+=delegate{timer.Start();};}
                app.Run(window);
            }catch(Exception error){File.WriteAllText(Path.Combine(Data.Root,"desktop","error.log"),error.ToString());Environment.ExitCode=1;if(args.Length==0||!args[0].EndsWith("test"))MessageBox.Show(error.Message,"Agentic Studio could not start");}
        }
    }
}
