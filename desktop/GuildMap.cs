using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace AgenticStudio {
    internal sealed class GuildMap : Viewbox {
        readonly Dictionary<string, Button> stations = new Dictionary<string, Button>();
        readonly Dictionary<string, Button> workshops = new Dictionary<string, Button>();
        readonly Dictionary<string, Button> pins = new Dictionary<string, Button>();
        readonly Dictionary<string, string> names = new Dictionary<string, string>();
        readonly Image[] walkers = new Image[4];
        readonly DrawingImage[,] strides = new DrawingImage[4,3];
        readonly ScaleTransform[] facing = new ScaleTransform[4];
        readonly Canvas minimap = new Canvas { Width = 144, Height = 76, ClipToBounds = true };
        readonly Ellipse[] mapDots = new Ellipse[4];
        readonly Rectangle mapView = new Rectangle { Stroke = Brushes.LemonChiffon, StrokeThickness = 1, IsHitTestVisible = false };
        readonly DrawingImage landscape = Landscape();
        readonly ScaleTransform scale = new ScaleTransform(1,1);
        readonly TranslateTransform pan = new TranslateTransform();
        readonly Stopwatch walkClock = new Stopwatch();
        readonly DispatcherTimer animation = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(40) };
        static readonly Point[] streets = { new Point(21,211), new Point(699,211), new Point(699,362), new Point(21,362) };
        internal double Zoom { get { return scale.ScaleX; } }
        internal const double MinimumZoom = .75, MaximumZoom = 1.8;
        internal bool CanPan { get { return Zoom > 1; } }
        internal event Action ZoomChanged;
        string selectedStation = "all";

        protected override AutomationPeer OnCreateAutomationPeer() {
            return new FrameworkElementAutomationPeer(this);
        }

        internal GuildMap(Func<string, Action, Button> makeButton, Action<string> select) {
            var canvas = new Canvas { Width = 720, Height = 380, ClipToBounds = true };
            canvas.Children.Add(new Image { Source = landscape, Width = 720, Height = 380, IsHitTestVisible = false });
            minimap.Children.Add(new Image { Source = landscape, Width = 144, Height = 76 });
            minimap.Children.Add(mapView);
            for (int i = 0; i < walkers.Length; i++) {
                for (int pose = 0; pose < 3; pose++) strides[i,pose] = RobotFrame(i,pose-1);
                facing[i] = new ScaleTransform(1,1);
                walkers[i] = new Image { Width = 32, Height = 43, Source = strides[i,1], IsHitTestVisible = false,
                    RenderTransformOrigin = new Point(.5,.5), RenderTransform = facing[i] };
                canvas.Children.Add(walkers[i]);
                mapDots[i] = new Ellipse { Width = 5, Height = 5, Fill = Paint("#FFF4BC"), Stroke = Paint("#392833"), StrokeThickness = 1 };
                minimap.Children.Add(mapDots[i]);
            }
            var keys = new[] { "dock", "planning", "research", "work", "review", "complete" };
            var titles = new[] { "Intake", "Planning", "Research", "Production", "Review", "Release" };
            for (int i = 0; i < keys.Length; i++) {
                string key = keys[i], name = titles[i];
                names.Add(key, name);
                int x = 120 + i % 3 * 240, y = 111 + i / 3 * 176;
                Action pick = delegate { select(key); };

                var workshop = makeButton("", pick);
                workshop.Width = 120;
                workshop.Height = 106;
                workshop.Padding = new Thickness(0);
                workshop.IsTabStop = false;
                System.Windows.Automation.AutomationProperties.SetName(workshop,"Open "+name+" workshop");
                Canvas.SetLeft(workshop, x-60);
                Canvas.SetTop(workshop, y-86);
                workshops.Add(key,workshop);
                canvas.Children.Add(workshop);

                var button = makeButton(name, pick);
                button.Width = 152;
                button.Height = 40;
                button.FontSize = 15;
                button.Padding = new Thickness(3);
                Canvas.SetLeft(button, x-76);
                Canvas.SetTop(button, y+22);
                stations.Add(key, button);
                canvas.Children.Add(button);

                var pin = makeButton("",pick);
                pin.Width = pin.Height = 13;
                pin.Padding = new Thickness(0);
                System.Windows.Automation.AutomationProperties.SetName(pin,"Show "+name+" from minimap");
                Canvas.SetLeft(pin,x/5.0-6.5);
                Canvas.SetTop(pin,(y-18)/5.0-6.5);
                pins.Add(key,pin);
                minimap.Children.Add(pin);
                foreach(var control in new[]{button,workshop,pin}) {
                    control.MouseEnter += delegate { UpdateHighlight(key); };
                    control.MouseLeave += delegate { UpdateHighlight(key); };
                }
            }
            Child = canvas;
            RenderTransformOrigin = new Point(.5,.5);
            var transform = new TransformGroup();
            transform.Children.Add(scale);
            transform.Children.Add(pan);
            RenderTransform = transform;
            UpdateMapView();
            PlaceVillagers(0);
            animation.Tick += delegate {
                var window = Window.GetWindow(this);
                if (window != null && window.WindowState == WindowState.Minimized) { walkClock.Stop(); return; }
                walkClock.Start();
                PlaceVillagers(walkClock.Elapsed.TotalSeconds);
            };
            IsVisibleChanged += delegate { UpdateAnimation(); };
            SizeChanged += delegate { PanBy(new Vector()); };
            Loaded += delegate { UpdateAnimation(); };
            Unloaded += delegate { animation.Stop(); walkClock.Stop(); };
            Update(new Dictionary<string, string>(), "all");
        }

        internal void SetZoom(double zoom) {
            scale.ScaleX = scale.ScaleY = Math.Max(MinimumZoom, Math.Min(MaximumZoom, zoom));
            PanBy(new Vector());
            if (ZoomChanged != null) ZoomChanged();
        }

        internal void PanBy(Vector delta) {
            double fitted=Math.Min(ActualWidth / 720, ActualHeight / 380);
            double limitX=Math.Max(0,(720*fitted*Zoom-ActualWidth)/2);
            double limitY=Math.Max(0,(380*fitted*Zoom-ActualHeight)/2);
            pan.X=Math.Max(-limitX,Math.Min(limitX,pan.X+delta.X));
            pan.Y=Math.Max(-limitY,Math.Min(limitY,pan.Y+delta.Y));
            UpdateMapView();
        }

        internal FrameworkElement Minimap() {
            var border = new Border { Child = minimap, BorderBrush = Paint("#D6AB62"),
                BorderThickness = new Thickness(1), Padding = new Thickness(3), Background = Paint("#272B20"),
                ToolTip = "Choose a marker to see its station. The outline shows the zoom area." };
            System.Windows.Automation.AutomationProperties.SetName(border,"Village minimap");
            return border;
        }

        internal string StationName(string key) {
            return names.ContainsKey(key) ? names[key] : "All stages";
        }

        void UpdateHighlight(string key) {
            bool active = key == selectedStation;
            var card=stations[key];
            var workshop=workshops[key];
            var pin=pins[key];
            bool hover=card.IsMouseOver||workshop.IsMouseOver||pin.IsMouseOver;
            var border = Paint(active||hover ? "#FFE2A0" : "#B88D60");
            card.BorderBrush=border;
            card.BorderThickness=new Thickness(active?2:1);
            workshop.Background=active?Paint("#24FFE2A0"):hover?Paint("#36FFEFC0"):Brushes.Transparent;
            workshop.BorderBrush=active||hover?border:Brushes.Transparent;
            workshop.BorderThickness=new Thickness(active?2:1);
            pin.BorderBrush=border;
            pin.BorderThickness=new Thickness(active||hover?2:1);
            pin.Background=active?Paint("#F3C771"):card.Background;
        }

        void UpdateMapView() {
            double fitted = Math.Min(ActualWidth / 720, ActualHeight / 380);
            double ratioX = fitted > 0 ? Math.Min(1, ActualWidth / (720 * fitted * Zoom)) : 1 / Math.Max(1,Zoom);
            double ratioY = fitted > 0 ? Math.Min(1, ActualHeight / (380 * fitted * Zoom)) : 1 / Math.Max(1,Zoom);
            mapView.Width = 144 * ratioX;
            mapView.Height = 76 * ratioY;
            double offsetX=fitted > 0 ? pan.X/(fitted*Zoom*5) : 0;
            double offsetY=fitted > 0 ? pan.Y/(fitted*Zoom*5) : 0;
            Canvas.SetLeft(mapView,(144 - mapView.Width) / 2-offsetX);
            Canvas.SetTop(mapView,(76 - mapView.Height) / 2-offsetY);
        }

        internal static string SelfCheck() {
            string selected = "";
            var map = new GuildMap((title, select) => {
                var button = new Button { Content = title };
                button.Click += delegate { select(); };
                return button;
            }, key => selected = key);
            map.SetZoom(4);
            if (map.Zoom != 1.8) throw new Exception("Upper village zoom limit failed.");
            if (map.mapView.Width >= map.minimap.Width) throw new Exception("Minimap zoom outline did not shrink.");
            map.SetZoom(.2);
            if (map.Zoom != .75) throw new Exception("Lower village zoom limit failed.");
            map.Measure(new Size(720,380));
            map.Arrange(new Rect(0,0,720,380));
            map.SetZoom(1.8);
            double minimapLeft=Canvas.GetLeft(map.mapView);
            map.PanBy(new Vector(10000,0));
            if (Math.Abs(map.pan.X-288)>.01 || Canvas.GetLeft(map.mapView)>=minimapLeft)
                throw new Exception("Village pan bounds or minimap tracking failed.");
            map.SetZoom(1);
            if (map.Zoom != 1 || map.CanPan || map.pan.X != 0 || map.pan.Y != 0)
                throw new Exception("Village zoom and pan reset failed.");
            map.stations["research"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (selected != "research") throw new Exception("Village station selection failed.");
            map.workshops["work"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (selected != "work") throw new Exception("Clicking a workshop did not select the station.");
            map.pins["complete"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (selected != "complete") throw new Exception("Clicking a minimap pin did not select the station.");
            double before = Canvas.GetLeft(map.walkers[0]);
            var pose = map.walkers[0].Source;
            map.PlaceVillagers(1);
            if (Canvas.GetLeft(map.walkers[0]) <= before || StreetPosition(690).X != 699)
                throw new Exception("Villagers did not follow the street.");
            map.PlaceVillagers(1.2);
            if (map.walkers[0].Source == pose) throw new Exception("The walk animation did not change sprite frames.");
            return "PASS: 2D village, zoom and pan bounds and reset, workshop, station and minimap selection, and walking sprites.";
        }

        void UpdateAnimation() {
            if (IsLoaded && IsVisible) animation.Start();
            else { animation.Stop(); walkClock.Stop(); }
        }

        static Point StreetPosition(double distance) {
            for (int i = 0; i < streets.Length; i++) {
                Vector segment = streets[(i + 1) % streets.Length] - streets[i];
                if (distance < segment.Length) return streets[i] + segment * (distance / segment.Length);
                distance -= segment.Length;
            }
            return streets[0];
        }

        void PlaceVillagers(double elapsed) {
            double loop = 2 * ((streets[1] - streets[0]).Length + (streets[2] - streets[1]).Length);
            for (int i = 0; i < walkers.Length; i++) {
                double distance = (elapsed * 38 + i * loop / walkers.Length) % loop;
                Point position = StreetPosition(distance);
                double dx = StreetPosition((distance + 1) % loop).X - position.X;
                if (Math.Abs(dx) > .01) facing[i].ScaleX = dx < 0 ? -1 : 1;
                int beat = ((int)(elapsed * 8) + i) % 4;
                int frame = beat == 0 ? 0 : beat == 2 ? 2 : 1;
                walkers[i].Source = strides[i,frame];
                Canvas.SetLeft(walkers[i], Math.Round(position.X) - 16);
                Canvas.SetTop(walkers[i], Math.Round(position.Y) - 39);
                Canvas.SetLeft(mapDots[i], position.X / 5 - 2.5);
                Canvas.SetTop(mapDots[i], position.Y / 5 - 2.5);
            }
        }

        internal void Update(IDictionary<string, string> states, string selected) {
            selectedStation=selected;
            foreach (var station in stations) {
                string state;
                states.TryGetValue(station.Key, out state);
                string label = state == "running" ? "Working" : state == "failed" ? "Needs review" :
                    state == "done" ? "Complete" : state == "pending" ? "Queued" : "No stages";
                var text = new StackPanel();
                text.Children.Add(new TextBlock { Text = names[station.Key], FontWeight = FontWeights.SemiBold,
                    TextAlignment = TextAlignment.Center });
                text.Children.Add(new TextBlock { Text = label, FontSize = 11, Foreground = Paint("#EAD6AD"),
                    TextAlignment = TextAlignment.Center });
                station.Value.Content = text;
                System.Windows.Automation.AutomationProperties.SetName(station.Value,names[station.Key]+", "+label);
                string tooltip=names[station.Key]+" · "+label;
                station.Value.ToolTip=workshops[station.Key].ToolTip=pins[station.Key].ToolTip=tooltip;
                station.Value.Foreground = Paint("#FFF0CE");
                station.Value.Background = Paint(state == "running" ? "#305D59" : state == "failed" ? "#803C38" :
                    state == "done" ? "#3D553E" : "#443328");
                UpdateHighlight(station.Key);
            }
        }

        static SolidColorBrush Paint(string color) {
            var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(color);
            brush.Freeze();
            return brush;
        }

        static DrawingImage Landscape() {
            var drawing = new DrawingGroup();
            using (var dc = drawing.Open()) {
                dc.DrawImage(Terrain(), new Rect(0,0,720,380));
                var random = new Random(21);
                for (int i = 0; i < 35; i++)
                    Rect(dc, "#359FD6C3", random.Next(702), random.Next(224, 236), random.Next(4,15), 1);
                for (int i = 0; i < 3; i++) {
                    int x = 120 + 240 * i;
                    Rect(dc, "#8F6840", x - 18, 185, 36, 59);
                    for (int y = 189; y < 244; y += 6)
                        Rect(dc, "#CDA771", x - 15, y, 30, 5);
                }
                Rect(dc, "#B28B60", 9, 199, 702, 24);
                Rect(dc, "#DBBA80", 9, 203, 702, 16);
                for (int x = 12; x < 710; x += 12)
                    Rect(dc, "#BE9969", x, 203, 2, 16);
                Rect(dc, "#D5B27B", 9, 199, 702, 2);
                Rect(dc, "#79583D", 9, 221, 702, 2);
                foreach(int lamp in new[]{44,188,283,438,534,674}) {
                    Rect(dc,"#5C4A3A",lamp,191,2,13);
                    Rect(dc,"#634D39",lamp-3,186,8,7);
                    Rect(dc,"#FAE3A0",lamp-1,187,4,4);
                    Rect(dc,"#3C4239",lamp-4,185,10,2);
                }
                string[] roofs = { "#A65353", "#515988", "#77537E", "#475B81", "#946144", "#4C7166" };
                for (int i = 0; i < 6; i++) {
                    int x = i % 3 * 240 + 120, y = i / 3 * 176 + 111;
                    dc.DrawEllipse(Paint("#B2A179"),null,new Point(x,y+13),35,12);
                    for(int p=-2;p<=2;p++) {
                        Rect(dc,"#887C61",x+p*10-4,y+13,9,4);
                        Rect(dc,"#D4C4A0",x+p*10-4,y+13,8,2);
                    }
                    Workshop(dc, x, y, roofs[i], i);
                    Tree(dc, x - 84, y - 4);
                    Tree(dc, x + 83, y + 10);
                    for(int f=0;f<8;f++) {
                        int fx=x-87+random.Next(24), fy=y+12+random.Next(33);
                        Rect(dc, "#49673B", fx, fy+2, 1, 3);
                        Rect(dc, f%2==0?"#E9D3A2":"#D8A8CF", fx-1, fy, 3, 2);
                    }
                    dc.DrawImage(RobotFrame(i % 4,0), new Rect(x + 43,y - 17,27,36));
                }
            }
            drawing.Freeze();
            var image = new DrawingImage(drawing);
            image.Freeze();
            return image;
        }

        static BitmapSource Terrain() {
            const int width=720,height=380;
            var pixels = new byte[width*height*4];
            var random = new Random(83);
            for(int y=0;y<height;y++) {
                for(int x=0;x<width;x++) {
                    double ridge=Math.Sin(x*.055+y*.041)*4+Math.Sin(x*.18-y*.24)*2.5;
                    double river=Math.Abs(y-215-ridge*.55);
                    int lane=Math.Min(Math.Abs(x-120),Math.Min(Math.Abs(x-360),Math.Abs(x-600)));
                    double road=Math.Min(Math.Abs(y-362),Math.Min(Math.Abs(x-21),Math.Abs(x-699)));
                    if(y<211)road=100;
                    bool dirt=road<14+ridge||lane<13+ridge;
                    int noise=random.Next(-19,20)+(int)(Math.Sin(x*.43+y*.23)*4+ridge);
                    Color color=river<24 ? (river>19 ? Color.FromRgb(65,111,99) : Color.FromRgb(69,131,125)) :
                        dirt ? Color.FromRgb(201,160,88) : Color.FromRgb(94,129,64);
                    int index=(y*width+x)*4;
                    pixels[index]=(byte)(color.B+noise);
                    pixels[index+1]=(byte)(color.G+noise);
                    pixels[index+2]=(byte)(color.R+noise);
                    pixels[index+3]=255;
                }
            }
            var terrain=BitmapSource.Create(width,height,96,96,PixelFormats.Bgra32,null,pixels,width*4);
            terrain.Freeze();
            return terrain;
        }

        static void Workshop(DrawingContext dc, int x, int y, string roof, int station) {
            dc.DrawEllipse(Paint("#66403529"),null,new Point(x+10,y+9),60,12);
            Rect(dc, "#51483F", x - 46, y - 39, 92, 53);
            Rect(dc, "#C7BB94", x - 41, y - 35, 82, 45);
            Rect(dc, "#8F927F", x + 32, y - 35, 9, 45);
            Rect(dc, "#696C5E", x - 41, y + 5, 82, 5);
            Rect(dc, "#8A8C77", x + 27, y - 76, 12, 34);
            Rect(dc, "#444D48", x + 25, y - 79, 16, 5);
            Rect(dc, "#C6D3AA", x + 28, y - 74, 9, 2);
            Polygon(dc, "#403447", new Point(x - 57, y - 34), new Point(x, y - 85), new Point(x + 57, y - 34));
            Polygon(dc, roof, new Point(x - 48, y - 37), new Point(x, y - 79), new Point(x + 48, y - 37));
            Polygon(dc, "#32332129", new Point(x,y-79),new Point(x+48,y-37),new Point(x+7,y-37));
            for (int tile=1;tile<=4;tile++)
                Rect(dc,"#39F7CCAA",x-tile*9,y-78+tile*9,tile*18,1);
            Rect(dc, "#D4BE88", x - 46, y - 38, 92, 3);
            foreach(int offset in new[]{-39,38})
                Rect(dc, "#EEE1AA", x + offset, y - 28, 2, 2);
            Rect(dc, "#384643", x - 11, y - 17, 22, 27);
            Rect(dc, "#79897C", x - 8, y - 14, 16, 24);
            for(int slat=0;slat<4;slat++)
                Rect(dc, "#586C63", x - 8, y - 11 + slat*5, 16, 1);
            Rect(dc, "#424F48", x-13, y+9, 26, 4);
            Rect(dc, "#E0C46D", x-10, y+10, 5, 1);
            Rect(dc, "#E0C46D", x+5, y+10, 5, 1);
            foreach(int offset in new[]{-32,19}) {
                Rect(dc, "#384643", x+offset,y-20,14,13);
                Rect(dc, "#86B6A2", x+offset+2,y-18,10,9);
                Rect(dc, "#46776D", x+offset+2,y-12,10,3);
            }
            Rect(dc, "#424F48", x+43,y-4,12,14);
            Rect(dc, "#9EAE8E", x+46,y-6,6,4);
            Rect(dc, "#BFFFAD", x+46,y-2,5,2);
            StationSign(dc,x,y-27,station);
        }

        static void StationSign(DrawingContext dc,int x,int y,int station) {
            const string light="#FFE4A3";
            Rect(dc,"#353E38",x-9,y-7,18,14);
            Rect(dc,"#776B50",x-7,y-5,14,10);
            switch(station) {
                case 0:
                    Rect(dc,light,x-4,y,8,3);
                    Rect(dc,light,x-1,y-4,2,5);
                    break;
                case 1:
                    Rect(dc,light,x-4,y-3,8,1);
                    Rect(dc,light,x-4,y,8,1);
                    Rect(dc,light,x-4,y+3,5,1);
                    break;
                case 2:
                    dc.DrawEllipse(null,new Pen(Paint(light),1),new Point(x-1,y-1),3,3);
                    dc.DrawLine(new Pen(Paint(light),1),new Point(x+1,y+1),new Point(x+5,y+4));
                    break;
                case 3:
                    Polygon(dc,light,new Point(x+1,y-5),new Point(x-4,y+1),new Point(x,y+1),new Point(x-1,y+5),new Point(x+4,y-1),new Point(x,y-1));
                    break;
                case 4:
                    dc.DrawLine(new Pen(Paint(light),1.5),new Point(x-4,y),new Point(x-1,y+3));
                    dc.DrawLine(new Pen(Paint(light),1.5),new Point(x-1,y+3),new Point(x+4,y-3));
                    break;
                case 5:
                    Rect(dc,light,x-4,y-4,1,9);
                    Polygon(dc,light,new Point(x-3,y-4),new Point(x+5,y-4),new Point(x+3,y-1),new Point(x+5,y+1),new Point(x-3,y+1));
                    break;
            }
        }

        static void Tree(DrawingContext dc, int x, int y) {
            dc.DrawEllipse(Paint("#50523E32"),null,new Point(x+6,y+11),18,7);
            Rect(dc, "#65472E", x - 4, y - 15, 8, 26);
            Rect(dc, "#AF8050", x - 2, y - 6, 3, 15);
            dc.DrawEllipse(Paint("#364C31"),null,new Point(x,y-15),17,16);
            dc.DrawEllipse(Paint("#4F7440"),null,new Point(x-7,y-22),12,13);
            dc.DrawEllipse(Paint("#658D48"),null,new Point(x+4,y-25),11,12);
            dc.DrawEllipse(Paint("#88A65C"),null,new Point(x-7,y-28),7,5);
            dc.DrawEllipse(Paint("#B5B876"),null,new Point(x+1,y-33),4,2);
        }

        static DrawingImage RobotFrame(int outfit, int step) {
            var drawing = new DrawingGroup();
            using (var dc = drawing.Open()) {
                const string outline="#292A31", trim="#DBDBCE", metal="#9FA99F", darkMetal="#5E6B69";
                string[] shells = { "#BA674C", "#577B9B", "#A78A51", "#588663" };
                string[] lamps = { "#FFCE91", "#9BEEFF", "#FFEBA8", "#BFFFAD" };
                string shell=shells[outfit], lamp=lamps[outfit];
                Rect(dc,"#00000000",0,0,32,43);
                dc.DrawEllipse(Paint("#66403532"),null,new Point(16,39),12,3);
                int left=9-step*2, right=18+step*2;
                Rect(dc,outline,left,31,6,8+step);
                Rect(dc,outline,right,31,7,8-step);
                Rect(dc,darkMetal,left+1,32,4,5+step);
                Rect(dc,metal,right+1,32,5,5-step);
                Rect(dc,trim,left+1,36+step,3,1);
                Rect(dc,trim,right+2,36-step,3,1);
                Rect(dc,outline,5,24-step,6,9);
                Rect(dc,outline,23,24+step,6,9);
                Rect(dc,darkMetal,6,25-step,3,5);
                Rect(dc,metal,24,25+step,3,5);
                Polygon(dc,outline,new Point(9,22),new Point(24,22),new Point(26,29),new Point(22,35),new Point(11,35),new Point(7,29));
                Polygon(dc,shell,new Point(10,24),new Point(23,24),new Point(24,29),new Point(21,33),new Point(12,33),new Point(9,29));
                Rect(dc,darkMetal,13,26,8,5);
                Rect(dc,lamp,15,27,4,2);
                Rect(dc,outline,7,12,4,8);
                Rect(dc,outline,26,12,4,8);
                Rect(dc,shell,7,14,4,4);
                Rect(dc,shell,26,14,3,4);
                Polygon(dc,outline,new Point(11,6),new Point(24,6),new Point(28,11),new Point(28,20),new Point(24,24),new Point(11,24),new Point(6,20),new Point(6,11));
                Polygon(dc,metal,new Point(11,8),new Point(23,8),new Point(26,11),new Point(26,20),new Point(23,22),new Point(12,22),new Point(8,19),new Point(8,12));
                Rect(dc,trim,11,9,11,2);
                Polygon(dc,"#263737",new Point(12,12),new Point(25,12),new Point(25,18),new Point(22,20),new Point(13,20),new Point(10,17),new Point(10,14));
                Rect(dc,lamp,14,14,2,4);
                Rect(dc,lamp,21,14,2,4);
                Rect(dc,outline,15,2,2,6);
                Rect(dc,lamp,14,0,4,3);
                if (outfit==0) Rect(dc,shell,7,11,3,8);
                else if (outfit==1) Rect(dc,lamp,22,9,3,1);
                else if (outfit==2) Rect(dc,trim,19,4,5,3);
                else Rect(dc,shell,10,7,11,2);
            }
            drawing.Freeze();
            var image = new DrawingImage(drawing);
            image.Freeze();
            return image;
        }

        static void Rect(DrawingContext dc, string color, int x, int y, int width, int height) {
            dc.DrawRectangle(Paint(color), null, new Rect(x, y, width, height));
        }

        static void Polygon(DrawingContext dc, string color, params Point[] points) {
            var shape = new StreamGeometry();
            using (var path = shape.Open()) {
                path.BeginFigure(points[0], true, true);
                for (int i = 1; i < points.Length; i++) path.LineTo(points[i], true, false);
            }
            dc.DrawGeometry(Paint(color), null, shape);
        }
    }
}
