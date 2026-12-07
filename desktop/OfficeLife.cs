using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace AgenticStudio {
    // The office's "life": time-of-day lighting with lamps and soft shadows, live screens, blinking server lights,
    // street traffic, and two staff members with their own routine (a security guard and the office manager).
    public partial class OfficeScene {
        // ---------- lighting ----------
        AmbientLight ambient; DirectionalLight sun, fill;
        readonly Model3DGroup floorShadows = new Model3DGroup(), glows = new Model3DGroup();
        readonly Material shadowMaterial = ShadowMaterial();
        readonly RadialGradientBrush lampPool = PoolBrush(), streetPool = PoolBrush(), beamPool = PoolBrush();
        readonly SolidColorBrush lampShade = new SolidColorBrush(Colors.Black), streetHead = new SolidColorBrush(Colors.Black),
            headlights = new SolidColorBrush(Colors.Black), taillights = new SolidColorBrush(Colors.Black);
        public string LightingMode { get; private set; }      // auto (time of day), day, evening, night
        public double Darkness { get; private set; }          // 0 at midday, 1 at night
        double lightingCheckedAt = -99;
        static double? hourOverride;

        static Material ShadowMaterial() {
            var brush = new RadialGradientBrush();
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(120, 0, 0, 0), 0));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(70, 0, 0, 0), .55));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 1));
            var material = new DiffuseMaterial(brush); material.Freeze(); return material;
        }
        // A soft round pool of light. Emissive light adds to what is below it, so black means "off".
        static RadialGradientBrush PoolBrush() {
            var brush = new RadialGradientBrush();
            brush.GradientStops.Add(new GradientStop(Colors.Black, 0)); brush.GradientStops.Add(new GradientStop(Colors.Black, .45));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 1));
            return brush;
        }
        static void SetPool(RadialGradientBrush brush, Color color, double strength) {
            brush.GradientStops[0].Color = Scale(color, strength); brush.GradientStops[1].Color = Scale(color, strength * .42);
        }
        static Color Scale(Color c, double f) { f = Math.Max(0, Math.Min(1, f)); return Color.FromRgb((byte)(c.R * f), (byte)(c.G * f), (byte)(c.B * f)); }
        static Color Mix(Color a, Color b, double t) {
            t = Math.Max(0, Math.Min(1, t));
            return Color.FromArgb((byte)(a.A + (b.A - a.A) * t), (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
        }
        static double Smooth(double x) { x = Math.Max(0, Math.Min(1, x)); return x * x * (3 - 2 * x); }
        static double FaceToward(Point from, Point to) { return Math.Atan2(to.X - from.X, to.Y - from.Y) * 180 / Math.PI; }

        void BuildLights() {
            ambient = new AmbientLight(C("#77706a"));
            sun = new DirectionalLight(C("#fff0d6"), new Vector3D(-.45, -1, -.55));
            fill = new DirectionalLight(C("#4a5262"), new Vector3D(.6, -.35, .8));
            world.Children.Add(ambient); world.Children.Add(sun); world.Children.Add(fill);
            LightingMode = "auto";
            double hour;   // AGENTIC_OFFICE_HOUR=21.5 previews a time of day
            if (double.TryParse(Environment.GetEnvironmentVariable("AGENTIC_OFFICE_HOUR"), NumberStyles.Float, CultureInfo.InvariantCulture, out hour)) hourOverride = hour;
        }
        public void SetLighting(string mode) { LightingMode = mode; UpdateLighting(); if (ViewChanged != null) ViewChanged(); }
        double CurrentHour() {
            if (LightingMode == "day") return 12.5;
            if (LightingMode == "evening") return 18.3;
            if (LightingMode == "night") return 22.5;
            if (hourOverride.HasValue) return hourOverride.Value;
            var now = DateTime.Now; return now.Hour + now.Minute / 60.0;
        }
        // Daylight follows the clock: bright and neutral at midday, golden around sunrise and sunset, blue moonlight at night.
        // Room lamps, street lamps and car lights fade in as it gets dark.
        void UpdateLighting() {
            double h = CurrentHour();
            double day = Smooth((h - 5.6) / 1.6) * (1 - Smooth((h - 17.4) / 1.8));
            double golden = Math.Max(Math.Max(0, 1 - Math.Abs(h - 17.9) / 1.3), .7 * Math.Max(0, 1 - Math.Abs(h - 6.3) / 1.0));
            Darkness = 1 - day;
            ambient.Color = Mix(C("#4b4757"), C("#7c766c"), day);
            sun.Color = Mix(Mix(C("#56648c"), C("#fff1d8"), day), C("#ffa45c"), golden * .6);
            sun.Direction = golden > .05 ? new Vector3D(-.45 - .5 * golden, -1 + .45 * golden, -.55 + .2 * golden) : new Vector3D(-.45, -1, -.55);
            fill.Color = Mix(C("#222a3a"), C("#4a5262"), day);
            double lamps = .2 + .8 * Darkness;
            SetPool(lampPool, C("#ffc27a"), lamps * .85);
            lampShade.Color = Scale(C("#ffd9a0"), .35 + .65 * lamps);
            SetPool(streetPool, C("#ffd296"), Darkness * .9);
            SetPool(beamPool, C("#fff1c8"), Darkness * .7);
            streetHead.Color = Scale(C("#ffe2ac"), .15 + .85 * Darkness);
            headlights.Color = Scale(C("#fff4d0"), .25 + .75 * Darkness);
            taillights.Color = Scale(C("#ff3b2e"), .4 + .6 * Darkness);
            Background = new RadialGradientBrush(Mix(C("#141a26"), C("#33402c"), day), Mix(C("#0a0d14"), C("#1c2219"), day));
        }

        // A flat see-through quad on the floor (shadow or light pool), rotated by angle degrees.
        void Decal(Model3DGroup into, double x, double z, double w, double d, double angle, Material material, double y) {
            into = DecalTarget(into);
            var m = new MeshGeometry3D();
            foreach (var c in new[] { new Point(-.5, -.5), new Point(-.5, .5), new Point(.5, .5), new Point(.5, -.5) }) {
                var p = L(x, z, angle, c.X * w, c.Y * d); m.Positions.Add(new Point3D(p.X, y, p.Y));
            }
            m.TextureCoordinates = new PointCollection { new Point(0, 0), new Point(0, 1), new Point(1, 1), new Point(1, 0) };
            m.TriangleIndices = new Int32Collection(new[] { 0, 1, 2, 0, 2, 3 }); m.Freeze();
            into.Children.Add(new GeometryModel3D(m, material));
        }
        void LightScreen(Spot spot, bool on, bool busy) {
            spot.Busy = on && busy;
            if (spot.ScreenColor == null) return;
            spot.ScreenColor.Color = on ? C(busy ? "#2f6fd0" : "#9a6a1e") : C("#151a20");
            spot.ScreenGlow.Color = on ? C(busy ? "#5aa8ff" : "#ffb84a") : Colors.Transparent;
            if (spot.Pool != null) SetPool(spot.Pool, busy ? C("#4f8fe8") : C("#e8a040"), on ? .55 : 0);
        }
        // Ceiling-light pools in every room, standing lamps, and street lamps along the sidewalk.
        void BuildLightFixtures() {
            var lamp = new EmissiveMaterial(lampPool);
            Action<double, double, double> pool = (x, z, r) => Decal(glows, x, z, r * 2, r * 2, 0, lamp, .03);
            foreach (var p in new[] { P(-13, -7), P(-7, -7.2), P(-1, -7), P(5, -7.1), P(12.2, -7), P(-13, .6), P(-13, 6.8),
                P(-7.7, 1.2), P(-7.7, 5.3), P(-2.2, 3.5), P(-2.6, 8.3), P(18.5, -7), P(23.5, -7), P(18.5, 1.6), P(18.5, 6.2), P(23.5, 1.6), P(23.5, 6.2) }) pool(p.X, p.Y, 2.5);
            foreach (double x in new[] { 4.3, 8.7, 13.1 }) foreach (double z in new[] { 1.4, 4.9, 8.4 }) pool(x, z, 2.3);
            for (double x = -14; x <= 25; x += 3.4) pool(x, HallZ, 1.1);
            foreach (var p in new[] { P(-15.4, -5.0), P(-10.6, -1.9), P(-3.3, 1.7), P(-4.5, 9.4), P(-15.4, 4.0) }) {
                var piece = BeginObject("lamp", p.X, p.Y);
                Cylinder(p.X, .03, p.Y, .2, .05, C("#2a2622"), 12); Cylinder(p.X, .8, p.Y, .03, 1.55, C("#3a342e"), 6);
                LitCylinder(p.X, 1.62, p.Y, .24, .32, C("#efe2c6"), lampShade);
                Decal(glows, p.X, p.Y, 2.6, 2.6, 0, lamp, .032);
                EndObject(piece);
            }
            var street = new EmissiveMaterial(streetPool);
            foreach (double x in new[] { -14.0, -4.0, 6.0, 16.0, 26.0 }) {
                Cylinder(x, 1.4, 12.95, .07, 3.2, C("#4a4e54"), 8); Box(x, 2.98, 12.65, .08, .08, .7, C("#4a4e54"));
                LitBox(x, 2.9, 12.3, .38, .1, .28, C("#d8d0c0"), streetHead);
                Decal(glows, x, 12.4, 5.5, 4.2, 0, street, -.165);
            }
        }
        void LitBox(double x, double y, double z, double w, double h, double d, Color body, SolidColorBrush glow) {
            var mesh = new MeshGeometry3D(); AddBox(mesh, x, y, z, w, h, d, 0); mesh.Freeze(); AddLit(mesh, body, glow);
        }
        void LitCylinder(double x, double y, double z, double r, double h, Color body, SolidColorBrush glow) {
            var mesh = new MeshGeometry3D(); AddCylinder(mesh, x, y, z, r, h, 14); mesh.Freeze(); AddLit(mesh, body, glow);
        }
        void AddLit(MeshGeometry3D mesh, Color body, SolidColorBrush glow) {
            var material = new MaterialGroup(); material.Children.Add(new DiffuseMaterial(new SolidColorBrush(body))); material.Children.Add(new EmissiveMaterial(glow));
            var model = new GeometryModel3D(mesh, material);
            if (target != null) target.Children.Add(model); else AddToScene(model);
        }

        // ---------- live screens and blinking server lights ----------
        sealed class LiveScreen { public SolidColorBrush Brush; public Color[] Colors; public double Speed, Phase; }
        readonly List<LiveScreen> liveScreens = new List<LiveScreen>();
        readonly List<Tuple<SolidColorBrush, Color>> leds = new List<Tuple<SolidColorBrush, Color>>();
        readonly MeshGeometry3D[] ledMeshes = new MeshGeometry3D[4];
        void LiveFace(double cx, double cz, double a, double lx, double y, double lz, double w, double h, double d, double speed, params Color[] colors) {
            var p = L(cx, cz, a, lx, lz); var mesh = new MeshGeometry3D(); AddBox(mesh, p.X, y, p.Y, w, h, d, a); mesh.Freeze();
            var brush = new SolidColorBrush(colors[0]);
            var material = new MaterialGroup(); material.Children.Add(new DiffuseMaterial(new SolidColorBrush(C("#101216")))); material.Children.Add(new EmissiveMaterial(brush));
            AddToScene(new GeometryModel3D(mesh, material));
            liveScreens.Add(new LiveScreen { Brush = brush, Colors = colors, Speed = speed, Phase = liveScreens.Count * 1.37 });
        }
        void Led(double x, double y, double z, int group) {
            if (ledMeshes[group] == null) {
                ledMeshes[group] = new MeshGeometry3D();
                var color = group < 2 ? C("#3cff8a") : C("#4ab0ff"); var brush = new SolidColorBrush(color);
                var material = new MaterialGroup(); material.Children.Add(new DiffuseMaterial(new SolidColorBrush(C("#0c0e10")))); material.Children.Add(new EmissiveMaterial(brush));
                world.Children.Add(new GeometryModel3D(ledMeshes[group], material));
                leds.Add(Tuple.Create(brush, color));
            }
            AddBox(ledMeshes[group], x, y, z, .06, .04, .01, 0);
        }
        void Animate() {
            foreach (var s in liveScreens) {
                double t = (time * s.Speed + s.Phase) % s.Colors.Length; int i = (int)t;
                s.Brush.Color = Mix(s.Colors[i], s.Colors[(i + 1) % s.Colors.Length], Smooth((t - i) * 1.6 - .3));
            }
            for (int k = 0; k < leds.Count; k++) {
                double v = Math.Sin(time * (2.3 + k * 1.7) + k * 2.1) + Math.Sin(time * (5.3 + k) + k);
                leds[k].Item1.Color = v > -.2 ? leds[k].Item2 : Scale(leds[k].Item2, .2);
            }
            // Working monitors flicker gently as the agent types.
            foreach (var spot in desks.Concat(ops).Concat(departments.Values.SelectMany(d => d)).Concat(new[] { exec, lab, reception }))
                if (spot.Busy) spot.ScreenGlow.Color = Color.FromArgb((byte)(185 + 45 * Math.Sin(time * 6.5 + spot.X * 3.1 + spot.Z)), 90, 168, 255);
        }

        // ---------- street traffic ----------
        sealed class Car { public readonly Model3DGroup Root = new Model3DGroup(); public readonly TranslateTransform3D Move = new TranslateTransform3D(); public double X, Speed, Lane; }
        readonly List<Car> cars = new List<Car>();
        void BuildCars() {
            string[] paint = { "#c0392b", "#2e64b0", "#e8e2d6", "#2b2b2b", "#e0a030" };
            for (int i = 0; i < paint.Length; i++) {
                var car = new Car { X = -42 + i * 19, Speed = (i % 2 == 0 ? 1 : -1) * (3.4 + i * .45) };
                car.Lane = car.Speed > 0 ? 14.45 : 16.05;
                target = car.Root; var body = C(paint[i]);
                Box(0, .42, 0, 2.3, .48, 1.02, body); Box(-.15, .82, 0, 1.25, .36, .92, Shade(body, -18));
                Box(-.15, .84, 0, 1.28, .22, .95, C("#2b3540"));
                foreach (double wx in new[] { -.75, .75 }) foreach (double wz in new[] { -.48, .48 }) Box(wx, .2, wz, .42, .4, .14, C("#151515"));
                LitBox(1.16, .45, -.32, .04, .1, .2, C("#f0f0e0"), headlights); LitBox(1.16, .45, .32, .04, .1, .2, C("#f0f0e0"), headlights);
                LitBox(-1.16, .48, -.34, .04, .1, .18, C("#8a1a14"), taillights); LitBox(-1.16, .48, .34, .04, .1, .18, C("#8a1a14"), taillights);
                Decal(car.Root, 2.6, 0, 2.6, 1.7, 0, new EmissiveMaterial(beamPool), .03);
                Decal(car.Root, 0, 0, 2.7, 1.4, 0, shadowMaterial, .02);
                target = null;
                var transform = new Transform3DGroup();
                if (car.Speed < 0) transform.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 1, 0), 180)));
                transform.Children.Add(car.Move); car.Root.Transform = transform;
                car.Move.OffsetY = -.19; car.Move.OffsetZ = car.Lane; car.Move.OffsetX = car.X;
                world.Children.Add(car.Root); cars.Add(car);
            }
        }
        void MoveCars(double dt) {
            foreach (var car in cars) {
                car.X += car.Speed * dt;
                if (car.X > 47) car.X = -47; else if (car.X < -47) car.X = 47;
                car.Move.OffsetX = car.X;
            }
        }

        // ---------- staff: security guard and office manager ----------
        Person guard, manager;
        readonly List<Tuple<Spot, string, double>> guardRoute = new List<Tuple<Spot, string, double>>();
        Spot coffeeSpot;
        void CreateStaff() {
            guard = NewStaff("security-guard", "Gus", "Security guard", "#2c3e66", "#1e1a16", "#b97f58", "#1d2433", false, "guard", C("#6f9be8"));
            manager = NewStaff("office-manager", "Morgan", "Office manager", "#3a3d46", "#3b2a20", "#f1c9a5", "#2b2d33", true, "manager", C("#c9a2ef"));
            // The guard watches the front door, then walks a loop through the hallway, server room and east wing.
            var post = new Spot { X = -15.2, Z = -.9, Facing = 90, Pose = "guard", Chain = new[] { P(-14.9, -1.8), P(-13, -1.8), P(-13, HallZ) } };
            Func<double, double, string, Spot> hall = (x, facing, pose) => new Spot { X = x, Z = HallZ, Facing = facing, Pose = pose, Chain = new[] { P(x, HallZ) } };
            guardRoute.Add(Tuple.Create(post, "Watching the front entrance", 24.0));
            guardRoute.Add(Tuple.Create(hall(-6, 180, "guard"), "On patrol", 2.0));
            guardRoute.Add(Tuple.Create(new Spot { X = 9.2, Z = -5.3, Facing = 0, Pose = "guard", Chain = new[] { P(9.2, HallZ) } }, "Checking the server room", 5.0));
            guardRoute.Add(Tuple.Create(hall(17.5, 0, "guard"), "On patrol", 2.0));
            guardRoute.Add(Tuple.Create(hall(24.6, 90, "guard"), "Checking the east wing", 4.0));
            guardRoute.Add(Tuple.Create(hall(4, 180, "guard"), "On patrol", 1.5));
            coffeeSpot = new Spot { X = -2.2, Z = -8.9, Facing = 180, Pose = "stand", Chain = new[] { P(-2.2, -5.6), P(-2.8, -5.6), P(-2.8, HallZ) } };
            SendTo(guard, post, true); Arrive(guard, guardRoute[0].Item2, 12);
            SendTo(manager, exec, true); Arrive(manager, "Reviewing the team's progress", 8);
            LightScreen(exec, true, true);
        }
        Person NewStaff(string role, string name, string job, string shirt, string hair, string skin, string pants, bool longHair, string outfit, Color tagColor) {
            var p = new Person { Role = role, Name = name, JobTitle = job, Staff = true, Active = true, Status = "staff", TagColor = tagColor, Seed = Math.Abs(role.GetHashCode() % 1000) / 100.0 };
            BuildPerson(p, C(shirt), C(hair), C(skin), C(pants), longHair, outfit);
            BuildTag(p); people.Add(p); crowd.Children.Add(p.Root); p.Tag.Visibility = Visibility.Visible;
            return p;
        }
        // Uniform details: the guard's cap and badge, the manager's collar and tie.
        void Outfit(Person p, string outfit, Model3DGroup head) {
            var keep = target;
            if (outfit == "guard") {
                target = head; Box(0, 1.865, 0, .31, .08, .31, C("#1f2c4c")); Box(0, 1.835, .19, .3, .025, .16, C("#18223a")); Box(0, 1.87, .157, .07, .05, .01, C("#e0b84a"), 0, true);
                target = p.Body; Box(.12, 1.33, .128, .07, .08, .01, C("#e0b84a"), 0, true); Box(0, .985, 0, .41, .05, .23, C("#111111"));
            } else if (outfit == "manager") {
                target = p.Body; Box(0, 1.44, .127, .17, .05, .01, C("#f4f1ea")); Box(0, 1.25, .128, .06, .32, .01, C("#a83232"));
                Box(-.13, 1.25, .127, .1, .45, .01, Shade(C("#3a3d46"), -12)); Box(.13, 1.25, .127, .1, .45, .01, Shade(C("#3a3d46"), -12));
            }
            target = keep;
        }
        void Arrive(Person p, string line, double dwell) { p.Arrived = true; p.StaffLine = line; p.DwellUntil = time + dwell; RefreshTag(p); }
        void Depart(Person p, Spot spot, string walking, string arriving, double dwell) {
            p.Arrived = false; p.StaffLine = walking; p.ArriveLine = arriving; p.NextDwell = dwell; SendTo(p, spot, false); RefreshTag(p);
            if (p == manager) LightScreen(exec, false, false);
        }
        bool ManagerAtDesk() { return manager != null && manager.Target == exec && manager.Path.Count == 0; }
        void StaffStep() {
            foreach (var p in new[] { guard, manager }) {
                if (p == null || p.Path.Count > 0 || p.Held || p.Carried) continue;
                if (!p.Arrived) { Arrive(p, p.ArriveLine, p.NextDwell); if (p == manager && p.Target == exec) LightScreen(exec, true, true); continue; }
                if (time < p.DwellUntil) continue;
                if (p == guard) GuardNext(); else ManagerNext();
            }
        }
        void GuardNext() {
            guard.Route = (guard.Route + 1) % guardRoute.Count;
            var stop = guardRoute[guard.Route];
            Depart(guard, stop.Item1, "On patrol", stop.Item2, guard.Route == 0 ? 18 + roamer.NextDouble() * 14 : stop.Item3);
        }
        // The manager checks on whoever is working (or helps whoever needs input), then goes back to the office.
        void ManagerNext() {
            var working = people.Where(p => p.Active && !p.Staff && (p.Status == "running" || p.Status == "failed") && p.Workstation != null && p.Workstation.Visit != null).ToList();
            bool atDesk = manager.Target == exec;
            if (working.Count > 0 && (atDesk || roamer.NextDouble() < .45)) {
                var others = working.Where(p => p != manager.Visiting).ToList();
                if (others.Count > 0 || atDesk) {
                    var pick = others.Count > 0 ? others[roamer.Next(others.Count)] : working[0];
                    manager.Visiting = pick;
                    Depart(manager, pick.Workstation.Visit, "Walking over to " + pick.Name, (pick.Status == "failed" ? "Helping " : "Checking on ") + pick.Name, 7 + roamer.NextDouble() * 4);
                    return;
                }
            }
            if (!atDesk) { manager.Visiting = null; Depart(manager, exec, "Heading back to the office", "Reviewing the team's progress", 14 + roamer.NextDouble() * 10); return; }
            if (roamer.NextDouble() < .3) { manager.Visiting = null; Depart(manager, coffeeSpot, "Going for a coffee", "Getting a coffee", 6); return; }
            manager.DwellUntil = time + 8;
        }
        void RefreshStaffTag(Person p) {
            p.TagDot.Fill = new SolidColorBrush(p.TagColor);
            p.TagLine.Text = p.StaffLine; p.TagLine.Visibility = Visibility.Visible;
            p.Tag.BorderBrush = new SolidColorBrush(Shade(p.TagColor, -40)); p.Tag.BorderThickness = new Thickness(1);
            p.RingColor.Color = Colors.Transparent; p.RingGlow.Color = Colors.Transparent;
        }

        // ---------- self-check for the office life (part of --scene-test) ----------
        static void CheckLife(OfficeScene scene) {
            var g = scene.guard; var m = scene.manager;
            if (g == null || m == null || !g.Active || !m.Active || !g.Staff || !m.Staff) throw new Exception("The guard and the manager are not in the office.");
            if (g.Tag.Visibility != Visibility.Visible || m.Tag.Visibility != Visibility.Visible) throw new Exception("The guard and manager have no name tags.");
            m.DwellUntil = scene.time;
            foreach (var x in scene.people.Where(q => q.Held)) x.Held = false;
            for (int i = 0; i < 3600 && !(m.Visiting != null && m.Arrived && m.Target == m.Visiting.Workstation.Visit); i++) scene.Step(1 / 30.0);
            if (m.Visiting == null || !m.Arrived || m.Target != m.Visiting.Workstation.Visit) throw new Exception("The manager did not walk over to a working agent.");
            for (int i = 0; i < 3; i++) scene.Step(1 / 30.0);
            if (!m.StaffLine.Contains(m.Visiting.Name) || Math.Abs(m.X - m.Target.X) > .01 || m.CurrentPose != "chat") throw new Exception("The manager is not talking with the agent they visited.");
            var start = g.Target; g.DwellUntil = scene.time;
            for (int i = 0; i < 1800 && g.Target == start; i++) scene.Step(1 / 30.0);
            if (g.Target == start || g.StaffLine != "On patrol") throw new Exception("The guard did not go on patrol.");
            for (int i = 0; i < 2400 && !g.Arrived; i++) scene.Step(1 / 30.0);
            for (int i = 0; i < 3; i++) scene.Step(1 / 30.0);
            if (!g.Arrived || g.CurrentPose != "guard") throw new Exception("The guard did not reach the next patrol point.");
            string chosen = null; Action<string> listen = role => chosen = role; scene.AgentSelected += listen;
            scene.Select(g, false); scene.AgentSelected -= listen;
            if (chosen != null || scene.following != g || scene.selected == g) throw new Exception("Clicking the guard should follow them, not open a task.");
            scene.ResetView();
            scene.SetLighting("night");
            if (scene.Darkness < .95 || scene.lampPool.GradientStops[0].Color.R < 180 || scene.streetHead.Color.R < 200) throw new Exception("The lamps did not light up at night.");
            scene.SetLighting("day");
            if (scene.Darkness > .05 || scene.lampPool.GradientStops[0].Color.R > 80 || scene.streetPool.GradientStops[0].Color.R > 5) throw new Exception("Daytime lighting is wrong.");
            scene.SetLighting("auto");
            double carX = scene.cars[0].X; var screen = scene.liveScreens[0].Brush.Color; var eyes = new List<double>();
            for (int i = 0; i < 300; i++) { scene.Step(1 / 30.0); eyes.Add(g.EyeScale.ScaleY); }
            if (Math.Abs(scene.cars[0].X - carX) < 3) throw new Exception("Street traffic is not moving.");
            if (scene.liveScreens[0].Brush.Color == screen) throw new Exception("Screens are not animated.");
            if (!eyes.Any(v => v < .5)) throw new Exception("Characters do not blink.");
        }
    }
}
