using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace AgenticStudio {
    // Drag anything: people (pick them up and put them down), furniture (rearrange the office; saved), and the
    // on-screen Camera pin and agent card. Dragging empty floor still rotates the view.
    public partial class OfficeScene {
        // ---------- movable furniture ----------
        sealed class OfficeObject {
            public string Id, Kind; public double BaseX, BaseZ, Dx, Dz;
            public readonly Model3DGroup Root = new Model3DGroup();
            public readonly TranslateTransform3D Move = new TranslateTransform3D();
            public readonly List<Spot> Spots = new List<Spot>();
            public readonly Dictionary<string, Tuple<MeshGeometry3D, Material>> Batches = new Dictionary<string, Tuple<MeshGeometry3D, Material>>();
        }
        readonly List<OfficeObject> objects = new List<OfficeObject>();
        readonly Dictionary<GeometryModel3D, OfficeObject> objectPick = new Dictionary<GeometryModel3D, OfficeObject>();
        OfficeObject currentObject;
        static readonly Dictionary<string, string> KindNames = new Dictionary<string, string> {
            {"desk","desk"},{"sofa","sofa"},{"plant","plant"},{"chair","chair"},{"shelf","bookshelf"},{"lamp","lamp"},{"table","table"},
            {"pool-table","pool table"},{"ping-pong","ping-pong table"},{"arcade","arcade machine"},{"bean-bag","bean bag"},
            {"meeting-table","meeting table"},{"meeting-seat","meeting seat"},{"cooler","water cooler"},{"tv","TV"}};

        // Everything built between BeginObject and EndObject becomes one movable piece. Nested calls join the outer piece.
        OfficeObject BeginObject(string kind, double x, double z) {
            if (currentObject != null || target != null) return null;
            currentObject = new OfficeObject { Kind = kind, BaseX = x, BaseZ = z, Id = kind + "-" + objects.Count(o => o.Kind == kind) };
            return currentObject;
        }
        void EndObject(OfficeObject o) {
            if (o == null || o != currentObject) return;
            foreach (var batch in o.Batches.Values) { batch.Item1.Freeze(); o.Root.Children.Add(new GeometryModel3D(batch.Item1, batch.Item2)); }
            o.Batches.Clear();
            RegisterPick(o, o.Root);
            o.Root.Transform = o.Move; world.Children.Add(o.Root); objects.Add(o);
            currentObject = null;
        }
        void RegisterPick(OfficeObject o, Model3DGroup group) {
            foreach (var child in group.Children) {
                var model = child as GeometryModel3D; if (model != null) objectPick[model] = o;
                var inner = child as Model3DGroup; if (inner != null) RegisterPick(o, inner);
            }
        }
        // Where static geometry goes: into the piece being built, or into the shared batches.
        MeshGeometry3D ObjectMesh(Color color, bool glow) {
            string key = color.ToString() + (glow ? "*" : "");
            Tuple<MeshGeometry3D, Material> batch;
            if (!currentObject.Batches.TryGetValue(key, out batch)) { batch = Tuple.Create(new MeshGeometry3D(), Mat(color, glow)); currentObject.Batches[key] = batch; }
            return batch.Item1;
        }
        void AddToScene(Model3D model) { if (currentObject != null) currentObject.Root.Children.Add(model); else world.Children.Add(model); }
        Model3DGroup DecalTarget(Model3DGroup into) { return currentObject != null && (into == glows || into == floorShadows) ? currentObject.Root : into; }
        void Attach(OfficeObject o, params Spot[] spots) { if (o != null) o.Spots.AddRange(spots.Where(s => s != null)); }
        // Activity spots next to tables, games and bean bags move with them.
        void AttachNearbySpots() {
            var attached = new HashSet<Spot>(objects.SelectMany(o => o.Spots));
            foreach (var spot in lounge.Concat(breakRoom)) {
                if (attached.Contains(spot)) continue;
                var near = objects.Where(o => o.Kind != "plant" && o.Kind != "lamp" && o.Kind != "desk").OrderBy(o => Dist(o.BaseX, o.BaseZ, spot.X, spot.Z)).FirstOrDefault();
                if (near != null && Dist(near.BaseX, near.BaseZ, spot.X, spot.Z) < 1.9) near.Spots.Add(spot);
            }
        }
        static double Dist(double x1, double z1, double x2, double z2) { return Math.Sqrt((x1 - x2) * (x1 - x2) + (z1 - z2) * (z1 - z2)); }
        OfficeObject HitObject(Point at) {
            OfficeObject found = null;
            VisualTreeHelper.HitTest(viewport, null, delegate(HitTestResult result) {
                var ray = result as RayMeshGeometry3DHitTestResult;
                var model = ray == null ? null : ray.ModelHit as GeometryModel3D;
                if (model == null) return HitTestResultBehavior.Continue;
                if (pick.ContainsKey(model)) return HitTestResultBehavior.Stop;          // a person is in front
                if (objectPick.TryGetValue(model, out found)) return HitTestResultBehavior.Stop;
                return HitTestResultBehavior.Continue;
            }, new PointHitTestParameters(at));
            return found;
        }
        // Move a piece to an offset from where it was built. Its spots, and anyone sitting or standing at them, move along.
        void MoveObject(OfficeObject o, double dx, double dz) {
            dx = Math.Max(-15.5 - o.BaseX, Math.Min(25.5 - o.BaseX, dx)); dz = Math.Max(-9.6 - o.BaseZ, Math.Min(9.6 - o.BaseZ, dz));
            double sx = dx - o.Dx, sz = dz - o.Dz; if (Math.Abs(sx) < 1e-9 && Math.Abs(sz) < 1e-9) return;
            o.Dx = dx; o.Dz = dz; o.Move.OffsetX = dx; o.Move.OffsetZ = dz;
            var chains = new HashSet<Point[]>();
            foreach (var spot in o.Spots) foreach (var s in new[] { spot, spot.Alert, spot.Visit }) {
                if (s == null) continue;
                foreach (var p in people.Where(x => x.Active && x.Target == s && !x.Carried)) {
                    if (p.Path.Count == 0) { p.X += sx; p.Z += sz; } else { var last = p.Path[p.Path.Count - 1]; last.P = new Point(last.P.X + sx, last.P.Y + sz); }
                }
                s.X += sx; s.Z += sz;
                if (s.Chain != null && s.Chain.Length > 1 && chains.Add(s.Chain)) s.Chain[0] = new Point(s.Chain[0].X + sx, s.Chain[0].Y + sz);
            }
        }
        public void ResetLayout() {
            foreach (var o in objects) MoveObject(o, 0, 0);
            foreach (var panel in new FrameworkElement[] { cameraPin, card }) { panel.ClearValue(MarginProperty); panel.ClearValue(HorizontalAlignmentProperty); panel.ClearValue(VerticalAlignmentProperty); }
            cameraPin.Margin = new Thickness(12); cameraPin.HorizontalAlignment = HorizontalAlignment.Right; cameraPin.VerticalAlignment = VerticalAlignment.Top;
            card.Margin = new Thickness(12); card.HorizontalAlignment = HorizontalAlignment.Left; card.VerticalAlignment = VerticalAlignment.Bottom;
            SaveLayout();
        }

        // ---------- saved layout ----------
        string layoutFile;
        // Where furniture and panel positions are saved (desktop/office-layout.json). Setting it loads the saved layout.
        public string LayoutFile {
            get { return layoutFile; }
            set { layoutFile = value; LoadLayout(); }
        }
        void LoadLayout() {
            if (String.IsNullOrEmpty(layoutFile) || !File.Exists(layoutFile)) return;
            try {
                var data = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(layoutFile));
                object value;
                if (data.TryGetValue("objects", out value) && value is Dictionary<string, object>)
                    foreach (var pair in (Dictionary<string, object>)value) {
                        var o = objects.FirstOrDefault(x => x.Id == pair.Key); var xy = pair.Value as System.Collections.ArrayList;
                        if (o != null && xy != null && xy.Count == 2) MoveObject(o, Convert.ToDouble(xy[0]), Convert.ToDouble(xy[1]));
                    }
                if (data.TryGetValue("panels", out value) && value is Dictionary<string, object>)
                    foreach (var pair in (Dictionary<string, object>)value) {
                        var panel = pair.Key == "camera" ? cameraPin : pair.Key == "card" ? (FrameworkElement)card : null; var xy = pair.Value as System.Collections.ArrayList;
                        if (panel != null && xy != null && xy.Count == 2) PlacePanel(panel, Convert.ToDouble(xy[0]), Convert.ToDouble(xy[1]), false);
                    }
            } catch { }   // an unreadable layout file just means the default layout
        }
        void SaveLayout() {
            if (String.IsNullOrEmpty(layoutFile)) return;
            var moved = new Dictionary<string, object>();
            foreach (var o in objects.Where(x => Math.Abs(x.Dx) > .001 || Math.Abs(x.Dz) > .001)) moved[o.Id] = new[] { Math.Round(o.Dx, 3), Math.Round(o.Dz, 3) };
            var panels = new Dictionary<string, object>();
            if (cameraPin.HorizontalAlignment == HorizontalAlignment.Left && cameraPin.VerticalAlignment == VerticalAlignment.Top) panels["camera"] = new[] { cameraPin.Margin.Left, cameraPin.Margin.Top };
            if (card.HorizontalAlignment == HorizontalAlignment.Left && card.VerticalAlignment == VerticalAlignment.Top) panels["card"] = new[] { card.Margin.Left, card.Margin.Top };
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(layoutFile));
                File.WriteAllText(layoutFile + ".tmp", new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new Dictionary<string, object> { { "objects", moved }, { "panels", panels } }));
                if (File.Exists(layoutFile)) File.Delete(layoutFile);
                File.Move(layoutFile + ".tmp", layoutFile);
            } catch { }
        }

        // ---------- dragging ----------
        Person dragPersonCandidate, carried; OfficeObject dragObjectCandidate, draggedObject;
        FrameworkElement movingPanel; Vector panelGrab, objectGrab;
        public string DragStatus { get; private set; }     // what is being dragged, for the status line
        void StartCarry(Person p) {
            carried = p; p.Carried = true; p.Held = false; p.Path.Clear();
            DragStatus = "Moving " + p.Name; Cursor = System.Windows.Input.Cursors.SizeAll;
            if (ViewChanged != null) ViewChanged();
        }
        void MoveCarried(Point at) {
            var g = GroundPoint(at); if (!g.HasValue || carried == null) return;
            carried.X = Math.Max(-15.6, Math.Min(25.6, g.Value.X)); carried.Z = Math.Max(-9.6, Math.Min(9.6, g.Value.Y));
            Apply(carried, "carried"); PositionTags();
        }
        // Put a person down. They stay there for a while, then walk back to what their task needs.
        void DropCarried() {
            var p = carried; if (p == null) return;
            carried = null; p.Carried = false;
            var spots = AllSpots().ToList();
            var nearest = spots.OrderBy(s => Dist(s.X, s.Z, p.X, p.Z)).First();
            var drop = new Spot { X = p.X, Z = p.Z, Facing = p.Heading, Pose = "stand", Chain = new[] { P(nearest.X, nearest.Z) }.Concat(nearest.Chain ?? new Point[0]).ToArray() };
            p.Target = drop; p.From = drop; p.Path.Clear(); p.Held = true; p.HoldUntil = time + 12;
            Apply(p, "stand"); DragStatus = ""; Cursor = null; PositionTags();
            if (ViewChanged != null) ViewChanged();
        }
        IEnumerable<Spot> AllSpots() {
            return desks.Concat(ops).Concat(meeting).Concat(departments.Values.SelectMany(d => d)).Concat(lounge).Concat(breakRoom).Concat(overflow)
                .Concat(new[] { exec, lab, reception }).Where(s => s != null && s.Chain != null);
        }
        void ReleaseHeld(Person p) {
            p.Held = false;
            if (p == guard) { guard.Arrived = false; var stop = guardRoute[guard.Route]; Depart(guard, stop.Item1, "Back on patrol", stop.Item2, stop.Item3); }
            else if (p == manager) { manager.Visiting = null; Depart(manager, exec, "Heading back to the office", "Reviewing the team's progress", 12); }
            else AssignSpots();
        }
        void StartObjectDrag(OfficeObject o, Point at) {
            var g = GroundPoint(at); if (!g.HasValue) return;
            draggedObject = o; objectGrab = new Vector(o.BaseX + o.Dx - g.Value.X, o.BaseZ + o.Dz - g.Value.Y);
            o.Move.OffsetY = .12; DragStatus = "Moving the " + (KindNames.ContainsKey(o.Kind) ? KindNames[o.Kind] : o.Kind);
            Cursor = System.Windows.Input.Cursors.SizeAll; if (ViewChanged != null) ViewChanged();
        }
        void MoveDraggedObject(Point at) {
            var g = GroundPoint(at); if (!g.HasValue || draggedObject == null) return;
            var o = draggedObject;
            MoveObject(o, g.Value.X + objectGrab.X - o.BaseX, g.Value.Y + objectGrab.Y - o.BaseZ);
            PositionTags();
        }
        void DropObject() {
            if (draggedObject == null) return;
            draggedObject.Move.OffsetY = 0; draggedObject = null; DragStatus = ""; Cursor = null; SaveLayout();
            if (ViewChanged != null) ViewChanged();
        }
        // On-screen panels (the Camera pin by its grip, the agent card by its header) can be moved anywhere in the view.
        void StartPanelMove(FrameworkElement panel, Point at) {
            var topLeft = panel.TranslatePoint(new Point(0, 0), this);
            movingPanel = panel; panelGrab = at - topLeft; CaptureMouse(); Cursor = System.Windows.Input.Cursors.SizeAll;
        }
        void PlacePanel(FrameworkElement panel, double left, double top, bool save) {
            double w = panel.ActualWidth > 0 ? panel.ActualWidth : 180, h = panel.ActualHeight > 0 ? panel.ActualHeight : 50;
            if (ActualWidth > 1) left = Math.Max(0, Math.Min(ActualWidth - w, left));
            if (ActualHeight > 1) top = Math.Max(0, Math.Min(ActualHeight - h, top));
            panel.HorizontalAlignment = HorizontalAlignment.Left; panel.VerticalAlignment = VerticalAlignment.Top;
            panel.Margin = new Thickness(left, top, 0, 0);
            if (save) SaveLayout();
        }
        void EndPanelMove() { if (movingPanel == null) return; movingPanel = null; Cursor = null; if (IsMouseCaptured) ReleaseMouseCapture(); SaveLayout(); }
        // Called from the mouse handlers. Returns true when the event was a drag of something.
        bool DragDown(Point at, bool left) {
            dragPersonCandidate = null; dragObjectCandidate = null;
            if (!left) return false;
            dragPersonCandidate = HitPerson(at);
            if (dragPersonCandidate == null) dragObjectCandidate = HitObject(at);
            return false;
        }
        bool DragMove(Point at) {
            if (movingPanel != null) { PlacePanel(movingPanel, at.X - panelGrab.X, at.Y - panelGrab.Y, false); return true; }
            if (carried != null) { MoveCarried(at); return true; }
            if (draggedObject != null) { MoveDraggedObject(at); return true; }
            if (!pressed || panning || (at - downPoint).Length < 4) return false;
            if (dragPersonCandidate != null) { following = following == dragPersonCandidate ? null : following; StartCarry(dragPersonCandidate); dragging = true; MoveCarried(at); return true; }
            if (dragObjectCandidate != null) { StartObjectDrag(dragObjectCandidate, downPoint); dragging = true; MoveDraggedObject(at); return true; }
            return false;
        }
        bool DragUp() {
            if (movingPanel != null) { EndPanelMove(); return true; }
            if (carried != null) { DropCarried(); return true; }
            if (draggedObject != null) { DropObject(); return true; }
            return false;
        }

        // ---------- self-check for dragging (part of --scene-test) ----------
        static void CheckDragging(OfficeScene scene) {
            if (scene.objects.Count < 40) throw new Exception("Too few movable pieces of furniture: " + scene.objects.Count);
            // Carry an agent across the office and put them down; they stay, then walk back.
            var p = scene.people.First(x => x.Active && !x.Staff && x.Status == "running");
            var home = p.Target;
            scene.StartCarry(p); scene.carried.X = 5; scene.carried.Z = 6; scene.Step(.1);
            if (p.CurrentPose != "carried" || p.Lift < .3) throw new Exception("A picked-up person is not lifted.");
            scene.DropCarried();
            if (!p.Held || Math.Abs(p.X - 5) > .01 || p.Target == home) throw new Exception("A person was not put down where they were dropped.");
            scene.Update(scene.lastTasks); scene.Step(.1);
            if (p.Target == home || p.Path.Count > 0) throw new Exception("A put-down person left before their pause ended.");
            for (int i = 0; i < 600 && p.Held; i++) scene.Step(1 / 30.0);
            for (int i = 0; i < 2400 && (p.Target != home || p.Path.Count > 0); i++) scene.Step(1 / 30.0);
            if (p.Target != home || Math.Abs(p.X - home.X) > .01) throw new Exception("A put-down person did not walk back to their work.");
            // Move the desk this agent works at: the seat and the agent move with it, and the layout is saved and reloaded.
            var desk = scene.objects.First(o => o.Spots.Contains(p.Workstation));
            double seatX = p.Workstation.X, personX = p.X;
            scene.MoveObject(desk, .6, 0);
            if (Math.Abs(p.Workstation.X - seatX - .6) > .001 || Math.Abs(p.X - personX - .6) > .001) throw new Exception("Moving a desk did not move the agent's seat with it.");
            var file = Path.Combine(Path.GetTempPath(), "office-layout-test-" + Guid.NewGuid().ToString("N") + ".json");
            try {
                scene.LayoutFile = file; scene.SaveLayout();
                var fresh = new OfficeScene(); fresh.LayoutFile = file;
                var copy = fresh.objects.First(o => o.Id == desk.Id);
                if (Math.Abs(copy.Dx - .6) > .001) throw new Exception("The saved furniture layout did not load.");
                scene.ResetLayout();
                if (Math.Abs(desk.Dx) > .001 || Math.Abs(p.Workstation.X - seatX) > .001) throw new Exception("Reset layout did not put the furniture back.");
                scene.PlacePanel(scene.cameraPin, 40, 30, true);
                var again = new OfficeScene(); again.LayoutFile = file;
                if (again.cameraPin.HorizontalAlignment != HorizontalAlignment.Left || Math.Abs(again.cameraPin.Margin.Left - 40) > .01) throw new Exception("The moved Camera pin position was not saved.");
                scene.LayoutFile = null; scene.ResetLayout();
            } finally { try { File.Delete(file); File.Delete(file + ".tmp"); } catch { } }
        }
    }
}
