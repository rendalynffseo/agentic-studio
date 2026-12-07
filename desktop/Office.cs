using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace AgenticStudio {
    // One workflow step as the office needs it: which agent, its status and the task it handles.
    public sealed class OfficeTask { public string Role, Status, Title, Description, Group; }

    // Interactive 3D office: rooms (offices, meeting room, kitchen, game room, server room, reception,
    // research lab, lounge, open workspace) with one named character per AI agent. Characters walk to
    // their workstation and type while their step runs, wait in the lounge, take a break when done,
    // and stand and wave when a step needs the user's input. Click a character or its name tag.
    public partial class OfficeScene : Grid {
        sealed class Spot {
            public double X, Z, Facing; public string Pose = "stand"; public Point[] Chain;
            public SolidColorBrush ScreenColor, ScreenGlow; public Spot Alert, Visit; public RadialGradientBrush Pool; public bool Busy;
        }
        sealed class WayPoint { public Point P; public bool Hall; public WayPoint(Point p, bool hall) { P = p; Hall = hall; } }
        sealed class Person {
            public string Role, Name, JobTitle, Status = "idle", TaskTitle = "", TaskDescription = "", Group = "";
            public bool Active;
            public double X, Z, Heading, Phase, Seed, Lift, RoamAt;
            public Spot Target, From, Workstation, Idle;
            public List<WayPoint> Path = new List<WayPoint>();
            public readonly Model3DGroup Root = new Model3DGroup();
            public readonly TranslateTransform3D Move = new TranslateTransform3D(), Raise = new TranslateTransform3D();
            public readonly AxisAngleRotation3D Turn = Axis(0, 1, 0), HeadTurn = Axis(0, 1, 0),
                LeftThigh = Axis(1, 0, 0), RightThigh = Axis(1, 0, 0), LeftShin = Axis(1, 0, 0), RightShin = Axis(1, 0, 0),
                LeftArm = Axis(1, 0, 0), RightArm = Axis(1, 0, 0);
            public readonly SolidColorBrush RingColor = new SolidColorBrush(Colors.Transparent), RingGlow = new SolidColorBrush(Colors.Transparent);
            public readonly ScaleTransform3D RingScale = new ScaleTransform3D(1, 1, 1);
            public Button Tag; public TextBlock TagName, TagLine; public Ellipse TagDot;
            public string CurrentPose = "stand";
            // Staff (guard, manager) are not workflow agents: they follow their own routine.
            public bool Staff, Arrived, Carried, Held; public double DwellUntil, NextDwell, HoldUntil, DropLift; public string StaffLine = "", ArriveLine = ""; public int Route; public Person Visiting; public Color TagColor;
            public readonly Model3DGroup Body = new Model3DGroup();
            public readonly ScaleTransform3D EyeScale = new ScaleTransform3D(1, 1, 1, 0, 1.68, .136);
        }
        static AxisAngleRotation3D Axis(double x, double y, double z) { return new AxisAngleRotation3D(new Vector3D(x, y, z), 0); }

        // role, name, job title, shirt, hair, skin, pants, long hair
        static readonly string[][] Roster = {
            new[]{"queue-agent","Quinn","Intake coordinator","#4f8fd6","#2b1d14","#e8b896","#2f3442","0"},
            new[]{"planning-agent","Paige","Project lead","#c0504d","#6b3a1e","#f1c9a5","#3a3a44","1"},
            new[]{"setup-agent","Sam","Setup engineer","#5a9e6f","#1c1c1c","#c68f65","#3b3f2e","0"},
            new[]{"research-agent","Riley","Search researcher","#8064a2","#d8b45a","#f3d2b3","#2e3550","1"},
            new[]{"architecture-agent","Archer","Site architect","#d08a3c","#3b2a20","#8d5a3b","#40362c","0"},
            new[]{"template-selection-agent","Tess","Template curator","#2f9c9c","#b0442c","#f0c7a0","#33303a","1"},
            new[]{"content-agent","Cora","Content writer","#d36b8f","#4a2c1a","#e9b48e","#2c3140","1"},
            new[]{"content-placement-agent","Pia","Content editor","#9b7bd4","#1a1a1a","#a8754f","#3a3542","1"},
            new[]{"design-agent","Dani","Designer","#e0b33f","#7a3b2e","#f4d4b8","#2a2e3a","1"},
            new[]{"development-agent","Devon","Developer","#3e6fb0","#2a2a2a","#6e4630","#2b2b2b","0"},
            new[]{"technical-seo-agent","Theo","Technical SEO","#4c9a8a","#5b4636","#e2b18a","#3d3a33","0"},
            new[]{"qa-agent","Quincy","Quality reviewer","#c4553d","#e3c27a","#f2cfb0","#2f3442","0"},
            new[]{"accessibility-agent","Ada","Accessibility reviewer","#6aa84f","#3d2314","#b97f58","#323a4a","1"},
            new[]{"blog-planning-agent","Blair","Blog planner","#a64d79","#c98b4b","#efc9a8","#33333d","1"},
            new[]{"blog-writing-agent","Bree","Blog writer","#e07b39","#24180f","#8a5a3c","#2b3040","1"},
            new[]{"affiliate-agent","Alfie","Affiliate specialist","#7f8c3a","#6b4c2a","#f0c8a0","#3a342c","0"},
            new[]{"release-agent","Rex","Release manager","#3a3f8f","#1e1e1e","#d9a77f","#2a2a30","0"},
            new[]{"indexing-agent","Indy","Indexing specialist","#2e86c1","#8b5a2b","#f5d0b0","#30343f","1"},
            new[]{"measurement-agent","Mia","Analytics lead","#b03a5b","#2b1a10","#c48a62","#2e2e38","1"},
        };
        static readonly string[] CoreTeam = { "queue-agent", "planning-agent", "setup-agent", "research-agent", "architecture-agent",
            "content-agent", "development-agent", "technical-seo-agent", "qa-agent", "release-agent", "measurement-agent" };

        const double HallZ = -3.25;
        readonly Viewport3D viewport = new Viewport3D();
        readonly Canvas overlay = new Canvas();
        readonly Model3DGroup world = new Model3DGroup(), crowd = new Model3DGroup();
        readonly Dictionary<string, MeshGeometry3D> batches = new Dictionary<string, MeshGeometry3D>();
        readonly Dictionary<string, Material> materials = new Dictionary<string, Material>();
        readonly Dictionary<GeometryModel3D, Person> pick = new Dictionary<GeometryModel3D, Person>();
        readonly OrthographicCamera camera = new OrthographicCamera { UpDirection = new Vector3D(0, 1, 0) };
        readonly List<Person> people = new List<Person>();
        readonly List<Spot> lounge = new List<Spot>(), breakRoom = new List<Spot>(), desks = new List<Spot>(),
            ops = new List<Spot>(), meeting = new List<Spot>(), overflow = new List<Spot>();
        readonly List<Tuple<FrameworkElement, Point3D>> roomLabels = new List<Tuple<FrameworkElement, Point3D>>();
        Spot exec, lab, reception;
        Model3DGroup target; Person building;
        readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
        readonly Stopwatch clock = new Stopwatch();
        double last, time, yaw, pitch = 54, zoom = 1;
        static readonly Vector3D Home = new Vector3D(5, 0, 0);
        Vector3D pan = Home;
        Point downPoint, lastPoint; bool pressed, dragging, panning, firstUpdate = true;
        Person selected, following;
        bool jobStarted; IList<OfficeTask> lastTasks = new List<OfficeTask>();                                   // a step has run, so the whole team is at their desks
        readonly Random roamer = new Random(11);
        // Rooms the camera can be dropped into: name and floor rectangle (x, z, width, depth).
        static readonly Tuple<string, Rect>[] Rooms = {
            Tuple.Create("Executive office", new Rect(-16, -10, 6, 6)), Tuple.Create("Meeting room", new Rect(-10, -10, 6, 6)),
            Tuple.Create("Kitchen", new Rect(-4, -10, 6, 6)), Tuple.Create("Game room", new Rect(2, -10, 6, 6)),
            Tuple.Create("Server & publishing", new Rect(8, -10, 8, 6)), Tuple.Create("Reception", new Rect(-16, -2.5, 6, 6)),
            Tuple.Create("Research lab", new Rect(-16, 3.5, 6, 6.5)), Tuple.Create("Lounge", new Rect(-10, -2.5, 10, 12.5)),
            Tuple.Create("Workspace", new Rect(0, -2.5, 16, 12.5)), Tuple.Create("Research & SEO", new Rect(16, -10, 5, 6)),
            Tuple.Create("Quality & Release", new Rect(21, -10, 5, 6)), Tuple.Create("Design & Development", new Rect(16, -2.5, 5, 12.5)),
            Tuple.Create("Content", new Rect(21, -2.5, 5, 12.5)) };
        public static IEnumerable<string> RoomNames { get { return Rooms.Select(r => r.Item1); } }
        readonly Border cameraPin = new Border(), cameraGhost = new Border(), cameraGrip = new Border();
        readonly TextBlock cameraGhostText = new TextBlock();
        bool placingCamera; Point cameraDown;
        public string CameraView { get; private set; }   // "Following Riley", "Meeting room", or "" for the normal view
        readonly Border card = new Border();
        readonly TextBlock cardName = new TextBlock(), cardRole = new TextBlock(), cardStatus = new TextBlock(), cardTask = new TextBlock(), cardDescription = new TextBlock();
        public bool MotionEnabled { get; private set; }
        public double ZoomPercent { get { return zoom * 100; } }
        public string SelectedRole { get { return selected == null ? "" : selected.Role; } }
        public event Action ViewChanged;
        public event Action<string> AgentSelected;   // role, or "" when the selection is cleared
        public event Action<string> AgentDetails;    // "see this step" for a role

        public OfficeScene() {
            MotionEnabled = true; Focusable = true; FocusVisualStyle = null; ClipToBounds = true;
            System.Windows.Automation.AutomationProperties.SetAutomationId(this, "OfficeScene");
            System.Windows.Automation.AutomationProperties.SetName(this, "Interactive 3D office. Drag to rotate, right-drag to move, scroll to zoom.");
            Background = new RadialGradientBrush(C("#33402c"), C("#1c2219"));
            viewport.Camera = camera; viewport.IsHitTestVisible = true;
            BuildLights();
            // Draw order matters for the see-through layers: floor shadows over the floors, then people, then light pools.
            var visual = new ModelVisual3D { Content = world }; viewport.Children.Add(visual);
            viewport.Children.Add(new ModelVisual3D { Content = floorShadows });
            var people3d = new ModelVisual3D { Content = crowd }; viewport.Children.Add(people3d);
            viewport.Children.Add(new ModelVisual3D { Content = glows });
            Children.Add(viewport); Children.Add(overlay);
            BuildCard(); Children.Add(card);
            BuildCameraPin(); CameraView = "";
            BuildOffice();
            foreach (var pair in batches) {
                pair.Value.Freeze();
                var model = new GeometryModel3D(pair.Value, materials[pair.Key]); model.Freeze(); world.Children.Add(model);
            }
            batches.Clear();
            AttachNearbySpots(); BuildCars(); CreateStaff(); UpdateLighting();
            SizeChanged += delegate { UpdateCamera(); };
            Loaded += delegate { UpdateCamera(); clock.Start(); last = clock.Elapsed.TotalSeconds; timer.Start(); };
            Unloaded += delegate { timer.Stop(); clock.Stop(); };
            timer.Tick += delegate { Tick(); };
            LostMouseCapture += delegate { pressed = dragging = false; Cursor = null; EndCameraDrag(); DragUp(); };
            UpdateCamera();
        }

        protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() { return new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this); }

        // ---------- public API ----------
        public void Update(IList<OfficeTask> tasks) {
            lastTasks = tasks;
            jobStarted = tasks.Any(t => t.Status == "running" || t.Status == "done" || t.Status == "failed");
            var roles = tasks.Count == 0 ? CoreTeam.ToList() : tasks.Select(t => t.Role).Where(r => !String.IsNullOrEmpty(r)).Distinct().ToList();
            foreach (var role in roles) if (!people.Any(p => p.Role == role)) Create(role);
            foreach (var person in people) {
                if (person.Staff) continue;
                bool active = roles.Contains(person.Role);
                if (active != person.Active) {
                    person.Active = active;
                    if (active) crowd.Children.Add(person.Root); else crowd.Children.Remove(person.Root);
                    person.Tag.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
                    person.Target = null;
                }
                if (!active) continue;
                var mine = tasks.Where(t => t.Role == person.Role).ToList();
                var running = mine.FirstOrDefault(t => t.Status == "running");
                var failed = mine.FirstOrDefault(t => t.Status == "failed");
                var waiting = mine.FirstOrDefault(t => t.Status != "done");
                person.Status = mine.Count == 0 ? "idle" : running != null ? "running" : failed != null ? "failed" : waiting != null ? "pending" : "done";
                var shown = running ?? failed ?? waiting ?? mine.LastOrDefault();
                person.TaskTitle = shown == null ? "" : shown.Title ?? "";
                person.TaskDescription = shown == null ? "" : shown.Description ?? "";
                person.Group = shown == null ? "" : shown.Group ?? "";
            }
            AssignSpots();
            firstUpdate = false;
            foreach (var spot in desks.Concat(ops).Concat(meeting).Concat(departments.Values.SelectMany(d => d)).Concat(new[] { exec, lab, reception })) {
                bool on = people.Any(p => p.Active && p.Workstation == spot && (p.Status == "running" || p.Status == "failed"));
                bool busy = people.Any(p => p.Active && p.Workstation == spot && p.Status == "running");
                if (spot == exec && ManagerAtDesk()) on = busy = true;
                LightScreen(spot, on, busy);
            }
            foreach (var person in people) RefreshTag(person);
            if (selected != null && !selected.Active) Select(null, true); else ShowCard();
        }

        public void SelectRole(string role) { Select(people.FirstOrDefault(p => p.Active && p.Role == role), true); }
        static readonly Dictionary<string, string> TaskNames = new Dictionary<string, string> {
            {"queue-agent","Review the brief"},{"planning-agent","Plan the website"},{"setup-agent","Set up the project"},
            {"research-agent","Research what people search for"},{"architecture-agent","Map pages and keywords"},{"template-selection-agent","Choose the design template"},
            {"content-agent","Write the website copy"},{"content-placement-agent","Place your own text"},{"design-agent","Design the pages"},
            {"development-agent","Build the website"},{"technical-seo-agent","Check technical SEO"},{"qa-agent","Review quality"},
            {"accessibility-agent","Check accessibility"},{"blog-planning-agent","Plan the blog posts"},{"blog-writing-agent","Write the blog posts"},
            {"affiliate-agent","Add affiliate links"},{"release-agent","Prepare the release"},{"indexing-agent","Ask search engines to index"},{"measurement-agent","Measure the results"}};
        // Task titles saved as "Release agent" read better as what the agent does.
        public static string FriendlyTaskTitle(string role, string title) {
            string name;
            if ((String.IsNullOrEmpty(title) || title.Trim().EndsWith("agent", StringComparison.OrdinalIgnoreCase)) && TaskNames.TryGetValue(role ?? "", out name)) return name;
            return title ?? "";
        }
        public static string JobTitleFor(string role) { var row = Roster.FirstOrDefault(r => r[0] == role); return row != null ? row[2] : "AI specialist"; }
        public static Color ColorFor(string role) { var row = Roster.FirstOrDefault(r => r[0] == role); return C(row != null ? row[3] : "#4f8fd6"); }
        public bool ShowAgentCard = true;
        public void Follow(string role) { var p = people.FirstOrDefault(x => x.Active && x.Role == role); if (p == null) return; following = p; CameraView = "Following " + p.Name; if (zoom < 1.6) SetZoom(1.6); else UpdateCamera(); }
        public static string NameFor(string role) { var row = Roster.FirstOrDefault(r => r[0] == role); return row != null ? row[1] : Friendly(role); }
        public void SetZoom(double value) { zoom = Math.Max(.6, Math.Min(3, value)); UpdateCamera(); }
        public void Rotate(double horizontal, double vertical) { yaw = (yaw + horizontal) % 360; pitch = Math.Max(22, Math.Min(85, pitch + vertical)); UpdateCamera(); }
        public void MoveView(double horizontal, double vertical) {
            following = null; CameraView = "";
            var f = camera.LookDirection; f.Normalize(); var r = Vector3D.CrossProduct(f, camera.UpDirection); r.Normalize();
            var forward = new Vector3D(f.X, 0, f.Z); if (forward.Length < .001) forward = new Vector3D(-Math.Sin(yaw * Math.PI / 180), 0, -Math.Cos(yaw * Math.PI / 180)); forward.Normalize();
            double scale = camera.Width / Math.Max(1, ActualWidth);
            pan += (-r * horizontal + forward * vertical / Math.Max(.35, Math.Sin(pitch * Math.PI / 180))) * scale;
            pan = new Vector3D(Math.Max(-14, Math.Min(24, pan.X)), 0, Math.Max(-12, Math.Min(12, pan.Z)));
            UpdateCamera();
        }
        public void ResetView() { yaw = 0; pitch = 54; zoom = 1; pan = Home; following = null; CameraView = ""; UpdateCamera(); }
        public void ToggleMotion() { MotionEnabled = !MotionEnabled; if (ViewChanged != null) ViewChanged(); }

        // ---------- people ----------
        void Create(string role) {
            var row = Roster.FirstOrDefault(r => r[0] == role);
            int hash = Math.Abs(role.GetHashCode());
            string[] palette = { "#4f8fd6", "#c0504d", "#5a9e6f", "#8064a2", "#d08a3c", "#2f9c9c", "#d36b8f" };
            if (row == null) row = new[] { role, Friendly(role), "AI specialist", palette[hash % palette.Length], "#3a2a1e", "#e0b08a", "#30343f", (hash % 2).ToString() };
            var p = new Person { Role = role, Name = row[1], JobTitle = row[2], Seed = (hash % 1000) / 100.0 };
            BuildPerson(p, C(row[3]), C(row[4]), C(row[5]), C(row[6]), row[7] == "1");
            p.Workstation = WorkstationFor(role);
            BuildTag(p);
            people.Add(p);
        }
        static string Friendly(string role) {
            string text = (role ?? "agent").Replace("-agent", "").Replace('-', ' ').Trim();
            return text.Length == 0 ? "Agent" : Char.ToUpperInvariant(text[0]) + text.Substring(1);
        }
        // Planning happens in the meeting room, intake at reception, and every other agent works in their department office.
        // Agents without a department use the shared desks in the open workspace.
        Spot WorkstationFor(string role) {
            if (role == "planning-agent") return meeting[0];
            if (role == "queue-agent") return reception;
            string department;
            if (DepartmentOf.TryGetValue(role, out department)) {
                var own = departments[department].FirstOrDefault(s => !people.Any(p => p.Workstation == s));
                if (own != null) return own;
            }
            var free = desks.FirstOrDefault(s => !people.Any(p => p.Workstation == s));
            return free ?? desks[people.Count % desks.Count];
        }
        public static readonly string[] Departments = { "Research & SEO", "Quality & Release", "Design & Development", "Content" };
        static readonly Dictionary<string, string> DepartmentOf = new Dictionary<string, string> {
            {"research-agent","Research & SEO"},{"technical-seo-agent","Research & SEO"},{"indexing-agent","Research & SEO"},{"measurement-agent","Research & SEO"},
            {"qa-agent","Quality & Release"},{"accessibility-agent","Quality & Release"},{"release-agent","Quality & Release"},
            {"setup-agent","Design & Development"},{"architecture-agent","Design & Development"},{"template-selection-agent","Design & Development"},{"design-agent","Design & Development"},{"development-agent","Design & Development"},
            {"content-agent","Content"},{"content-placement-agent","Content"},{"blog-planning-agent","Content"},{"blog-writing-agent","Content"},{"affiliate-agent","Content"}};
        readonly Dictionary<string, List<Spot>> departments = new Dictionary<string, List<Spot>>();
        // Where the agent works, in words for the task panel.
        public static string PlaceFor(string role) {
            string department;
            if (role == "planning-agent") return "in the meeting room";
            if (role == "queue-agent") return "at the reception desk";
            if (DepartmentOf.TryGetValue(role ?? "", out department)) return "at their desk in the " + department + " office";
            return "at their desk in the workspace";
        }
        // Before the work starts the team waits in the lounge. Once a step has started everyone goes to their desk:
        // the agent on the current step types, the others sit ready. Finished agents take a break and wander around.
        bool AtDesk(Person p) { return p.Status == "running" || p.Status == "failed" || (jobStarted && p.Status == "pending"); }
        List<Spot> RoamSpots { get { return breakRoom.Concat(lounge).ToList(); } }
        void AssignSpots() {
            var active = people.Where(p => p.Active && !p.Staff).ToList();
            var taken = new HashSet<Spot>();
            Func<Person, List<Spot>> poolFor = p => p.Status == "done" ? RoamSpots : lounge;
            // Keep people where they are when their spot still fits, so a status change moves only the people it affects.
            foreach (var p in active) {
                if (AtDesk(p)) { p.Idle = null; continue; }
                if (p.Idle != null && poolFor(p).Contains(p.Idle) && !taken.Contains(p.Idle)) taken.Add(p.Idle); else p.Idle = null;
            }
            foreach (var p in active.Where(x => !AtDesk(x) && x.Idle == null)) {
                var pool = p.Status == "done" ? breakRoom : lounge;
                var choice = pool.FirstOrDefault(s => !taken.Contains(s)) ?? lounge.Concat(breakRoom).Concat(overflow).FirstOrDefault(s => !taken.Contains(s)) ?? overflow[0];
                p.Idle = choice; taken.Add(choice);
                p.RoamAt = time + 8 + roamer.NextDouble() * 10;
            }
            foreach (var p in active) {
                var spot = p.Status == "failed" ? p.Workstation.Alert : AtDesk(p) ? p.Workstation : p.Idle;
                if (p.Held || p.Carried) continue;   // put down by the user: they go back when their pause ends
                SendTo(p, spot, firstUpdate || p.Target == null);
            }
        }
        // A finished agent moves to another free break or lounge spot every so often.
        void Roam(Person p) {
            if (p.Status != "done" || p.Held || p.Carried || p.Path.Count > 0 || time < p.RoamAt) return;
            p.RoamAt = time + 12 + roamer.NextDouble() * 14;
            var taken = new HashSet<Spot>(people.Where(x => x.Active && x != p).SelectMany(x => new[] { x.Target, x.Idle }).Where(x => x != null));
            var free = RoamSpots.Where(x => !taken.Contains(x) && x != p.Target).ToList();
            if (free.Count == 0) return;
            var next = free[roamer.Next(free.Count)];
            p.Idle = next; SendTo(p, next, false);
        }
        // Agents at their desk who are not on the current step sit ready instead of typing.
        string PoseAt(Person p, Spot spot) { return spot == p.Workstation && p.Status != "running" && spot.Pose == "type" ? "sit" : spot.Pose; }
        void SendTo(Person p, Spot spot, bool instant) {
            if (p.Target == spot) return;
            var old = p.Target; p.Target = spot;
            if (instant || old == null) { p.X = spot.X; p.Z = spot.Z; p.Heading = spot.Facing; p.Path.Clear(); p.From = spot; Apply(p, PoseAt(p, spot)); return; }
            var path = new List<WayPoint>();
            int hall = p.Path.FindIndex(w => w.Hall);
            if (hall >= 0) path.AddRange(p.Path.Take(hall + 1));
            else if (p.From != null) for (int i = 0; i < p.From.Chain.Length; i++) path.Add(new WayPoint(p.From.Chain[i], i == p.From.Chain.Length - 1));
            for (int i = spot.Chain.Length - 1; i >= 0; i--) path.Add(new WayPoint(spot.Chain[i], i == spot.Chain.Length - 1));
            path.Add(new WayPoint(new Point(spot.X, spot.Z), false));
            p.Path = path;
        }
        void Tick() {
            double now = clock.Elapsed.TotalSeconds, dt = Math.Min(.1, Math.Max(0, now - last)); last = now;
            if (now - lightingCheckedAt > 20) { lightingCheckedAt = now; UpdateLighting(); }
            var window = Window.GetWindow(this);
            if (!IsVisible || (window != null && window.WindowState == WindowState.Minimized)) return;
            DragTick(dt);
            if (MotionEnabled) Step(dt);
            if (following != null) { pan += (new Vector3D(following.X, 0, following.Z) - pan) * Math.Min(1, dt * 4); UpdateCamera(); }
            else PositionTags();
        }
        void Step(double dt) {
            time += dt;
            foreach (var p in people) {
                if (!p.Active) continue;
                if (p.Carried) { Apply(p, "carried"); continue; }
                if (p.Held && time >= p.HoldUntil) ReleaseHeld(p);
                if (p.Path.Count > 0) {
                    var w = p.Path[0]; double dx = w.P.X - p.X, dz = w.P.Y - p.Z, d = Math.Sqrt(dx * dx + dz * dz), step = 2.1 * dt;
                    if (d > .001) p.Heading = TurnToward(p.Heading, Math.Atan2(dx, dz) * 180 / Math.PI, 720 * dt);
                    if (d <= step) { p.X = w.P.X; p.Z = w.P.Y; if (w.Hall) p.From = p.Target; p.Path.RemoveAt(0); if (p.Path.Count == 0) p.From = p.Target; }
                    else { p.X += dx / d * step; p.Z += dz / d * step; }
                    p.Phase += dt * 10;
                    Apply(p, "walk");
                } else {
                    p.Heading = TurnToward(p.Heading, p.Target.Facing, 360 * dt);
                    Apply(p, PoseAt(p, p.Target));
                    Roam(p);
                }
            }
            StaffStep(); MoveCars(dt); Animate();
        }
        static double TurnToward(double current, double goal, double max) {
            double diff = ((goal - current) % 360 + 540) % 360 - 180;
            return current + Math.Max(-max, Math.Min(max, diff));
        }
        void Apply(Person p, string pose) {
            double t = time + p.Seed, lift = 0, lt = 0, rt = 0, ls = 0, rs = 0, la = 0, ra = 0, head = 0;
            switch (pose) {
                case "walk": { double s = Math.Sin(p.Phase); lt = 28 * s; rt = -28 * s; ls = Math.Max(0, s) * 38; rs = Math.Max(0, -s) * 38; la = -24 * s; ra = 24 * s; lift = Math.Abs(Math.Cos(p.Phase)) * .03; break; }
                case "type": lift = -.42; lt = rt = -90; ls = rs = 90; la = -64 + Math.Sin(t * 15) * 6; ra = -64 + Math.Sin(t * 15 + 1.7) * 6; head = Math.Sin(t * .7) * 7; break;
                case "sit": lift = -.42; lt = rt = -90; ls = rs = 90; la = ra = -16; head = Math.Sin(t * .45) * 22; break;
                case "lowsit": lift = -.6; lt = rt = -78; ls = rs = 70; la = -12; ra = -30 + Math.Sin(t * .8) * 8; head = Math.Sin(t * .5) * 18; break;
                case "chat": la = -38 + Math.Sin(t * 2.7) * 20; ra = Math.Sin(t * 1.1) * 4; head = Math.Sin(t * .9) * 14; break;
                case "pool": la = -52; ra = -72 + Math.Sin(t * 2.3) * 16; head = Math.Sin(t * .6) * 10; break;
                case "paddle": ra = -62 + Math.Sin(t * 5.5) * 34; la = -22; lift = Math.Abs(Math.Sin(t * 5.5)) * .05; break;
                case "play": la = -60 + Math.Sin(t * 9) * 6; ra = -60 + Math.Sin(t * 9 + 2) * 6; head = Math.Sin(t * 1.5) * 5; break;
                case "alert": ra = -160 + Math.Sin(t * 6) * 16; la = -8; lift = Math.Abs(Math.Sin(t * 3)) * .06; break;
                case "guard": la = ra = 24; head = Math.Sin(t * .4) * 38; break;
                case "carried": lift = .55 + Math.Sin(t * 3) * .04; lt = 12 * Math.Sin(t * 5); rt = -12 * Math.Sin(t * 5); ls = rs = 25; la = ra = -150 + Math.Sin(t * 4) * 12; head = Math.Sin(t * 2) * 15; break;
                default: la = Math.Sin(t * 1.3) * 3; ra = -Math.Sin(t * 1.3) * 3; head = Math.Sin(t * .5) * 26; break;
            }
            if (pose != "walk") lift += Math.Sin(t * 2.1) * .006;          // breathing
            lift += p.DropLift;                                            // settling down after being put down
            p.EyeScale.ScaleY = (t * .9 + p.Seed * 3) % 4.3 < .13 ? .12 : 1;  // blinking
            p.CurrentPose = pose; p.Lift = lift;
            p.Move.OffsetX = p.X; p.Move.OffsetZ = p.Z; p.Raise.OffsetY = lift; p.Turn.Angle = p.Heading;
            p.LeftThigh.Angle = lt; p.RightThigh.Angle = rt; p.LeftShin.Angle = ls; p.RightShin.Angle = rs;
            p.LeftArm.Angle = la; p.RightArm.Angle = ra; p.HeadTurn.Angle = head;
        }

        void BuildPerson(Person p, Color shirt, Color hair, Color skin, Color pants, bool longHair, string outfit = "") {
            target = p.Body; building = p;
            var ring = new MeshGeometry3D(); AddCylinder(ring, 0, .012, 0, .46, .02, 28); ring.Freeze();
            var ringMaterial = new MaterialGroup(); ringMaterial.Children.Add(new DiffuseMaterial(p.RingColor)); ringMaterial.Children.Add(new EmissiveMaterial(p.RingGlow));
            p.Body.Children.Add(new GeometryModel3D(ring, ringMaterial) { Transform = p.RingScale });
            Color shoe = C("#211c18"), eye = C("#1d1612");
            foreach (int side in new[] { -1, 1 }) {
                var thigh = new Model3DGroup(); var shin = new Model3DGroup();
                target = thigh; Box(side * .1, .675, 0, .15, .47, .17, pants);
                target = shin; Box(side * .1, .24, 0, .14, .43, .15, pants); Box(side * .1, .04, .04, .15, .08, .25, shoe);
                shin.Transform = new RotateTransform3D(side < 0 ? p.LeftShin : p.RightShin, new Point3D(side * .1, .46, 0));
                thigh.Children.Add(shin);
                thigh.Transform = new RotateTransform3D(side < 0 ? p.LeftThigh : p.RightThigh, new Point3D(side * .1, .9, 0));
                p.Body.Children.Add(thigh);
                var arm = new Model3DGroup(); target = arm;
                Box(side * .285, 1.29, 0, .12, .31, .14, shirt); Box(side * .285, 1.02, 0, .1, .25, .11, skin); Box(side * .285, .86, .01, .1, .08, .11, skin);
                arm.Transform = new RotateTransform3D(side < 0 ? p.LeftArm : p.RightArm, new Point3D(side * .285, 1.44, 0));
                p.Body.Children.Add(arm);
            }
            target = p.Body;
            Box(0, .94, 0, .4, .1, .22, pants);
            Box(0, 1.2, 0, .44, .56, .25, shirt);
            Box(0, 1.5, 0, .1, .06, .1, skin);
            var head = new Model3DGroup(); target = head;
            Box(0, 1.66, 0, .27, .29, .27, skin);
            var eyes = new Model3DGroup(); target = eyes;
            Box(-.065, 1.68, .136, .045, .045, .01, eye); Box(.065, 1.68, .136, .045, .045, .01, eye);
            eyes.Transform = p.EyeScale; head.Children.Add(eyes); target = head;
            Box(0, 1.60, .136, .08, .02, .01, C("#9a5a4a"));
            Box(0, 1.83, -.01, .3, .07, .3, hair);
            Box(0, longHair ? 1.6 : 1.72, -.125, .3, longHair ? .42 : .2, .07, hair);
            Box(-.142, 1.74, -.02, .03, .14, .24, hair); Box(.142, 1.74, -.02, .03, .14, .24, hair);
            Outfit(p, outfit, head);
            head.Transform = new RotateTransform3D(p.HeadTurn, new Point3D(0, 1.6, 0));
            p.Body.Children.Add(head);
            var group = new Transform3DGroup();
            group.Children.Add(new RotateTransform3D(p.Turn)); group.Children.Add(p.Raise);
            p.Body.Transform = group;
            p.Root.Children.Add(p.Body);
            Decal(p.Root, 0, 0, .9, .9, 0, shadowMaterial, .026);   // soft contact shadow; stays on the floor when sitting
            p.Root.Transform = p.Move;
            target = null; building = null;
        }

        // ---------- name tags and the info card ----------
        void BuildTag(Person p) {
            p.TagDot = new Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
            p.TagName = new TextBlock { Text = p.Name, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
            p.TagLine = new TextBlock { FontSize = 9.5, Foreground = new SolidColorBrush(C("#efe2c4")), MaxWidth = 170, TextTrimming = TextTrimming.CharacterEllipsis };
            var top = new StackPanel { Orientation = Orientation.Horizontal }; top.Children.Add(p.TagDot); top.Children.Add(p.TagName);
            var stack = new StackPanel(); stack.Children.Add(top); stack.Children.Add(p.TagLine);
            var tag = new Button { Content = stack, Background = new SolidColorBrush(Color.FromArgb(215, 34, 31, 26)), BorderBrush = new SolidColorBrush(C("#8c754b")),
                BorderThickness = new Thickness(1), Padding = new Thickness(7, 3, 9, 4), Cursor = Cursors.Hand, Template = PillTemplate(), Visibility = Visibility.Collapsed };
            System.Windows.Automation.AutomationProperties.SetName(tag, p.Name + ", " + p.JobTitle);
            tag.Click += delegate { Select(p, false); };
            // Dragging a name tag picks the person up, like dragging the person.
            Point? tagDown = null;
            tag.PreviewMouseLeftButtonDown += (sender, e) => { tagDown = e.GetPosition(this); };
            tag.PreviewMouseLeftButtonUp += delegate { tagDown = null; };
            tag.PreviewMouseMove += (sender, e) => {
                if (tagDown == null || e.LeftButton != MouseButtonState.Pressed || carried != null) return;
                var at = e.GetPosition(this); if ((at - tagDown.Value).Length < 5) return;
                tagDown = null; pressed = true; dragging = true; panning = false; downPoint = at;
                CaptureMouse(); StartCarry(p); MoveCarried(at); e.Handled = true;
            };
            p.Tag = tag; overlay.Children.Add(tag);
        }
        void RefreshTag(Person p) {
            if (p.Staff) { RefreshStaffTag(p); return; }
            string s = p.Status;
            p.TagDot.Fill = new SolidColorBrush(StatusColor(s));
            p.TagLine.Text = s == "running" ? "Working: " + p.TaskTitle : s == "failed" ? "Needs your input" : s == "pending" ? "Waiting for a turn" : s == "done" ? "Done - on a break" : p.JobTitle;
            p.TagLine.Visibility = s == "running" || s == "failed" || p == selected ? Visibility.Visible : Visibility.Collapsed;
            p.Tag.BorderBrush = new SolidColorBrush(p == selected ? C("#ffd98a") : s == "running" ? C("#6fcf97") : s == "failed" ? C("#f2b84b") : C("#8c754b"));
            p.Tag.BorderThickness = new Thickness(p == selected ? 2 : 1);
            bool glow = s == "running" || s == "failed" || p == selected;
            var ring = p == selected ? C("#ffd98a") : StatusColor(s);
            p.RingColor.Color = glow ? ring : Colors.Transparent;
            p.RingGlow.Color = glow ? Color.FromArgb(90, ring.R, ring.G, ring.B) : Colors.Transparent;
            p.RingScale.ScaleX = p.RingScale.ScaleZ = p == selected ? 1.25 : 1;
        }
        static Color StatusColor(string status) {
            return C(status == "running" ? "#6fcf97" : status == "failed" ? "#f2b84b" : status == "done" ? "#8fb8d8" : status == "pending" ? "#d9cfb6" : "#b8ad94");
        }
        static string StatusText(string status) {
            return status == "running" ? "Working on this step now" : status == "failed" ? "Needs your input" : status == "pending" ? "Waiting for a turn" : status == "done" ? "Finished - taking a break" : "Ready when you start a website";
        }
        void Select(Person p, bool quiet) {
            if (p != null && p.Staff) { FocusAgent(p); return; }   // staff have no task: clicking follows them
            var previous = selected; selected = p;
            if (previous != null) RefreshTag(previous);
            if (p != null) RefreshTag(p);
            if (p == null && following != null) { following = null; CameraView = ""; }
            ShowCard();
            if (!quiet && AgentSelected != null) AgentSelected(p == null ? "" : p.Role);
        }
        void ShowCard() {
            if (selected == null || !ShowAgentCard) { card.Visibility = Visibility.Collapsed; return; }
            var p = selected;
            cardName.Text = p.Name; cardRole.Text = p.JobTitle + "  ·  " + p.Role;
            cardStatus.Text = "●  " + StatusText(p.Status); cardStatus.Foreground = new SolidColorBrush(StatusColor(p.Status));
            cardTask.Text = p.TaskTitle == "" ? "No task yet" : "Task: " + p.TaskTitle;
            cardDescription.Text = p.TaskDescription; cardDescription.Visibility = p.TaskDescription == "" ? Visibility.Collapsed : Visibility.Visible;
            card.Visibility = Visibility.Visible;
        }
        void BuildCard() {
            var stack = new StackPanel();
            var head = new DockPanel();
            var close = new Button { Content = "×", FontSize = 15, Foreground = Brushes.White, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(6, 0, 6, 2), Cursor = Cursors.Hand, Template = PillTemplate() };
            System.Windows.Automation.AutomationProperties.SetName(close, "Close agent card");
            close.Click += delegate { Select(null, false); };
            DockPanel.SetDock(close, Dock.Right); head.Children.Add(close);
            cardName.FontSize = 19; cardName.FontWeight = FontWeights.SemiBold; cardName.Foreground = Brushes.White; head.Children.Add(cardName);
            stack.Children.Add(head);
            cardRole.FontSize = 10.5; cardRole.Foreground = new SolidColorBrush(C("#c9bc9c")); stack.Children.Add(cardRole);
            cardStatus.FontSize = 12; cardStatus.FontWeight = FontWeights.SemiBold; cardStatus.Margin = new Thickness(0, 8, 0, 4); stack.Children.Add(cardStatus);
            cardTask.FontSize = 12; cardTask.Foreground = Brushes.White; cardTask.TextWrapping = TextWrapping.Wrap; stack.Children.Add(cardTask);
            cardDescription.FontSize = 11; cardDescription.Foreground = new SolidColorBrush(C("#d8ccb0")); cardDescription.TextWrapping = TextWrapping.Wrap; cardDescription.Margin = new Thickness(0, 4, 0, 0); stack.Children.Add(cardDescription);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            var details = CardButton("See this step", delegate { if (selected != null && AgentDetails != null) AgentDetails(selected.Role); });
            var follow = CardButton("Follow", delegate { if (selected != null) FocusAgent(selected); });
            actions.Children.Add(details); actions.Children.Add(follow); stack.Children.Add(actions);
            card.Child = stack; card.Width = 300; card.Padding = new Thickness(14, 10, 14, 12); card.Margin = new Thickness(12);
            card.Background = new SolidColorBrush(Color.FromArgb(235, 36, 33, 27)); card.BorderBrush = new SolidColorBrush(C("#d6ab62")); card.BorderThickness = new Thickness(1);
            card.CornerRadius = new CornerRadius(6); card.Cursor = Cursors.SizeAll; card.ToolTip = "Drag to move this card"; card.HorizontalAlignment = HorizontalAlignment.Left; card.VerticalAlignment = VerticalAlignment.Bottom; card.Visibility = Visibility.Collapsed;
            System.Windows.Automation.AutomationProperties.SetAutomationId(card, "OfficeAgentCard");
        }
        Button CardButton(string text, Action action) {
            var b = new Button { Content = text, Foreground = new SolidColorBrush(C("#242820")), Background = new SolidColorBrush(C("#f1c277")),
                BorderThickness = new Thickness(0), Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand, FontWeight = FontWeights.SemiBold, Template = PillTemplate() };
            b.Click += delegate { action(); };
            return b;
        }
        static ControlTemplate PillTemplate() {
            var template = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            border.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            content.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(content); template.VisualTree = border;
            return template;
        }

        // ---------- camera and input ----------
        void UpdateCamera() {
            double y = yaw * Math.PI / 180, p = pitch * Math.PI / 180;
            var center = new Point3D(pan.X, 0, pan.Z);
            camera.Position = center + new Vector3D(60 * Math.Sin(y) * Math.Cos(p), 60 * Math.Sin(p), 60 * Math.Cos(y) * Math.Cos(p));
            camera.LookDirection = center - camera.Position;
            camera.UpDirection = pitch > 84 ? new Vector3D(-Math.Sin(y), 0, -Math.Cos(y)) : new Vector3D(0, 1, 0);
            double aspect = ActualWidth > 1 && ActualHeight > 1 ? ActualWidth / ActualHeight : 1.5;
            camera.Width = Math.Max(45, 25 * aspect) / zoom;
            PositionTags();
            if (ViewChanged != null) ViewChanged();
        }
        Point Project(Point3D point) {
            var f = camera.LookDirection; f.Normalize(); var r = Vector3D.CrossProduct(f, camera.UpDirection); r.Normalize(); var u = Vector3D.CrossProduct(r, f);
            var d = point - camera.Position; double w = ActualWidth, h = ActualHeight;
            return new Point(w / 2 + Vector3D.DotProduct(d, r) / camera.Width * w, h / 2 - Vector3D.DotProduct(d, u) / camera.Width * w);
        }
        void PositionTags() {
            double w = ActualWidth, h = ActualHeight; if (w < 1 || h < 1) return;
            var f = camera.LookDirection; f.Normalize();
            // Nearest tags keep their place; tags behind them that would overlap are lifted so every name stays readable.
            var placed = new List<Rect>();
            foreach (var p in people.Where(x => x.Active).OrderBy(x => x == selected ? -1e9 : Vector3D.DotProduct(new Point3D(x.X, 0, x.Z) - camera.Position, f))) {
                if (!TagShown(p)) { p.Tag.Visibility = Visibility.Collapsed; continue; }
                var at = Project(new Point3D(p.X, 2.05 + p.Lift, p.Z));
                double tw = p.Tag.ActualWidth > 0 ? p.Tag.ActualWidth : 60, th = p.Tag.ActualHeight > 0 ? p.Tag.ActualHeight : 20;
                var rect = new Rect(at.X - tw / 2, at.Y - th - 2, tw, th);
                for (int attempt = 0; attempt < 8; attempt++) {
                    bool moved = false;
                    foreach (var other in placed) if (other.IntersectsWith(rect)) { rect.Y = other.Top - th - 1; moved = true; }
                    if (!moved) break;
                }
                placed.Add(rect);
                Canvas.SetLeft(p.Tag, rect.X); Canvas.SetTop(p.Tag, rect.Y);
                Panel.SetZIndex(p.Tag, p == selected ? 10000 : 5000 - placed.Count);
                p.Tag.Visibility = at.X < -40 || at.Y < -10 || at.X > w + 40 || at.Y > h + 40 ? Visibility.Hidden : Visibility.Visible;
            }
            foreach (var label in roomLabels) {
                var at = Project(label.Item2);
                label.Item1.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(label.Item1, at.X - label.Item1.DesiredSize.Width / 2); Canvas.SetTop(label.Item1, at.Y - label.Item1.DesiredSize.Height / 2);
            }
        }
        Person HitPerson(Point at) {
            Person found = null;
            VisualTreeHelper.HitTest(viewport, null, delegate(HitTestResult result) {
                var ray = result as RayMeshGeometry3DHitTestResult;
                var model = ray == null ? null : ray.ModelHit as GeometryModel3D;
                if (model != null && pick.ContainsKey(model)) { found = pick[model]; return HitTestResultBehavior.Stop; }
                return HitTestResultBehavior.Continue;
            }, new PointHitTestParameters(at));
            return found;
        }
        static bool FromButton(object source) {
            var item = source as DependencyObject;
            while (item != null) { if (item is ButtonBase) return true; if (!(item is Visual)) return false; item = VisualTreeHelper.GetParent(item); }
            return false;
        }
        protected override void OnMouseDown(MouseButtonEventArgs e) {
            base.OnMouseDown(e);
            if (FromButton(e.OriginalSource) || placingCamera) return;
            if (e.ChangedButton == MouseButton.Left && (cameraGrip.IsMouseOver || card.IsMouseOver)) { StartPanelMove(cameraGrip.IsMouseOver ? cameraPin : (FrameworkElement)card, e.GetPosition(this)); e.Handled = true; return; }
            if (card.IsMouseOver) return;
            if (cameraPin.IsMouseOver && e.ChangedButton == MouseButton.Left) { StartCameraDrag(e.GetPosition(this)); e.Handled = true; return; }
            Focus();
            if (e.ChangedButton == MouseButton.Left && e.ClickCount == 2) { ResetView(); e.Handled = true; return; }
            pressed = true; dragging = false; panning = e.ChangedButton != MouseButton.Left || (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            downPoint = lastPoint = e.GetPosition(this); CaptureMouse(); e.Handled = true;
            DragDown(downPoint, e.ChangedButton == MouseButton.Left && !panning);
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);
            var point = e.GetPosition(this);
            if (placingCamera) { MoveCameraGhost(point); e.Handled = true; return; }
            if (DragMove(point)) { e.Handled = true; return; }
            if (!pressed) {
                var over = HitPerson(point);
                if (over != hovered) { hovered = over; PositionTags(); }
                Cursor = over != null ? Cursors.Hand : cameraGrip.IsMouseOver || card.IsMouseOver ? null : HitObject(point) != null ? Cursors.SizeAll : null; return;
            }
            if (!dragging && (point - downPoint).Length < 4) return;
            dragging = true; Cursor = panning ? Cursors.SizeAll : Cursors.ScrollAll;
            var delta = point - lastPoint; lastPoint = point;
            if (panning) MoveView(delta.X, delta.Y); else Rotate(-delta.X * .35, delta.Y * .25);
            e.Handled = true;
        }
        protected override void OnMouseUp(MouseButtonEventArgs e) {
            base.OnMouseUp(e);
            if (placingCamera) {
                var at = e.GetPosition(this); bool moved = (at - cameraDown).Length > 6;
                EndCameraDrag();
                if (moved) PlaceCamera(at); else ShowCameraMenu();
                e.Handled = true; return;
            }
            if (DragUp()) { pressed = dragging = false; if (IsMouseCaptured) ReleaseMouseCapture(); e.Handled = true; return; }
            if (!pressed) return;
            bool click = !dragging && e.ChangedButton == MouseButton.Left;
            pressed = dragging = false; ReleaseMouseCapture(); Cursor = null;
            if (click) Select(HitPerson(e.GetPosition(this)), false);
            e.Handled = true;
        }
        protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); if (hovered != null) { hovered = null; PositionTags(); } }
        protected override void OnMouseWheel(MouseWheelEventArgs e) { base.OnMouseWheel(e); SetZoom(zoom * Math.Pow(1.12, e.Delta / 120.0)); e.Handled = true; }
        protected override void OnKeyDown(KeyEventArgs e) {
            base.OnKeyDown(e); bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            switch (e.Key) {
                case Key.Left: if (shift) MoveView(40, 0); else Rotate(8, 0); break;
                case Key.Right: if (shift) MoveView(-40, 0); else Rotate(-8, 0); break;
                case Key.Up: if (shift) MoveView(0, 40); else Rotate(0, 5); break;
                case Key.Down: if (shift) MoveView(0, -40); else Rotate(0, -5); break;
                case Key.Add: case Key.OemPlus: SetZoom(zoom * 1.12); break;
                case Key.Subtract: case Key.OemMinus: SetZoom(zoom / 1.12); break;
                case Key.R: ResetView(); break;
                case Key.Space: ToggleMotion(); break;
                case Key.Escape: Select(null, false); break;
                default: return;
            }
            e.Handled = true;
        }

        // ---------- camera pin: drag it onto an agent or a room ----------
        void BuildCameraPin() {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            cameraGrip.Child = new TextBlock { Text = "\uE76F", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 13, Foreground = new SolidColorBrush(C("#6b5a38")), VerticalAlignment = VerticalAlignment.Center };
            cameraGrip.Background = Brushes.Transparent; cameraGrip.Padding = new Thickness(0, 4, 8, 4); cameraGrip.Cursor = Cursors.SizeAll; cameraGrip.ToolTip = "Drag to move the Camera pin";
            row.Children.Add(cameraGrip);
            row.Children.Add(new TextBlock { Text = "\uE714", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 15, Foreground = new SolidColorBrush(C("#242820")), VerticalAlignment = VerticalAlignment.Center });
            var words = new StackPanel { Margin = new Thickness(8, 0, 0, 0) };
            words.Children.Add(new TextBlock { Text = "Camera", FontWeight = FontWeights.SemiBold, FontSize = 12, Foreground = new SolidColorBrush(C("#242820")) });
            words.Children.Add(new TextBlock { Text = "Drag onto an agent or room", FontSize = 10, Foreground = new SolidColorBrush(C("#4a4434")) });
            row.Children.Add(words);
            cameraPin.Child = row; cameraPin.Background = new SolidColorBrush(C("#f1c277")); cameraPin.CornerRadius = new CornerRadius(8);
            cameraPin.Padding = new Thickness(10, 6, 12, 6); cameraPin.Margin = new Thickness(12);
            cameraPin.HorizontalAlignment = HorizontalAlignment.Right; cameraPin.VerticalAlignment = VerticalAlignment.Top; cameraPin.Cursor = Cursors.SizeAll;
            cameraPin.ToolTip = "Drag the camera onto an agent to follow them close up, or onto a room to look inside. Click for a list.";
            System.Windows.Automation.AutomationProperties.SetName(cameraPin, "Camera");
            System.Windows.Automation.AutomationProperties.SetAutomationId(cameraPin, "OfficeCameraPin");
            Children.Add(cameraPin);
            cameraGhostText.FontSize = 11; cameraGhostText.FontWeight = FontWeights.SemiBold; cameraGhostText.Foreground = Brushes.White; cameraGhostText.Margin = new Thickness(6, 0, 0, 0);
            var ghostRow = new StackPanel { Orientation = Orientation.Horizontal };
            ghostRow.Children.Add(new TextBlock { Text = "\uE714", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 16, Foreground = new SolidColorBrush(C("#f1c277")) });
            ghostRow.Children.Add(cameraGhostText);
            cameraGhost.Child = ghostRow; cameraGhost.Background = new SolidColorBrush(Color.FromArgb(225, 36, 33, 27)); cameraGhost.BorderBrush = new SolidColorBrush(C("#d6ab62"));
            cameraGhost.BorderThickness = new Thickness(1); cameraGhost.CornerRadius = new CornerRadius(6); cameraGhost.Padding = new Thickness(7, 4, 9, 4);
            cameraGhost.IsHitTestVisible = false; cameraGhost.Visibility = Visibility.Collapsed;
            overlay.Children.Add(cameraGhost); Panel.SetZIndex(cameraGhost, 20000);
        }
        void StartCameraDrag(Point at) { placingCamera = true; cameraDown = at; CaptureMouse(); Cursor = Cursors.None; MoveCameraGhost(at); }
        void EndCameraDrag() {
            if (!placingCamera) return;
            placingCamera = false; cameraGhost.Visibility = Visibility.Collapsed; Cursor = null;
            if (IsMouseCaptured) ReleaseMouseCapture();
        }
        void MoveCameraGhost(Point at) {
            if ((at - cameraDown).Length <= 6) { cameraGhost.Visibility = Visibility.Collapsed; Cursor = Cursors.SizeAll; return; }
            Cursor = Cursors.None;
            cameraGhostText.Text = "Drop to view " + DescribeDrop(at);
            cameraGhost.Visibility = Visibility.Visible;
            Canvas.SetLeft(cameraGhost, at.X - 12); Canvas.SetTop(cameraGhost, at.Y - 14);
        }
        string DescribeDrop(Point at) {
            var p = HitPerson(at); if (p != null) return p.Name;
            var room = RoomAt(at); return room != null ? room.Item1 : "this spot";
        }
        Tuple<string, Rect> RoomAt(Point at) {
            var g = GroundPoint(at); if (!g.HasValue) return null;
            return Rooms.FirstOrDefault(r => r.Item2.Contains(g.Value));
        }
        // Where a screen point lands on the floor (y = 0), for the orthographic camera.
        Point? GroundPoint(Point at) {
            double w = ActualWidth, h = ActualHeight; if (w < 1 || h < 1) return null;
            var f = camera.LookDirection; f.Normalize(); var r = Vector3D.CrossProduct(f, camera.UpDirection); r.Normalize(); var u = Vector3D.CrossProduct(r, f);
            double scale = camera.Width / w;
            var origin = camera.Position + r * ((at.X - w / 2) * scale) + u * ((h / 2 - at.Y) * scale);
            if (Math.Abs(f.Y) < 1e-4) return null;
            var hit = origin + f * (-origin.Y / f.Y);
            return new Point(hit.X, hit.Z);
        }
        // Drop the camera: on an agent it follows them close up, on a room it frames the room, elsewhere it zooms in on that spot.
        public string PlaceCamera(Point at) {
            var p = HitPerson(at); if (p != null) { FocusAgent(p); return CameraView; }
            var room = RoomAt(at); if (room != null) { FocusRoom(room.Item1); return CameraView; }
            var g = GroundPoint(at); if (!g.HasValue) return CameraView;
            following = null; pan = new Vector3D(Math.Max(-14, Math.Min(24, g.Value.X)), 0, Math.Max(-12, Math.Min(12, g.Value.Y)));
            CameraView = "Close-up"; SetZoom(Math.Max(zoom, 2));
            return CameraView;
        }
        void FocusAgent(Person p) { following = p; pitch = 36; CameraView = "Following " + p.Name; SetZoom(2.6); }
        public void FocusRoom(string name) {
            var room = Rooms.FirstOrDefault(r => r.Item1 == name); if (room == null) return;
            var box = room.Item2; double aspect = ActualWidth > 1 && ActualHeight > 1 ? ActualWidth / ActualHeight : 1.5;
            following = null; pitch = 52;
            pan = new Vector3D(box.X + box.Width / 2, 0, box.Y + box.Height / 2);
            CameraView = name;
            SetZoom(Math.Max(45, 25 * aspect) / Math.Max(box.Width * 1.45, box.Height * 1.25 * aspect));
        }
        void ShowCameraMenu() {
            var menu = new ContextMenu { PlacementTarget = cameraPin, Placement = PlacementMode.Bottom };
            var roomsItem = new MenuItem { Header = "Look inside a room" };
            foreach (var room in Rooms) { string name = room.Item1; var item = new MenuItem { Header = name }; item.Click += delegate { FocusRoom(name); }; roomsItem.Items.Add(item); }
            var agentsItem = new MenuItem { Header = "Follow an agent" };
            foreach (var p in people.Where(x => x.Active).OrderBy(x => x.Name)) { var who = p; var item = new MenuItem { Header = who.Name + "  ·  " + who.JobTitle }; item.Click += delegate { FocusAgent(who); }; agentsItem.Items.Add(item); }
            var reset = new MenuItem { Header = "Back to the whole office" }; reset.Click += delegate { ResetView(); };
            var furniture = new MenuItem { Header = "Put the furniture back" }; furniture.Click += delegate { ResetLayout(); };
            var names = new MenuItem { Header = "Show names", IsCheckable = true, IsChecked = ShowNames }; names.Click += delegate { ShowNames = !ShowNames; };
            var lighting = new MenuItem { Header = "Lighting" };
            foreach (var mode in new[] { new[] { "auto", "Match the time of day" }, new[] { "day", "Daytime" }, new[] { "evening", "Evening" }, new[] { "night", "Night" } }) {
                string m = mode[0]; var item = new MenuItem { Header = mode[1], IsCheckable = true, IsChecked = LightingMode == m };
                item.Click += delegate { SetLighting(m); }; lighting.Items.Add(item);
            }
            menu.Items.Add(roomsItem); menu.Items.Add(agentsItem); menu.Items.Add(lighting); menu.Items.Add(names); menu.Items.Add(new Separator()); menu.Items.Add(reset); menu.Items.Add(furniture);
            menu.IsOpen = true;
        }

        // ---------- geometry helpers ----------
        static Color C(string hex) { return (Color)ColorConverter.ConvertFromString(hex); }
        Material Mat(Color color, bool glow) {
            string key = color.ToString() + (glow ? "*" : "");
            Material found;
            if (materials.TryGetValue(key, out found)) return found;
            var group = new MaterialGroup();
            group.Children.Add(new DiffuseMaterial(new SolidColorBrush(color)));
            if (glow) group.Children.Add(new EmissiveMaterial(new SolidColorBrush(Color.FromArgb(200, color.R, color.G, color.B))));
            group.Freeze(); materials[key] = group; return group;
        }
        MeshGeometry3D MeshFor(Color color, bool glow, out GeometryModel3D model) {
            model = null;
            if (target == null && currentObject != null) return ObjectMesh(color, glow);
            if (target == null) {
                string key = color.ToString() + (glow ? "*" : "");
                MeshGeometry3D mesh;
                if (!batches.TryGetValue(key, out mesh)) { mesh = new MeshGeometry3D(); batches[key] = mesh; Mat(color, glow); }
                return mesh;
            }
            var own = new MeshGeometry3D(); model = new GeometryModel3D(own, Mat(color, glow)); target.Children.Add(model);
            if (building != null) pick[model] = building;
            return own;
        }
        void Box(double x, double y, double z, double w, double h, double d, Color color, double angle = 0, bool glow = false) {
            GeometryModel3D model; AddBox(MeshFor(color, glow, out model), x, y, z, w, h, d, angle);
        }
        void Cylinder(double x, double y, double z, double r, double h, Color color, int segments = 16, bool glow = false) {
            GeometryModel3D model; AddCylinder(MeshFor(color, glow, out model), x, y, z, r, h, segments);
        }
        static void AddQuad(MeshGeometry3D m, Point3D a, Point3D b, Point3D c, Point3D d) {
            int i = m.Positions.Count; m.Positions.Add(a); m.Positions.Add(b); m.Positions.Add(c); m.Positions.Add(d);
            m.TriangleIndices.Add(i); m.TriangleIndices.Add(i + 1); m.TriangleIndices.Add(i + 2); m.TriangleIndices.Add(i); m.TriangleIndices.Add(i + 2); m.TriangleIndices.Add(i + 3);
        }
        static void AddTriangle(MeshGeometry3D m, Point3D a, Point3D b, Point3D c) {
            int i = m.Positions.Count; m.Positions.Add(a); m.Positions.Add(b); m.Positions.Add(c); m.TriangleIndices.Add(i); m.TriangleIndices.Add(i + 1); m.TriangleIndices.Add(i + 2);
        }
        static void AddBox(MeshGeometry3D m, double x, double y, double z, double w, double h, double d, double angle) {
            var c = new Point3D[8]; double a = angle * Math.PI / 180, cs = Math.Cos(a), sn = Math.Sin(a); int i = 0;
            for (int yy = 0; yy < 2; yy++) for (int zz = 0; zz < 2; zz++) for (int xx = 0; xx < 2; xx++) {
                double px = (xx - .5) * w, pz = (zz - .5) * d;
                c[i++] = new Point3D(x + px * cs + pz * sn, y + (yy - .5) * h, z - px * sn + pz * cs);
            }
            AddQuad(m, c[4], c[6], c[7], c[5]); AddQuad(m, c[0], c[1], c[3], c[2]); AddQuad(m, c[2], c[3], c[7], c[6]);
            AddQuad(m, c[0], c[4], c[5], c[1]); AddQuad(m, c[1], c[5], c[7], c[3]); AddQuad(m, c[0], c[2], c[6], c[4]);
        }
        static void AddCylinder(MeshGeometry3D m, double x, double y, double z, double r, double h, int segments) {
            double y0 = y - h / 2, y1 = y + h / 2;
            for (int i = 0; i < segments; i++) {
                double a = i * 2 * Math.PI / segments, b = (i + 1) * 2 * Math.PI / segments;
                var p0 = new Point3D(x + r * Math.Cos(a), y0, z + r * Math.Sin(a)); var p1 = new Point3D(x + r * Math.Cos(b), y0, z + r * Math.Sin(b));
                var q0 = new Point3D(p0.X, y1, p0.Z); var q1 = new Point3D(p1.X, y1, p1.Z);
                AddQuad(m, p0, q0, q1, p1); AddTriangle(m, new Point3D(x, y1, z), q1, q0); AddTriangle(m, new Point3D(x, y0, z), p0, p1);
            }
        }
        static Point L(double cx, double cz, double a, double lx, double lz) {
            double r = a * Math.PI / 180; return new Point(cx + lx * Math.Cos(r) + lz * Math.Sin(r), cz - lx * Math.Sin(r) + lz * Math.Cos(r));
        }
        void BoxL(double cx, double cz, double a, double lx, double y, double lz, double w, double h, double d, Color color, bool glow = false) {
            var p = L(cx, cz, a, lx, lz); Box(p.X, y, p.Y, w, h, d, color, a, glow);
        }
        void Floor(double x1, double z1, double x2, double z2, ImageSource texture, double tile, double y = .012) {
            var m = new MeshGeometry3D();
            m.Positions.Add(new Point3D(x1, y, z1)); m.Positions.Add(new Point3D(x1, y, z2)); m.Positions.Add(new Point3D(x2, y, z2)); m.Positions.Add(new Point3D(x2, y, z1));
            m.TextureCoordinates.Add(new Point(x1 / tile, z1 / tile)); m.TextureCoordinates.Add(new Point(x1 / tile, z2 / tile));
            m.TextureCoordinates.Add(new Point(x2 / tile, z2 / tile)); m.TextureCoordinates.Add(new Point(x2 / tile, z1 / tile));
            m.TriangleIndices = new Int32Collection(new[] { 0, 1, 2, 0, 2, 3 }); m.Freeze();
            var brush = new ImageBrush(texture) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 1, 1) }; brush.Freeze();
            var model = new GeometryModel3D(m, new DiffuseMaterial(brush)); model.Freeze(); world.Children.Add(model);
        }
        static BitmapSource Texture(int size, int seed, Func<int, int, Random, Color> paint) {
            var pixels = new byte[size * size * 4]; var random = new Random(seed);
            for (int y = 0; y < size; y++) for (int x = 0; x < size; x++) {
                var c = paint(x, y, random); int i = (y * size + x) * 4;
                pixels[i] = c.B; pixels[i + 1] = c.G; pixels[i + 2] = c.R; pixels[i + 3] = 255;
            }
            var bitmap = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4); bitmap.Freeze(); return bitmap;
        }
        static Color Shade(Color c, int d) { return Color.FromRgb(Clamp(c.R + d), Clamp(c.G + d), Clamp(c.B + d)); }
        static byte Clamp(int v) { return (byte)Math.Max(0, Math.Min(255, v)); }
        static BitmapSource Wood(string hex, int seed) {
            var b = C(hex);
            return Texture(128, seed, (x, y, r) => {
                int plank = y / 16, offset = plank * 41 % 128; bool seam = y % 16 == 0 || (x + offset) % 128 == 0;
                int tone = plank * 53 % 22 - 11 + (int)(Math.Sin((x + offset) * .11 + plank * 2.1) * 5) + r.Next(-5, 6);
                return seam ? Shade(b, -45) : Shade(b, tone);
            });
        }
        static BitmapSource Carpet(string hex, int seed) {
            var b = C(hex);
            return Texture(64, seed, (x, y, r) => Shade(b, r.Next(-10, 11) + ((x / 8 + y / 8) % 2 == 0 ? 4 : -2)));
        }

        // ---------- the office ----------
        void BuildOffice() {
            var grass = Texture(64, 3, (x, y, r) => Shade(C("#4c7338"), r.Next(-16, 17) + (r.Next(9) == 0 ? -18 : 0)));
            var concrete = Texture(64, 5, (x, y, r) => x % 64 == 0 || y % 64 == 0 ? C("#8e887d") : Shade(C("#b9b3a8"), r.Next(-7, 8)));
            var tiles = Texture(64, 7, (x, y, r) => x % 32 == 0 || y % 32 == 0 ? C("#8f9192") : ((x / 32 + y / 32) % 2 == 0 ? Shade(C("#ecebe6"), r.Next(-4, 5)) : Shade(C("#5d6166"), r.Next(-4, 5))));
            var server = Texture(64, 9, (x, y, r) => x % 32 == 0 || y % 32 == 0 ? C("#454c57") : Shade(C("#2b3038"), r.Next(-4, 5)));
            var hallway = Texture(64, 11, (x, y, r) => x % 64 == 0 ? C("#9b958b") : Shade(C("#cfc9bd"), r.Next(-5, 6)));

            // Grounds, slab, street and trees.
            Floor(-46, -34, 46, 34, grass, 5, -.2);
            Floor(-17.5, 10.6, 27.5, 13.4, concrete, 2, -.19);
            Floor(-46, 13.4, 46, 17, Texture(32, 13, (x, y, r) => y == 16 && x % 16 < 8 ? C("#e8dfb0") : Shade(C("#3a3d40"), r.Next(-5, 6))), 3, -.185);
            Box(5, -.1, 0, 42.6, .2, 20.6, C("#5b5248"));
            foreach (var t in new[] { new Point(-20, -8), new Point(-21, 2), new Point(-19.5, 9), new Point(30, -7), new Point(31, 1), new Point(29.5, 8.5), new Point(-9, -13), new Point(4, -13.5), new Point(13, -12.5), new Point(22, -13) }) Tree(t.X, t.Y);
            for (int i = 0; i < 9; i++) { Box(-12 + i * 4.8, -.1, 12.2, 2.4, .02, .08, C("#f0e6c0")); }

            // Floors per room.
            Floor(-16, -10, -10, -4, Wood("#9a6a42", 1), 2);        // executive office
            Floor(-10, -10, -4, -4, Carpet("#45526a", 2), 2);        // meeting room
            Floor(-4, -10, 2, -4, tiles, 1.2);                       // kitchen
            Floor(2, -10, 8, -4, Wood("#c99b62", 3), 2);             // game room
            Floor(8, -10, 16, -4, server, 1.6);                      // server room
            Floor(-16, -4, 26, -2.5, hallway, 2);                    // hallway
            Floor(-16, -2.5, -10, 3.5, Wood("#b58556", 4), 2);       // reception
            Floor(-16, 3.5, -10, 10, Carpet("#3f5a4a", 5), 2);       // research lab
            Floor(-10, -2.5, 0, 10, Wood("#cfa36a", 6), 2);          // lounge
            Floor(0, -2.5, 16, 10, Carpet("#6e2a22", 8), 2);         // workspace

            // Walls (low, cut away so you can see into every room).
            Color wall = C("#e7ddcc");
            Wall(-16, -10, 26, -10, wall); Wall(-16, 10, 26, 10, wall, -13, 1.0); Wall(-16, -10, -16, 10, wall, .5); Wall(16, -10, 16, 10, wall, -3.25); Wall(26, -10, 26, 10, wall, -3.25);
            Wall(-16, -4, 16, -4, wall, -14.8, -8.8, -2.8, 3.2, 9.2);
            foreach (double x in new[] { -10.0, -4, 2, 8 }) Wall(x, -10, x, -4, wall);
            Wall(-16, -2.5, -10, -2.5, wall, -13); Wall(0, -2.5, 16, -2.5, wall, 1.0);
            Wall(-16, 3.5, -10, 3.5, wall); Wall(-10, -2.5, -10, 10, wall, 6.5); Wall(0, -2.5, 0, 10, wall, 5.2);

            BuildExecutive(); BuildMeeting(); BuildKitchen(); BuildGameRoom(); BuildServerRoom();
            BuildReception(); BuildLab(); BuildLounge(); BuildWorkspace(); BuildDepartments(); BuildLightFixtures();
            for (int i = 0; i < 10; i++) overflow.Add(new Spot { X = -8 + i * 1.6, Z = HallZ + (i % 2 == 0 ? -.35 : .35), Facing = i % 2 == 0 ? 0 : 180, Pose = "chat", Chain = new[] { new Point(-8 + i * 1.6, HallZ) } });

            RoomLabel("EXECUTIVE OFFICE", -13, -4.6); RoomLabel("MEETING ROOM", -7, -4.6); RoomLabel("KITCHEN", -1, -4.6);
            RoomLabel("GAME ROOM", 5, -4.6); RoomLabel("SERVER & PUBLISHING", 12, -4.6); RoomLabel("RECEPTION", -13, 3.0);
            RoomLabel("RESEARCH LAB", -13, 9.5); RoomLabel("LOUNGE", -5, 9.5); RoomLabel("WORKSPACE", 8, 9.5);
        }
        void RoomLabel(string text, double x, double z) {
            var label = new Border { Child = new TextBlock { Text = text, FontSize = 10, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromArgb(230, 255, 240, 205)) },
                Background = new SolidColorBrush(Color.FromArgb(120, 20, 18, 14)), Padding = new Thickness(6, 1, 6, 2), CornerRadius = new CornerRadius(3), IsHitTestVisible = false };
            overlay.Children.Add(label); Panel.SetZIndex(label, -1);
            roomLabels.Add(Tuple.Create((FrameworkElement)label, new Point3D(x, .05, z)));
        }
        void Wall(double x1, double z1, double x2, double z2, Color color, params double[] doors) {
            bool alongX = Math.Abs(z1 - z2) < .001; double start = alongX ? x1 : z1, end = alongX ? x2 : z2;
            var cuts = new List<double> { start };
            foreach (double door in doors.OrderBy(d => d)) { cuts.Add(door - .75); cuts.Add(door + .75); }
            cuts.Add(end);
            for (int i = 0; i + 1 < cuts.Count; i += 2) {
                double a = cuts[i], b = cuts[i + 1]; if (b - a < .05) continue;
                double mid = (a + b) / 2, len = b - a + .15;
                if (alongX) { Box(mid, .6, z1, len, 1.2, .15, color); Box(mid, 1.22, z1, len, .05, .17, C("#4a3f35")); }
                else { Box(x1, .6, mid, .15, 1.2, len, color); Box(x1, 1.22, mid, .17, .05, len, C("#4a3f35")); }
            }
        }
        Spot Desk(double cx, double cz, double a, string pose = "type") {
            var piece = BeginObject("desk", cx, cz);
            Color top = C("#d9c7a5"), metal = C("#55595e"), dark = C("#1f2328"), chair = C("#2f3540");
            BoxL(cx, cz, a, 0, .74, 0, 1.5, .05, .75, top);
            foreach (double lx in new[] { -.7, .7 }) BoxL(cx, cz, a, lx, .36, 0, .05, .72, .7, metal);
            BoxL(cx, cz, a, 0, .5, -.33, 1.36, .4, .03, metal);
            BoxL(cx, cz, a, 0, .86, -.2, .06, .2, .06, dark); BoxL(cx, cz, a, 0, .775, -.2, .26, .02, .18, dark);
            BoxL(cx, cz, a, 0, 1.13, -.22, .74, .45, .04, dark);
            var spot = new Spot { ScreenColor = new SolidColorBrush(C("#151a20")), ScreenGlow = new SolidColorBrush(Colors.Transparent) };
            var screen = new MeshGeometry3D(); var sp = L(cx, cz, a, 0, -.197); AddBox(screen, sp.X, 1.13, sp.Y, .67, .38, .012, a); screen.Freeze();
            var material = new MaterialGroup(); material.Children.Add(new DiffuseMaterial(spot.ScreenColor)); material.Children.Add(new EmissiveMaterial(spot.ScreenGlow));
            AddToScene(new GeometryModel3D(screen, material));
            BoxL(cx, cz, a, 0, .775, .1, .46, .02, .15, C("#c9cdd2")); BoxL(cx, cz, a, .38, .775, .12, .07, .025, .11, C("#c9cdd2"));
            BoxL(cx, cz, a, -.55, .8, -.05, .09, .1, .09, C("#ffffff"));
            BoxL(cx, cz, a, 0, .46, .78, .52, .08, .5, chair); BoxL(cx, cz, a, 0, .8, 1.04, .5, .6, .07, chair);
            BoxL(cx, cz, a, 0, .24, .78, .06, .4, .06, metal); BoxL(cx, cz, a, 0, .03, .78, .56, .04, .07, metal); BoxL(cx, cz, a, 0, .03, .78, .07, .04, .56, metal);
            var seat = L(cx, cz, a, 0, .78); var alert = L(cx, cz, a, .78, .62);
            spot.X = seat.X; spot.Z = seat.Y; spot.Facing = a + 180; spot.Pose = pose;
            spot.Alert = new Spot { X = alert.X, Z = alert.Y, Facing = a + 180, Pose = "alert" };
            var visit = L(cx, cz, a, -.8, .55);
            spot.Visit = new Spot { X = visit.X, Z = visit.Y, Facing = FaceToward(visit, seat), Pose = "chat" };
            var front = L(cx, cz, a, 0, .25);
            spot.Pool = PoolBrush(); Decal(glows, front.X, front.Y, 2.1, 1.7, a, new EmissiveMaterial(spot.Pool), .045);
            Decal(floorShadows, cx, cz, 1.95, 1.2, a, shadowMaterial, .022);
            Attach(piece, spot); EndObject(piece);
            return spot;
        }
        void SetChain(Spot spot, params Point[] chain) { spot.Chain = chain; if (spot.Alert != null) spot.Alert.Chain = chain; if (spot.Visit != null) spot.Visit.Chain = chain; }
        static Point P(double x, double z) { return new Point(x, z); }
        void Chair(double x, double z, double a, Color color) {
            var piece = BeginObject("chair", x, z);
            BoxL(x, z, a, 0, .45, 0, .46, .07, .46, color); BoxL(x, z, a, 0, .72, -.22, .46, .5, .06, color);
            foreach (double lx in new[] { -.19, .19 }) foreach (double lz in new[] { -.19, .19 }) BoxL(x, z, a, lx, .21, lz, .04, .42, .04, C("#3b3b3b"));
            EndObject(piece);
        }
        List<Spot> Sofa(double x, double z, double a, double length, Color color) {
            var piece = BeginObject("sofa", x, z);
            BoxL(x, z, a, 0, .22, 0, length, .4, .85, color); BoxL(x, z, a, 0, .62, -.34, length, .5, .18, Shade(color, -15));
            BoxL(x, z, a, -length / 2, .34, 0, .18, .56, .85, Shade(color, -10)); BoxL(x, z, a, length / 2, .34, 0, .18, .56, .85, Shade(color, -10));
            for (double lx = -length / 2 + .45; lx < length / 2 - .2; lx += .8) BoxL(x, z, a, lx, .46, -.18, .55, .3, .12, Shade(color, 18));
            Decal(floorShadows, x, z, length + .5, 1.25, a, shadowMaterial, .022);
            var seats = new List<Spot>();
            int count = Math.Max(1, (int)Math.Round(length / .85) - 1);
            for (int i = 0; i < count; i++) { var s = L(x, z, a, -length / 2 + (i + 1) * length / (count + 1), .08); seats.Add(new Spot { X = s.X, Z = s.Y, Facing = a, Pose = "sit" }); }
            Attach(piece, seats.ToArray()); EndObject(piece);
            return seats;
        }
        void Plant(double x, double z, double scale = 1) {
            var piece = BeginObject("plant", x, z);
            Decal(floorShadows, x + .08, z + .08, 1.0 * scale, 1.0 * scale, 0, shadowMaterial, .022);
            Cylinder(x, .2 * scale, z, .22 * scale, .4 * scale, C("#b5653d"), 12);
            Cylinder(x, .72 * scale, z, .36 * scale, .55 * scale, C("#3f7d3a"), 10); Cylinder(x, 1.08 * scale, z, .22 * scale, .35 * scale, C("#4f9446"), 9);
            EndObject(piece);
        }
        void Tree(double x, double z) {
            Decal(floorShadows, x + .6, z + .6, 3.6, 3.6, 0, shadowMaterial, -.18);
            Cylinder(x, .6, z, .18, 1.6, C("#6a4a30"), 8);
            Cylinder(x, 2.0, z, 1.25, 1.2, C("#3a6b30"), 12); Cylinder(x, 2.85, z, .85, .8, C("#46803a"), 10);
        }
        void Rug(double x, double z, double w, double d, Color color, double a = 0) { Box(x, .022, z, w, .015, d, color, a); }
        void Shelf(double cx, double cz, double a, double width) {
            var piece = BeginObject("shelf", cx, cz);
            BoxL(cx, cz, a, 0, .9, 0, width, 1.8, .35, C("#6b4a32"));
            Color[] books = { C("#b04a3a"), C("#3a6ea5"), C("#e0b84a"), C("#4a8a5a"), C("#7a4aa0"), C("#e8e0d0") };
            int n = 0;
            for (int shelf = 0; shelf < 4; shelf++) for (double lx = -width / 2 + .12; lx < width / 2 - .1; lx += .17)
                BoxL(cx, cz, a, lx, .28 + shelf * .44, .12, .13, .3, .14, books[(n++ * 7 + shelf) % books.Length]);
            EndObject(piece);
        }
        void Screen(double cx, double y, double cz, double a, double w, double h, Color color) {
            BoxL(cx, cz, a, 0, y, 0, w + .08, h + .08, .06, C("#16181c"));
            LiveFace(cx, cz, a, 0, y, .035, w, h, .01, .22, color, Shade(color, 40), Shade(color, -30), Mix(color, C("#e8f0ff"), .35));
        }

        void BuildExecutive() {
            exec = Desk(-13, -7.6, 180, "type");
            SetChain(exec, P(-14.4, -8.4), P(-14.8, -5.0), P(-14.8, HallZ));
            Shelf(-13, -9.75, 0, 3.2);
            Rug(-13, -6.4, 3.4, 2.2, C("#7d2f2a"));
            Sofa(-12.4, -4.9, 180, 2.2, C("#3b4a6b"));
            Plant(-15.5, -9.5); Plant(-10.5, -9.5, .8);
            Box(-10.4, .45, -7.2, .5, .9, 1.2, C("#5a4030"));
        }
        void BuildMeeting() {
            var table = BeginObject("meeting-table", -7, -7.3);
            Decal(floorShadows, -7, -7.3, 4.2, 2.2, 0, shadowMaterial, .022);
            Box(-7, .74, -7.3, 3.4, .06, 1.4, C("#8a5a3a")); Box(-7, .36, -7.3, .3, .72, .9, C("#3a2a20"));
            EndObject(table);
            foreach (double x in new[] { -8.2, -7.0, -5.8 }) { Chair(x, -8.4, 0, C("#2f3540")); }
            Chair(-9.1, -7.3, 90, C("#2f3540")); Chair(-4.9, -7.3, 270, C("#2f3540"));
            Screen(-7, 1.0, -9.88, 0, 2.6, 1.3, C("#3a78c8"));
            Plant(-4.5, -9.5, .8);
            foreach (var x in new[] { -7.6, -6.4 }) {
                var seat = BeginObject("meeting-seat", x, -6.2);
                Chair(x, -6.2, 180, C("#2f3540"));
                Box(x, .78, -6.85, .4, .02, .28, C("#c9cdd2")); Box(x, .9, -6.98, .4, .25, .02, C("#c9cdd2"));
                var s = new Spot { X = x, Z = -6.2, Facing = 180, Pose = "type" };
                s.Alert = new Spot { X = x + .55, Z = -5.9, Facing = 180, Pose = "alert" };
                var visitAt = P(x + (x < -7 ? -.6 : .6), -5.6); s.Visit = new Spot { X = visitAt.X, Z = visitAt.Y, Facing = FaceToward(visitAt, P(x, -6.2)), Pose = "chat" };
                SetChain(s, P(x, -5.2), P(-8.8, -5.2), P(-8.8, HallZ));
                meeting.Add(s); Attach(seat, s); EndObject(seat);
            }
        }
        void BuildKitchen() {
            Box(-1, .45, -9.6, 5.6, .9, .65, C("#f2efe8")); Box(-1, .92, -9.6, 5.7, .05, .7, C("#3d4146"));
            Box(1.45, .95, -9.55, .8, 1.9, .7, C("#c8ccd0")); Box(-3.4, 1.05, -9.6, .3, .26, .3, C("#2a2a2a"));
            Box(-1.2, 1.6, -9.85, 3, .6, .2, C("#f2efe8"));
            foreach (var t in new[] { P(-1.5, -6.9), P(.6, -6.9) }) {
                var piece = BeginObject("table", t.X, t.Y);
                Cylinder(t.X, .74, t.Y, .48, .05, C("#e8e2d6"), 18); Cylinder(t.X, .37, t.Y, .06, .72, C("#55595e"), 8);
                Cylinder(t.X - .62, .45, t.Y, .18, .06, C("#c0504d"), 10); Cylinder(t.X + .62, .45, t.Y, .18, .06, C("#c0504d"), 10);
                Cylinder(t.X, .8, t.Y, .05, .08, C("#ffffff"), 8);
                EndObject(piece);
            }
            Plant(-3.5, -4.6, .8);
            breakRoom.Add(new Spot { X = -3.2, Z = -8.9, Facing = 180, Pose = "stand", Chain = new[] { P(-3.2, -5.6), P(-2.8, -5.6), P(-2.8, HallZ) } });
            foreach (var s in new[] { new Spot { X = -2.15, Z = -6.9, Facing = 90, Pose = "chat" }, new Spot { X = -.85, Z = -6.9, Facing = 270, Pose = "chat" },
                new Spot { X = -.05, Z = -6.9, Facing = 90, Pose = "chat" }, new Spot { X = 1.25, Z = -6.9, Facing = 270, Pose = "chat" } }) {
                s.Chain = new[] { P(s.X, -5.6), P(-2.8, -5.6), P(-2.8, HallZ) }; breakRoom.Add(s);
            }
        }
        void BuildGameRoom() {
            var pingPong = BeginObject("ping-pong", 5.4, -7.2);
            Box(5.4, .76, -7.2, 2.7, .06, 1.5, C("#1f4f8a")); Box(5.4, .795, -7.2, 2.7, .006, .03, C("#ffffff"));
            Box(5.4, .87, -7.2, .02, .16, 1.6, C("#dddddd"));
            foreach (double lx in new[] { -1.1, 1.1 }) foreach (double lz in new[] { -.6, .6 }) Box(5.4 + lx, .37, -7.2 + lz, .06, .74, .06, C("#333333"));
            EndObject(pingPong);
            Rug(5.4, -7.2, 4.4, 3, C("#c47b3a"));
            Cylinder(7.3, .22, -9.2, .42, .44, C("#e05a4a"), 14); Cylinder(6.3, .22, -9.4, .42, .44, C("#4aa0e0"), 14);
            var gameArcade = BeginObject("arcade", 2.6, -9.4);
            Box(2.6, .9, -9.5, .7, 1.8, .7, C("#2a2440")); LiveFace(2.6, -9.14, 0, 0, 1.25, 0, .5, .4, .02, .9, C("#c050e0"), C("#40c0e0"), C("#e0c040"), C("#e05070")); EndObject(gameArcade);
            breakRoom.Add(new Spot { X = 3.6, Z = -7.2, Facing = 90, Pose = "paddle", Chain = new[] { P(3.6, -5.0), P(3.2, -5.0), P(3.2, HallZ) } });
            breakRoom.Add(new Spot { X = 7.2, Z = -7.2, Facing = 270, Pose = "paddle", Chain = new[] { P(7.2, -5.0), P(3.2, -5.0), P(3.2, HallZ) } });
            breakRoom.Add(new Spot { X = 4.6, Z = -5.4, Facing = 180, Pose = "chat", Chain = new[] { P(4.6, -5.0), P(3.2, -5.0), P(3.2, HallZ) } });
            breakRoom.Add(new Spot { X = 6.3, Z = -5.4, Facing = 180, Pose = "chat", Chain = new[] { P(6.3, -5.0), P(3.2, -5.0), P(3.2, HallZ) } });
        }
        void BuildServerRoom() {
            for (double x = 8.8; x < 15.8; x += .78) {
                Box(x, .95, -9.45, .7, 1.9, .85, C("#1c1f24"));
                for (int led = 0; led < 6; led++) Led(x - .2 + led % 3 * .2, .5 + led / 3 * .7, -9.015, (int)(x * 7 + led * 3) % 4);
            }
            Screen(12.4, 1.0, -4.15, 180, 3, .9, C("#2a8a6a"));
            foreach (double x in new[] { 10.4, 12.4, 14.4 }) {
                var s = Desk(x, -6.9, 0, "type");
                SetChain(s, P(x, -5.2), P(9.2, -5.2), P(9.2, HallZ));
                ops.Add(s);
            }
        }
        void BuildReception() {
            reception = Desk(-13, -.3, 180, "type");
            SetChain(reception, P(-13, HallZ));
            Box(-13, .55, .35, 2.4, 1.1, .3, C("#d8cbb0")); Box(-13, 1.12, .35, 2.5, .05, .4, C("#3a2e26"));
            Box(-15.9, 1.0, -.5, .05, .8, 2, C("#d6ab62"));
            Sofa(-13.2, 2.75, 180, 2.6, C("#7a5a3a"));
            Plant(-10.5, 3.0); Plant(-15.5, -2.0, .9);
            Rug(-13, 1.5, 3, 1.4, C("#4a3a5a"));
        }
        void BuildLab() {
            lab = Desk(-13.6, 7, 90, "type");
            SetChain(lab, P(-11.2, 6.5), P(-8.6, 6.5), P(-5, 6.5), P(-5, HallZ));
            Shelf(-15.75, 6.2, 90, 4.2); Shelf(-13, 9.75, 0, 3.4);
            Box(-11.2, 1.0, 3.62, 2.2, 1.0, .05, C("#f5f5f0")); Box(-11.2, 1.0, 3.65, 1.4, .3, .01, C("#3a78c8"));
            Box(-12.4, .74, 4.9, 1.4, .06, .8, C("#d9c7a5")); Box(-12.4, .36, 4.9, .2, .72, .5, C("#55595e"));
            Plant(-10.6, 9.4);
        }
        void BuildLounge() {
            // Pool tables
            foreach (double z in new[] { 1.2, 5.3 }) {
                var poolTable = BeginObject("pool-table", -7.7, z);
                Decal(floorShadows, -7.7, z, 3.2, 2.1, 0, shadowMaterial, .022);
                Box(-7.7, .45, z, 2.5, .6, 1.4, C("#5a3a22")); Box(-7.7, .77, z, 2.3, .04, 1.2, C("#2f7a4a"));
                foreach (double lx in new[] { -1.1, 1.1 }) foreach (double lz in new[] { -.55, .55 }) Box(-7.7 + lx, .1, z + lz, .2, .2, .2, C("#3a2616"));
                Color[] balls = { C("#ffffff"), C("#e8c33a"), C("#c0392b"), C("#2e64b0"), C("#1d1d1d"), C("#8e44ad") };
                for (int i = 0; i < balls.Length; i++) Cylinder(-8.2 + i % 3 * .3 + (i > 2 ? .4 : 0), .81, z - .2 + i / 3 * .35, .045, .06, balls[i], 8);
                Box(-7.3, .82, z + .3, 1.2, .025, .025, C("#c9a06a"), 15);
                EndObject(poolTable);
            }
            // TV corner
            Rug(-1.9, 3.5, 3, 3.4, C("#6a4a7a"));
            Screen(-.12, 1.15, 3.5, 270, 2.2, 1.1, C("#3a78c8"));
            Box(-1.6, .2, 3.5, .7, .4, 1.2, C("#3a2a20"));
            var sofa = Sofa(-3.2, 3.5, 90, 2.6, C("#8a3b3b"));
            foreach (var s in sofa) { s.Chain = new[] { P(-2.4, s.Z), P(-2.4, HallZ) }; lounge.Add(s); }
            // Pool players
            lounge.Add(new Spot { X = -9.35, Z = 1.2, Facing = 90, Pose = "pool", Chain = new[] { P(-9.35, HallZ) } });
            lounge.Add(new Spot { X = -6.05, Z = 1.2, Facing = 270, Pose = "pool", Chain = new[] { P(-6.05, HallZ) } });
            lounge.Add(new Spot { X = -9.35, Z = 5.3, Facing = 90, Pose = "pool", Chain = new[] { P(-9.35, HallZ) } });
            lounge.Add(new Spot { X = -6.05, Z = 5.3, Facing = 270, Pose = "pool", Chain = new[] { P(-6.05, 3.3), P(-5, 3.3), P(-5, HallZ) } });
            // Chatting near the hallway
            lounge.Add(new Spot { X = -4.3, Z = -1.3, Facing = 90, Pose = "chat", Chain = new[] { P(-4.3, HallZ) } });
            lounge.Add(new Spot { X = -3.4, Z = -1.3, Facing = 270, Pose = "chat", Chain = new[] { P(-3.4, HallZ) } });
            // Bean bags
            foreach (var b in new[] { new[] { -2.2, 7.6, 150, -2.2 }, new[] { -1.0, 8.6, 200, -1.0 }, new[] { -3.3, 8.9, 165, -2.4 } }) {
                var bag = BeginObject("bean-bag", b[0], b[1]);
                Cylinder(b[0] + Math.Sin(b[2] * Math.PI / 180) * -.05, .2, b[1], .45, .4, C(b[0] < -3 ? "#3a8a8a" : b[0] < -1.5 ? "#e0a030" : "#c0504d"), 14);
                EndObject(bag);
                var s = new Spot { X = b[0], Z = b[1], Facing = b[2], Pose = "lowsit" };
                s.Chain = b[3] == b[0] ? new[] { P(b[0], HallZ) } : new[] { P(b[3], b[1]), P(b[3], HallZ) };
                lounge.Add(s);
            }
            // Arcade machines
            foreach (double z in new[] { 8.0, 9.2 }) {
                var arcade = BeginObject("arcade", -9.4, z);
                Box(-9.55, .85, z, .6, 1.7, .7, C("#2a2440")); LiveFace(-9.24, z, 0, 0, 1.2, 0, .02, .45, .5, .8 + z * .05, C(z < 9 ? "#e0507a" : "#50c0e0"), C("#f0d050"), C("#7050e0"), C("#50e090"));
                Box(-9.15, .95, z, .25, .06, .6, C("#1a1a1a"));
                EndObject(arcade);
                lounge.Add(new Spot { X = -8.75, Z = z, Facing = 270, Pose = "play", Chain = new[] { P(-5, z), P(-5, HallZ) } });
            }
            Plant(-9.5, -2.0, .9); Plant(-.5, -2.0, .9); Plant(-.5, 9.5); Plant(-6.5, 9.5, .8);
        }
        void BuildWorkspace() {
            double[] rows = { .4, 3.9, 7.4 }; double[] xs = { 3.2, 5.4, 7.6, 9.8, 12.0, 14.2 };
            foreach (double rz in rows) {
                Box(8.7, 1.0, rz - .4, 12.2, .45, .04, C("#8b8f86"));
                foreach (double x in xs) {
                    var s = Desk(x, rz, 0, "type");
                    SetChain(s, P(x, rz + 1.55), P(1.0, rz + 1.55), P(1.0, HallZ));
                    desks.Add(s);
                }
            }
            Screen(8.6, 1.05, -2.35, 0, 3.4, .9, C("#c8763a"));
            var cooler = BeginObject("cooler", 15.6, 9.4);
            Box(15.6, .6, 9.4, .5, 1.2, .5, C("#d8e4ec")); Cylinder(15.6, 1.35, 9.4, .16, .35, C("#7ab8e0"), 10);
            EndObject(cooler);
            Plant(15.5, -2.0); Plant(.6, 9.5); Plant(15.5, 5.6, .9); Plant(.6, 3.0, .8);
        }

        // ---------- preview (Agentic Studio.exe --office-preview): sample statuses, no job files ----------
        public static Window PreviewWindow() {
            var scene = new OfficeScene();
            string[] roles = { "queue-agent", "planning-agent", "setup-agent", "research-agent", "architecture-agent", "content-agent", "design-agent", "development-agent", "technical-seo-agent", "qa-agent", "release-agent", "measurement-agent" };
            var tasks = roles.Select((r, i) => new OfficeTask { Role = r, Status = i < 4 ? "done" : "pending", Title = "Sample step " + (i + 1), Description = "Preview only.", Group = "work" }).ToList();
            tasks[4].Status = "running"; tasks[6].Status = "failed";
            scene.Update(tasks);
            int next = 4;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(16) };
            timer.Tick += delegate {
                tasks[next].Status = "done"; next = next + 1 >= tasks.Count ? 4 : next + 1;
                if (next == 4) foreach (var t in tasks.Skip(4)) t.Status = "pending";
                tasks[next].Status = "running"; scene.Update(tasks);
            };
            timer.Start();
            return new Window { Title = "Office preview", Width = 1150, Height = 700, Content = scene, Background = Brushes.Black };
        }

        // East wing: four department offices off the extended hallway. Each has two columns of desks and a walking lane on its right.
        void BuildDepartments() {
            Color wall = C("#e7ddcc");
            Floor(16, -10, 21, -4, Carpet("#3b5872", 21), 2); Floor(21, -10, 26, -4, Carpet("#5a4a6e", 22), 2);
            Floor(16, -2.5, 21, 10, Carpet("#2f5a52", 23), 2); Floor(21, -2.5, 26, 10, Carpet("#7a5a2e", 24), 2);
            Wall(16, -4, 26, -4, wall, 20.4, 25.4); Wall(21, -10, 21, -4, wall);
            Wall(16, -2.5, 26, -2.5, wall, 20.4, 25.4); Wall(21, -2.5, 21, 10, wall);
            BuildDepartment("Research & SEO", 16, new[] { -8.9, -6.6 }, C("#3a78c8"));
            BuildDepartment("Quality & Release", 21, new[] { -8.9, -6.6 }, C("#8a5ac8"));
            BuildDepartment("Design & Development", 16, new[] { .3, 2.6, 4.9, 7.2 }, C("#2fa08a"));
            BuildDepartment("Content", 21, new[] { .3, 2.6, 4.9, 7.2 }, C("#d08a3c"));
            RoomLabel("RESEARCH & SEO", 18.5, -4.6); RoomLabel("QUALITY & RELEASE", 23.5, -4.6);
            RoomLabel("DESIGN & DEVELOPMENT", 18.5, 9.5); RoomLabel("CONTENT", 23.5, 9.5);
        }
        void BuildDepartment(string name, double x1, double[] rows, Color accent) {
            var spots = new List<Spot>();
            double lane = x1 + 4.4;
            bool north = rows[0] < -4;
            // Department sign on the back wall and a plant by the door.
            Box(x1 + 2.5, 1.0, north ? -9.9 : 9.9, 2.2, .45, .05, accent, 0, true);
            Plant(x1 + .45, north ? -4.5 : -2.0, .8);
            foreach (double z in rows) foreach (double cx in new[] { x1 + 1.35, x1 + 3.1 }) {
                var spot = Desk(cx, z, 0, "type");
                double aisle = z + 1.5;
                SetChain(spot, P(cx, aisle), P(lane, aisle), P(lane, HallZ));
                spots.Add(spot);
            }
            departments[name] = spots;
        }

        // ---------- self-check (Agentic Studio.exe --scene-test) ----------
        public static string SelfCheck() {
            var scene = new OfficeScene();
            scene.Measure(new Size(1100, 700)); scene.Arrange(new Rect(0, 0, 1100, 700));
            var tasks = new List<OfficeTask>();
            string[] roles = { "queue-agent", "planning-agent", "research-agent", "content-agent", "development-agent", "qa-agent", "release-agent" };
            string[] states = { "done", "running", "failed", "pending", "pending", "pending", "pending" };
            for (int i = 0; i < roles.Length; i++) tasks.Add(new OfficeTask { Role = roles[i], Status = states[i], Title = "Step " + (i + 1), Description = "Test", Group = "work" });
            scene.Update(tasks);
            if (scene.people.Count(p => p.Active && !p.Staff) != roles.Length) throw new Exception("Expected one character per agent in the task.");
            if (scene.people.Select(p => p.Name).Distinct().Count() != scene.people.Count) throw new Exception("Agent names are not unique.");
            var planner = scene.people.First(p => p.Role == "planning-agent");
            if (planner.Workstation != scene.meeting[0] || planner.Target != planner.Workstation || Math.Abs(planner.X - planner.Workstation.X) > .01) throw new Exception("The planning agent is not planning in the meeting room.");
            if (!scene.departments["Content"].Contains(scene.people.First(p => p.Role == "content-agent").Workstation) || !scene.departments["Design & Development"].Contains(scene.people.First(p => p.Role == "development-agent").Workstation) ||
                !scene.departments["Research & SEO"].Contains(scene.people.First(p => p.Role == "research-agent").Workstation) || !scene.departments["Quality & Release"].Contains(scene.people.First(p => p.Role == "qa-agent").Workstation)) throw new Exception("Agents do not work in their department offices.");
            // The task has started, so agents still waiting already sit at their own desk.
            var writer = scene.people.First(p => p.Role == "content-agent");
            scene.Step(.1);
            if (writer.Target != writer.Workstation || Math.Abs(writer.X - writer.Workstation.X) > .01 || writer.CurrentPose != "sit") throw new Exception("A waiting agent is not sitting at their desk after the task started.");
            if (scene.people.Where(p => p.Active && p.Status == "pending").Any(p => p.Target != p.Workstation)) throw new Exception("Not every waiting agent went to their desk.");
            // A status change makes characters walk: planning finishes and leaves the meeting room, content starts.
            tasks[2].Status = "done"; tasks[3].Status = "running"; tasks[1].Status = "done";
            scene.Update(tasks);
            if (planner.Path.Count < 2) throw new Exception("The finished agent did not get a walking route.");
            double startX = planner.X, startZ = planner.Z; scene.Step(.5);
            if (Math.Abs(planner.X - startX) + Math.Abs(planner.Z - startZ) < .2 || planner.CurrentPose != "walk") throw new Exception("The agent did not walk.");
            for (int i = 0; i < 1200; i++) scene.Step(1 / 30.0);
            if (writer.Path.Count != 0 || Math.Abs(writer.X - writer.Workstation.X) > .01 || writer.CurrentPose != "type" || writer.LeftThigh.Angle != -90) throw new Exception("The working agent did not sit and type at their desk.");
            if (planner.Target == null || !scene.RoamSpots.Contains(planner.Target)) throw new Exception("A finished agent did not go on a break.");
            var roamFrom = planner.Target; for (int i = 0; i < 1800 && planner.Target == roamFrom; i++) scene.Step(1 / 30.0);
            if (planner.Target == roamFrom || !scene.RoamSpots.Contains(planner.Target)) throw new Exception("A finished agent did not walk around.");
            if (writer.Workstation.ScreenGlow.Color == Colors.Transparent) throw new Exception("The working agent's monitor did not turn on.");
            tasks[5].Status = "failed"; scene.Update(tasks); for (int i = 0; i < 1200; i++) scene.Step(1 / 30.0);
            var reviewer = scene.people.First(p => p.Role == "qa-agent");
            if (reviewer.CurrentPose != "alert" || reviewer.Target != reviewer.Workstation.Alert) throw new Exception("An agent that needs input is not waving at their desk.");
            CheckLife(scene);
            CheckDragging(scene);
            CheckSmoothDragAndNames(scene);
            string chosen = null; scene.AgentSelected += role => chosen = role;
            scene.Select(reviewer, false);
            if (chosen != "qa-agent" || scene.card.Visibility != Visibility.Visible || scene.cardName.Text != reviewer.Name) throw new Exception("Selecting an agent did not show their card.");
            scene.UpdateCamera(); double tagX = Canvas.GetLeft(reviewer.Tag);
            scene.Rotate(60, 10); if (Math.Abs(Canvas.GetLeft(reviewer.Tag) - tagX) < 1) throw new Exception("Name tags did not follow the camera.");
            scene.SetZoom(100); if (Math.Abs(scene.ZoomPercent - 300) > .001) throw new Exception("Upper zoom limit failed.");
            scene.SetZoom(.01); if (Math.Abs(scene.ZoomPercent - 60) > .001) throw new Exception("Lower zoom limit failed.");
            scene.MoveView(400, 300); if ((scene.pan - Home).Length < 1) throw new Exception("Moving the view failed.");
            scene.ResetView(); if ((scene.pan - Home).Length > .001 || scene.ZoomPercent != 100) throw new Exception("Reset view failed.");
            // Camera pin: dropping it on a room frames the room, dropping it on an agent follows them.
            scene.FocusRoom("Meeting room");
            if (scene.CameraView != "Meeting room" || Math.Abs(scene.pan.X + 7) > .01 || scene.ZoomPercent < 150) throw new Exception("Dropping the camera on a room did not frame it.");
            scene.ResetView(); scene.UpdateLayout();
            var roomPoint = scene.Project(new Point3D(-1, 0, -7));
            if (scene.PlaceCamera(roomPoint) != "Kitchen") throw new Exception("Dropping the camera on the floor did not find the room under it.");
            scene.ResetView(); scene.UpdateLayout();
            var agentPoint = scene.Project(new Point3D(writer.X, .9 + writer.Lift, writer.Z));
            if (scene.PlaceCamera(agentPoint) != "Following " + writer.Name || scene.following != writer) throw new Exception("Dropping the camera on an agent did not follow them.");
            scene.ResetView(); if (scene.CameraView != "" || scene.following != null) throw new Exception("Reset view did not clear the camera.");
            // Before any step has started the team waits in the lounge.
            var fresh = roles.Select(r => new OfficeTask { Role = r, Status = "pending", Title = "Step", Group = "work" }).ToList();
            scene.Update(fresh);
            if (scene.people.Where(p => p.Active && !p.Staff).Any(p => !scene.lounge.Contains(p.Target))) throw new Exception("Agents left the lounge before the task started.");
            scene.Update(new List<OfficeTask>());
            if (scene.people.Count(p => p.Active && !p.Staff) != CoreTeam.Length || scene.people.Where(p => p.Active && !p.Staff).Any(p => p.Status != "idle")) throw new Exception("The idle team was not shown without a task.");
            return "PASS: 3D office with 4 department offices (" + scene.departments.Values.Sum(d => d.Count) + " desks), planning in the meeting room, " + scene.lounge.Count + " lounge, " + scene.breakRoom.Count + " break and " + scene.desks.Count + " desk spots; once the task starts every agent sits at their desk, the current one types, finished agents wander the break rooms, wave when they need input; monitors light up; smooth dragging of people, furniture (saved layout) and panels; names can be hidden (hover shows one); a guard on patrol and a manager checking on working agents, time-of-day lighting with lamps, shadows, live screens, blinking server lights and street traffic; selection card, camera pin onto rooms and agents, tags follow the camera, zoom limits, pan and reset. No job files were changed.";
        }
    }
}
