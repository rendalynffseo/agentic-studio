using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace AgenticStudio {
    public class OperationsScene : Grid {
        readonly Viewport3D viewport = new Viewport3D();
        readonly Canvas labels = new Canvas();
        readonly Model3DGroup world = new Model3DGroup();
        Model3DGroup meshTarget;
        readonly Dictionary<string, Button> stations = new Dictionary<string, Button>();
        readonly Dictionary<string, Point3D> positions = new Dictionary<string, Point3D>();
        readonly OrthographicCamera camera = new OrthographicCamera(new Point3D(19,24,30), new Vector3D(-19,-23,-28), new Vector3D(0,1,0), 25);
        readonly List<AgentActor> actors = new List<AgentActor>();
        readonly List<AgentActor> villagers = new List<AgentActor>();
        static readonly Point[] VillageLoop = { new Point(-9.2,2.8), new Point(9.2,2.8),
            new Point(9.2,9.6), new Point(-9.2,9.6) };
        readonly DispatcherTimer animation = new DispatcherTimer(DispatcherPriority.Background);
        readonly Stopwatch clock = new Stopwatch();
        readonly Dictionary<string,string> agentStates = new Dictionary<string,string>();
        AxisAngleRotation3D crystalRotation;
        Point lastPointer;
        Vector3D pan;
        double yaw=34, pitch=38, zoom=1, previousFrame,sceneTime;
        bool dragging, panning;
        public bool MotionEnabled {get;private set;}
        public bool MoveMode {get;private set;}
        public double ZoomPercent {get{return zoom*100;}}
        public string ViewDescription {get{return String.Format("VIEW {0:0}%  /  ORBIT {1:0}°  /  TILT {2:0}°  /  PAN {5:0.0}  /  MOTION {3}  /  DRAG {4}",zoom*100,(yaw%360+360)%360,pitch,MotionEnabled?"ON":"OFF",MoveMode?"MOVE":"ROTATE",pan.Length);}}
        public event Action ViewChanged;
        public event Action<string> StationSelected;
        sealed class AgentActor {
            public string Station,Agent,State="pending";
            public readonly ScaleTransform3D VisibilityScale=new ScaleTransform3D(1.2,1.2,1.2);
            public double HomeX,HomeZ,WorkX,WorkZ,BaseY,X,Z,Phase,Heading;
            public TranslateTransform3D Position=new TranslateTransform3D(),Bob=new TranslateTransform3D();
            public AxisAngleRotation3D Facing=new AxisAngleRotation3D(new Vector3D(0,1,0),0),Head=new AxisAngleRotation3D(new Vector3D(0,1,0),0),LeftArm=new AxisAngleRotation3D(new Vector3D(1,0,0),0),RightArm=new AxisAngleRotation3D(new Vector3D(1,0,0),0),LeftLeg=new AxisAngleRotation3D(new Vector3D(1,0,0),0),RightLeg=new AxisAngleRotation3D(new Vector3D(1,0,0),0);
            public SolidColorBrush Indicator=new SolidColorBrush();
            public List<TranslateTransform3D> Packets=new List<TranslateTransform3D>();
            public List<ScaleTransform3D> PacketScales=new List<ScaleTransform3D>();
        }
        static readonly Color Ivory = C("#efd299"), White = C("#fff1bf"), Steel = C("#8b5340"), Dark = C("#594335"), Gold = C("#f9cd72"), Mint = C("#9fdaad");
        public OperationsScene() {
            Focusable=true;FocusVisualStyle=null;IsManipulationEnabled=true;MotionEnabled=true;
            System.Windows.Automation.AutomationProperties.SetAutomationId(this,"OperationsScene");
            System.Windows.Automation.AutomationProperties.SetName(this,"Interactive 3D operations room");
            ClipToBounds = true;
            Background = new RadialGradientBrush(C("#a3b578"), C("#526346"));
            viewport.Camera = camera;
            world.Children.Add(new AmbientLight(C("#98937c")));
            world.Children.Add(new DirectionalLight(C("#ffedcf"), new Vector3D(-3,-6,-4)));
            world.Children.Add(new DirectionalLight(C("#8b856f"), new Vector3D(3,-2,1)));
            var visual = new ModelVisual3D(); visual.Content = world; viewport.Children.Add(visual);
            Children.Add(viewport); Children.Add(labels);
            Terrain();
            Corridor(-6,0,0,0); Corridor(0,-6,0,0); Corridor(6,0,0,0); Corridor(4.5,6.2,0,0); Corridor(-4.5,6.2,0,0);
            BuildVillage();
            Room(-6,0,0); Room(0,-6,1); Room(6,0,2); Room(4.5,6.2,3); Room(-4.5,6.2,4);
            Hub();
            Robots("dock",-6,1.35,-6.95,-.55,0);
            Robots("planning",1.5,1.2,1.15,1.25,.55);
            Robots("research",1.25,-5.3,.8,-6.55,0);
            Robots("review",7.45,.85,6.8,-.55,0);
            Robots("work",4.15,7.75,4.2,7.4,0);
            Robots("complete",-4.7,7.7,-4.5,7.55,0);
            WalkVillage(0);
            AddLabel("dock", "01", "Intake", new Point3D(-6,1.2,1.4));
            AddLabel("planning", "02", "Planning", new Point3D(0,4.5,0));
            AddLabel("research", "03", "Research", new Point3D(0,1.5,-6));
            AddLabel("review", "04", "Review", new Point3D(6,1.1,1.4));
            AddLabel("work", "05", "Production", new Point3D(4.5,3,6.2));
            AddLabel("complete", "06", "Release", new Point3D(-4.5,.9,7.7));
            SizeChanged += delegate { UpdateCamera(); };
            Loaded += delegate {UpdateCamera();clock.Start();previousFrame=clock.Elapsed.TotalSeconds;animation.Start();};
            Unloaded += delegate {animation.Stop();clock.Stop();};
            animation.Interval=TimeSpan.FromMilliseconds(33);animation.Tick+=Animate;
            LostMouseCapture+=delegate{dragging=false;Cursor=Cursors.Arrow;};
            UpdateCamera();
        }
        static Color C(string hex) { return (Color)ColorConverter.ConvertFromString(hex); }
        Material Mat(Color color, bool glow) {
            var group = new MaterialGroup();
            group.Children.Add(new DiffuseMaterial(new SolidColorBrush(color)));
            group.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb(65,255,255,255)), 35));
            if(glow) group.Children.Add(new EmissiveMaterial(new SolidColorBrush(Color.FromArgb(160,color.R,color.G,color.B))));
            return group;
        }
        void Mesh(Point3D[] points, int[] indices, Color color, bool glow) {
            var mesh = new MeshGeometry3D(); foreach(var p in points) mesh.Positions.Add(p); foreach(var i in indices) mesh.TriangleIndices.Add(i);mesh.Freeze();
            var material = Mat(color, glow); var model = new GeometryModel3D(mesh, material); model.BackMaterial = material; (meshTarget??world).Children.Add(model);
        }
        void Box(double x,double y,double z,double w,double h,double d,Color color) { Box(x,y,z,w,h,d,color,0,false); }
        void Box(double x,double y,double z,double w,double h,double d,Color color,double angle,bool glow) {
            Point3D[] points = new Point3D[8]; double a=angle*Math.PI/180; int i=0;
            for(int yy=0;yy<2;yy++) for(int zz=0;zz<2;zz++) for(int xx=0;xx<2;xx++) {
                double px=(xx-.5)*w, pz=(zz-.5)*d;
                points[i++]=new Point3D(x+px*Math.Cos(a)+pz*Math.Sin(a),y+(yy-.5)*h,z-px*Math.Sin(a)+pz*Math.Cos(a));
            }
            Mesh(points,new[]{0,2,3,0,3,1,4,5,7,4,7,6,0,1,5,0,5,4,2,6,7,2,7,3,0,4,6,0,6,2,1,3,7,1,7,5},color,glow);
        }
        void Cylinder(double x,double y,double z,double radius,double h,int segments,Color color) {Cylinder(x,y,z,radius,h,segments,color,false);}
        void Cylinder(double x,double y,double z,double radius,double h,int segments,Color color,bool glow) {
            var ps=new List<Point3D>(); var ix=new List<int>();
            ps.Add(new Point3D(x,y-h/2,z));ps.Add(new Point3D(x,y+h/2,z));
            for(int i=0;i<segments;i++) {double a=i*Math.PI*2/segments;ps.Add(new Point3D(x+radius*Math.Cos(a),y-h/2,z+radius*Math.Sin(a)));ps.Add(new Point3D(x+radius*Math.Cos(a),y+h/2,z+radius*Math.Sin(a)));}
            for(int i=0;i<segments;i++){int p=2+i*2,n=2+(i+1)%segments*2;ix.AddRange(new[]{0,n,p,1,p+1,n+1,p,n,n+1,p,n+1,p+1});}
            Mesh(ps.ToArray(),ix.ToArray(),color,glow);
        }
        void Bar(double x1,double z1,double x2,double z2,double y,double w,double h,Color color) {
            double dx=x2-x1,dz=z2-z1; Box((x1+x2)/2,y,(z1+z2)/2,Math.Sqrt(dx*dx+dz*dz),h,w,color,-Math.Atan2(dz,dx)*180/Math.PI,false);
        }
        void Terrain() {
            const int size = 512;
            var pixels = new byte[size * size * 4];
            var random = new Random(73);
            for (int row = 0; row < size; row++) {
                for (int col = 0; col < size; col++) {
                    double x = col / (double)size * 28 - 14;
                    double z = row / (double)size * 28 - 14;
                    double edge = Math.Sin(x * 1.1 + z) * .20 + Math.Cos(z * 1.7) * .13;
                    bool meadow = (x + 5) * (x + 5) / 27 + (z - 3) * (z - 3) / 32 + edge < 1 ||
                                  (x - 6) * (x - 6) / 31 + (z + 3) * (z + 3) / 34 + edge < 1;
                    int grain = random.Next(-17, 18) + (int)(Math.Sin(x * 3 + z * 2) * 5);
                    int index = (row * size + col) * 4;
                    pixels[index] = (byte)((meadow ? 62 : 94) + grain);
                    pixels[index + 1] = (byte)((meadow ? 126 : 171) + grain);
                    pixels[index + 2] = (byte)((meadow ? 103 : 207) + grain);
                    pixels[index + 3] = 255;
                }
            }
            var image = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4);
            image.Freeze();
            var brush = new ImageBrush(image);
            brush.Freeze();
            var surface = new MeshGeometry3D {
                Positions = new Point3DCollection(new[] { new Point3D(-14,-.06,-14), new Point3D(14,-.06,-14),
                    new Point3D(14,-.06,14), new Point3D(-14,-.06,14) }),
                TextureCoordinates = new PointCollection(new[] { new Point(0,0), new Point(1,0), new Point(1,1), new Point(0,1) }),
                TriangleIndices = new Int32Collection(new[] { 0,2,1,0,3,2 })
            };
            surface.Freeze();
            var floor = new GeometryModel3D(surface, new DiffuseMaterial(brush));
            floor.Freeze();
            world.Children.Add(floor);
            for (int i = 0; i < 34; i++) {
                double x = random.NextDouble() * 24 - 12, z = random.NextDouble() * 24 - 12;
                if (Math.Abs(x) + Math.Abs(z) < 3) continue;
                var color = i % 3 == 0 ? C("#dac4f1") : C("#fff0b1");
                Box(x,.045,z,.12,.08,.10,color,25,false);
                Box(x+.12,.03,z+.09,.11,.055,.09,color,50,false);
            }
        }
        void Corridor(double x1,double z1,double x2,double z2,double width=1.2) {
            Bar(x1,z1,x2,z2,-.006,width,.055,C("#d6b57a"));
            double dx=x2-x1,dz=z2-z1;
            for(int i=1;i<8;i++){
                double t=i/8.0;
                Box(x1+dx*t,.027,z1+dz*t,.32,.05,.29,i%2==0?Ivory:C("#c39c6e"),i*33,false);
            }
        }
        void BuildVillage() {
            for (int i=0;i<VillageLoop.Length;i++) {
                var start=VillageLoop[i];var end=VillageLoop[(i+1)%VillageLoop.Length];
                Corridor(start.X,start.Y,end.X,end.Y,1.85);
                Cylinder(start.X,.015,start.Y,.91,.028,12,C("#d6b57a"));
            }
            Cottage(-7.5,-6.1,C("#a65f49"));
            Cottage(6.8,-6.7,C("#617d82"));
            Cottage(-11.5,6.6,C("#90714e"));
            Cottage(11.5,5.9,C("#8b5b67"));
            for (int i=0;i<4;i++) {
                var corner=VillageLoop[i];
                double outer=corner.X+Math.Sign(corner.X)*1.15;
                Box(outer,.58,corner.Y,.12,1.16,.12,Steel);
                Box(outer,1.16,corner.Y,.24,.25,.24,Gold,0,true);
                Box(outer,1.32,corner.Y,.31,.09,.31,Dark);
                Robot("", "", corner.X, corner.Y, 0, 0, .025, resident:true);
            }
        }
        void Cottage(double x,double z,Color roof) {
            Box(x,.09,z,2.78,.18,1.98,C("#a89576"));
            Box(x,.86,z,2.56,1.48,1.76,Ivory);
            foreach (double offset in new[]{-1.21,1.21}) {
                Box(x+offset,.9,z+.89,.13,1.47,.08,Steel);
                Box(x+offset,.9,z-.89,.13,1.47,.08,Steel);
            }
            Box(x,1.47,z+.88,2.62,.14,.09,Steel);
            Box(x,.63,z+.9,.54,1.0,.11,Dark);
            foreach (double offset in new[]{-.83,.83}) {
                Box(x+offset,.98,z+.91,.42,.46,.09,Steel);
                Box(x+offset,.98,z+.975,.30,.34,.05,Gold);
                Box(x+offset,.98,z+1.008,.30,.045,.02,Steel);
            }
            var corners=new[]{
                new Point3D(x-1.48,1.50,z-1.08),new Point3D(x+1.48,1.50,z-1.08),
                new Point3D(x,2.50,z-1.08),new Point3D(x-1.48,1.50,z+1.08),
                new Point3D(x+1.48,1.50,z+1.08),new Point3D(x,2.50,z+1.08)
            };
            Mesh(corners,new[]{0,2,1,3,4,5,0,3,5,0,5,2,2,5,4,2,4,1},roof,false);
            Box(x+.64,2.03,z-.42,.34,1.05,.36,Steel);
            Box(x+.64,2.58,z-.42,.44,.13,.46,Dark);
            Plant(x+1.44,z+1.05);
        }
        void Room(double x,double z,int type) {
            var awnings = new[] { C("#b75d58"), C("#668492"), C("#837295"), C("#b68045"), C("#688361") };
            Cylinder(x,-.015,z,2.7,.13,18,C("#aa895d"));
            Cylinder(x,.051,z,2.58,.06,18,C("#d9bd83"));
            double back=z-1.65;
            Box(x,.64,back,2.8,1.14,.84,Ivory);
            for(int side=-1;side<=1;side+=2){
                Box(x+side*1.32,.74,back,.14,1.42,.9,Steel);
                Box(x+side*.75,.69,back+.43,.41,.42,.045,Dark);
                Box(x+side*.75,.69,back+.46,.31,.31,.035,Gold);
            }
            for(int i=0;i<7;i++)
                Box(x-1.26+i*.42,1.32-i%2*.01,back+.1,.43,.16,1.34,i%2==0?awnings[type]:White);
            Box(x,1.42,back-.2,2.95,.13,.55,awnings[type]);
            Counter(x-.9,z-.45,awnings[type]); Counter(x+.84,z-.48,awnings[type]);
            Plant(x+2.04,z-.58); Plant(x-2.1,z+.65);
            Cylinder(x+.95,.28,z+1.18,.28,.48,8,Steel);
            Cylinder(x+.95,.48,z+1.18,.285,.07,8,Dark);
            if(type==1 || type==4) Counter(x-.75,z+.68,awnings[type]);
        }
        void Counter(double x,double z,Color accent) {
            Box(x,.48,z,1.22,.70,.69,Steel);
            Box(x,.86,z,1.35,.13,.78,Ivory);
            Box(x,.63,z+.355,1.04,.21,.028,accent);
            for(int i=0;i<3;i++)
                Box(x-.37+i*.30,.968+i*.03,z-.08,.22,.10+i*.06,.27,i%2==0?accent:Dark,12*i,false);
        }
        void Plant(double x,double z) {
            Cylinder(x,.19,z,.22,.28,8,Steel);
            Cylinder(x,.34,z,.26,.095,8,C("#ba7860"));
            for(int i=0;i<5;i++){
                double a=i*2.4;
                Cylinder(x+Math.Cos(a)*.17,.55+i%2*.09,z+Math.Sin(a)*.17,.15,.45,6,i%2==0?C("#6e9851"):C("#507344"));
            }
        }
        void Part(Model3DGroup parent,Transform3D transform,Action geometry) {
            var previous=meshTarget;var group=new Model3DGroup{Transform=transform};parent.Children.Add(group);meshTarget=group;geometry();meshTarget=previous;
        }
        void Robots(string station,double x,double z,double workX,double workZ,double baseY){
            var profiles=Data.Rows(Data.Read(Path.Combine(Data.Root,"config","agent-team.json")),"agents").Where(a=>Data.Get(a,"station")==station).ToList();
            for(int i=0;i<profiles.Count;i++){double offset=(i-(profiles.Count-1)/2.0)*.72;Robot(Data.Get(profiles[i],"agent"),station,x+offset,z+(i%2==0?-.18:.18),workX,workZ,baseY);}
        }
        void Robot(string assigned,string station,double x,double z,double workX,double workZ,double baseY,bool resident=false) {
            var roster=resident?villagers:actors;
            int index=roster.Count;
            var actor=new AgentActor{Agent=assigned,Station=station,HomeX=x,HomeZ=z,WorkX=workX,WorkZ=workZ,BaseY=baseY,X=x,Z=z,Phase=index*1.37};roster.Add(actor);
            var root=new Model3DGroup();var transform=new Transform3DGroup();transform.Children.Add(actor.VisibilityScale);transform.Children.Add(new RotateTransform3D(actor.Facing));transform.Children.Add(actor.Position);root.Transform=transform;world.Children.Add(root);
            var body=new Model3DGroup{Transform=actor.Bob};root.Children.Add(body);var previous=meshTarget;meshTarget=body;
            Color[] cloaks={C("#a45254"),C("#4e7571"),C("#655579"),C("#ad7548"),C("#577694"),C("#79664c")};
            var cloak=cloaks[index%cloaks.Length];
            var skin=C("#f3bd8e");var hair=index%2==1?C("#725047"):C("#473742");
            Cylinder(0,.69,0,.30,.53,8,cloak);
            Box(0,.57,.24,.44,.09,.06,Dark);Box(0,.57,.275,.115,.105,.035,Gold);
            Part(body,new RotateTransform3D(actor.Head,new Point3D(0,1.04,0)),delegate{
                Cylinder(0,1.15,0,.32,.43,10,hair);
                Box(0,1.12,.232,.455,.29,.15,skin);
                Box(-.17,1.27,.275,.18,.13,.09,hair,14,false);
                Box(.14,1.30,.28,.21,.12,.09,hair,-13,false);
                foreach(double eye in new[]{-.106,.106})Box(eye,1.11,.31,.049,.074,.014,Dark);
                Cylinder(0,1.39,0,.31,.10,10,cloak);
                Cylinder(0,1.49,0,.214,.17,8,cloak);
                Box(.06,1.445,.236,.09,.075,.03,Gold);
                if(resident)return;
                Box(0,1.64,0,.14,.09,.035,Mint);
                var model=(GeometryModel3D)meshTarget.Children[meshTarget.Children.Count-1];
                var material=new EmissiveMaterial(actor.Indicator);model.Material=material;model.BackMaterial=material;
            });
            Part(body,new RotateTransform3D(actor.LeftArm,new Point3D(-.32,.87,0)),delegate{Box(-.32,.71,0,.15,.34,.16,cloak);Box(-.32,.48,.01,.14,.14,.16,skin);});
            Part(body,new RotateTransform3D(actor.RightArm,new Point3D(.32,.87,0)),delegate{Box(.32,.71,0,.15,.34,.16,cloak);Box(.32,.48,.01,.14,.14,.16,skin);});
            Part(root,new RotateTransform3D(actor.LeftLeg,new Point3D(-.13,.47,0)),delegate{Box(-.13,.28,0,.17,.31,.19,Dark);Box(-.13,.095,.05,.23,.14,.29,Steel);});
            Part(root,new RotateTransform3D(actor.RightLeg,new Point3D(.13,.47,0)),delegate{Box(.13,.28,0,.17,.31,.19,Dark);Box(.13,.095,.05,.23,.14,.29,Steel);});
            meshTarget=previous;actor.Position.OffsetX=x;actor.Position.OffsetZ=z;actor.Position.OffsetY=baseY;
            if(resident)return;
            for(int i=0;i<3;i++){
                var scale=new ScaleTransform3D(0,0,0);var packet=new TranslateTransform3D();var packetTransform=new Transform3DGroup();packetTransform.Children.Add(scale);packetTransform.Children.Add(packet);Part(world,packetTransform,delegate{Box(0,0,0,.11,.11,.11,Mint,0,true);});actor.Packets.Add(packet);actor.PacketScales.Add(scale);
            }
        }
        void Hub() {
            Cylinder(0,.12,0,2.31,.25,14,Steel);
            Cylinder(0,.37,0,2.05,.27,14,Ivory);
            Cylinder(0,.52,0,1.57,.09,18,C("#a6946c"));
            Cylinder(0,.58,0,1.43,.06,18,C("#698e86"));
            for(int i=0;i<5;i++){
                double a=i*Math.PI*2/5;
                double x=1.94*Math.Cos(a),z=1.94*Math.Sin(a);
                Cylinder(x,.55,z,.16,1.0,8,Steel);
                Cylinder(x,1.05,z,.21,.15,8,Gold);
                Box(x,1.19,z,.15,.20,.15,White,20,true);
            }
            double y=2.15;
            var crystal=new MeshGeometry3D();
            crystal.Positions=new Point3DCollection(new[]{new Point3D(0,y+1.15,0),new Point3D(-.72,y,0),new Point3D(0,y,-.72),new Point3D(.72,y,0),new Point3D(0,y,.72),new Point3D(0,y-.95,0)});
            crystal.TriangleIndices=new Int32Collection(new[]{0,1,2,0,2,3,0,3,4,0,4,1,5,2,1,5,3,2,5,4,3,5,1,4});
            var material=Mat(Gold,true);var model=new GeometryModel3D(crystal,material);model.BackMaterial=material;
            crystalRotation=new AxisAngleRotation3D(new Vector3D(0,1,0),0);model.Transform=new RotateTransform3D(crystalRotation);world.Children.Add(model);
        }
        void AddLabel(string id,string number,string title,Point3D position) {
            var text=new StackPanel();text.Children.Add(new TextBlock{Text=number+"   "+title,Foreground=new SolidColorBrush(C("#ddd9ca")),FontSize=11,FontWeight=FontWeights.SemiBold});text.Children.Add(new TextBlock{Text="0 tasks",Foreground=new SolidColorBrush(C("#e5d3b1")),FontSize=9,Margin=new Thickness(20,4,0,0)});
            var b=new Button{Content=text,Background=new SolidColorBrush(C("#40303a")),Foreground=Brushes.White,BorderBrush=new SolidColorBrush(C("#b28a61")),BorderThickness=new Thickness(1),Padding=new Thickness(11,8,13,8),Cursor=System.Windows.Input.Cursors.Hand,Tag=id};
            b.Click+=delegate {if(StationSelected!=null)StationSelected(id);};stations[id]=b;positions[id]=position;labels.Children.Add(b);
        }
        public void UpdateCounts(Dictionary<string,int> counts,string selected) {
            foreach(var pair in stations){var content=(StackPanel)pair.Value.Content;var subtitle=(TextBlock)content.Children[1];string status=agentStates.ContainsKey(pair.Key)?agentStates[pair.Key]:"pending";subtitle.Text=(counts.ContainsKey(pair.Key)?counts[pair.Key]:0)+" left · "+(status=="running"?"Working":status=="failed"?"Needs input":status=="done"?"Complete":"Standby");subtitle.Foreground=new SolidColorBrush(status=="running"?Mint:status=="failed"?Gold:C("#e5d3b1"));pair.Value.BorderBrush=new SolidColorBrush(C(pair.Key==selected?"#c2a36c":status=="running"?"#71a99c":"#b28a61"));pair.Value.Background=new SolidColorBrush(C(pair.Key==selected?"#322b20":"#40303a"));}
        }
        public void UpdateAgentStates(Dictionary<string,string> states) {
            agentStates.Clear();foreach(var pair in states)agentStates[pair.Key]=pair.Value;
            foreach(var actor in actors){actor.State=states.ContainsKey(actor.Station)?states[actor.Station]:"pending";actor.Indicator.Color=actor.State=="failed"?Gold:actor.State=="done"?Color.FromRgb(137,187,143):Mint;if(actor.State!="running")foreach(var scale in actor.PacketScales){scale.ScaleX=0;scale.ScaleY=0;scale.ScaleZ=0;}}
        }
        public void UpdateRoleStates(Dictionary<string,string> states){
            foreach(var actor in actors){bool included=states.ContainsKey(actor.Agent);actor.VisibilityScale.ScaleX=actor.VisibilityScale.ScaleY=actor.VisibilityScale.ScaleZ=included?1.2:0;actor.State=included?states[actor.Agent]:"inactive";actor.Indicator.Color=actor.State=="failed"?Gold:actor.State=="done"?Color.FromRgb(137,187,143):Mint;if(actor.State!="running")foreach(var scale in actor.PacketScales){scale.ScaleX=scale.ScaleY=scale.ScaleZ=0;}}
        }
        void Animate(object sender,EventArgs args) {
            double time=clock.Elapsed.TotalSeconds,dt=Math.Min(.1,Math.Max(0,time-previousFrame));previousFrame=time;
            var window=Window.GetWindow(this);if(!MotionEnabled||!IsVisible||(window!=null&&window.WindowState==WindowState.Minimized))return;
            sceneTime+=dt;AnimateActors(sceneTime,dt);
        }
        void AnimateActors(double time,double dt) {
            if(crystalRotation!=null)crystalRotation.Angle=time*13%360;
            WalkVillage(time);
            foreach(var a in actors){
                if(a.State=="inactive")continue;
                double t=time+a.Phase;bool work=a.State=="running",blocked=a.State=="failed",done=a.State=="done";
                double targetX=work?a.WorkX:blocked||done?a.HomeX:a.HomeX+Math.Sin(t*.55)*.48;
                double targetZ=work?a.WorkZ:blocked||done?a.HomeZ:a.HomeZ+Math.Sin(t*.55)*Math.Cos(t*.55)*.46;
                double dx=targetX-a.X,dz=targetZ-a.Z,distance=Math.Sqrt(dx*dx+dz*dz);bool walking=distance>.035;
                double step=Math.Min(1,dt*(work?2.4:3));a.X+=dx*step;a.Z+=dz*step;
                double heading=walking?Math.Atan2(dx,dz)*180/Math.PI:work?180:blocked?15:Math.Sin(t*.5)*20;
                double turn=(heading-a.Heading+540)%360-180;a.Heading+=turn*Math.Min(1,dt*5);a.Facing.Angle=a.Heading;
                a.Position.OffsetX=a.X;a.Position.OffsetZ=a.Z;a.Position.OffsetY=a.BaseY;
                bool typing=work&&distance<.18;
                double gait=Math.Sin(t*8);a.LeftLeg.Angle=walking?gait*23:0;a.RightLeg.Angle=walking?-gait*23:0;
                a.Bob.OffsetY=walking?Math.Abs(Math.Sin(t*8))*.055:Math.Sin(t*2)*.018;
                a.LeftArm.Angle=typing?-62+Math.Sin(t*11)*13:walking?-gait*25:blocked?-18+Math.Sin(t)*8:Math.Sin(t*1.7)*7;
                a.RightArm.Angle=typing?-62+Math.Sin(t*11+Math.PI)*13:walking?gait*25:Math.Sin(t*1.7+1)*7;
                a.Head.Angle=typing?Math.Sin(t*1.6)*9:Math.Sin(t*.9)*28;
                bool blink=t%4.4<.12;a.Indicator.Color=blink?Color.FromRgb(40,60,58):blocked?Gold:done?Color.FromRgb(137,187,143):Mint;
                for(int i=0;i<a.Packets.Count;i++){
                    var scale=a.PacketScales[i];double visible=work?1:0;scale.ScaleX=visible;scale.ScaleY=visible;scale.ScaleZ=visible;
                    if(work){double f=(t*.22+i/3.0)%1;a.Packets[i].OffsetX=a.HomeX*f;a.Packets[i].OffsetZ=a.HomeZ*f;a.Packets[i].OffsetY=.52+Math.Sin(f*Math.PI)*.18;}
                }
            }
        }
        void WalkVillage(double time) {
            double length = 2 * ((VillageLoop[1]-VillageLoop[0]).Length + (VillageLoop[2]-VillageLoop[1]).Length);
            for (int i=0;i<villagers.Count;i++) {
                var villager=villagers[i];
                double distance=(time*1.25+i*length/villagers.Count)%length;
                for (int j=0;j<VillageLoop.Length;j++) {
                    var start=VillageLoop[j];
                    var direction=VillageLoop[(j+1)%VillageLoop.Length]-start;
                    double segment=direction.Length;
                    if (distance>=segment) { distance-=segment;continue; }
                    var position=start+direction*(distance/segment);
                    villager.Position.OffsetX=position.X;
                    villager.Position.OffsetZ=position.Y;
                    villager.Facing.Angle=Math.Atan2(direction.X,direction.Y)*180/Math.PI;
                    break;
                }
                double gait=Math.Sin(time*8+villager.Phase);
                villager.LeftLeg.Angle=gait*24;villager.RightLeg.Angle=-gait*24;
                villager.LeftArm.Angle=-gait*19;villager.RightArm.Angle=gait*19;
                villager.Bob.OffsetY=Math.Abs(gait)*.05;
            }
        }
        public void SetZoom(double value){zoom=Math.Max(.55,Math.Min(1.9,value));UpdateCamera();}
        public void Rotate(double horizontal,double vertical){yaw=(yaw+horizontal)%360;pitch=Math.Max(20,Math.Min(72,pitch+vertical));UpdateCamera();}
        public void Move(double horizontal,double vertical){
            var f=camera.LookDirection;f.Normalize();var r=Vector3D.CrossProduct(f,camera.UpDirection);r.Normalize();var u=Vector3D.CrossProduct(r,f);u.Normalize();double scale=camera.Width/Math.Max(1,ActualWidth);pan+=(-r*horizontal+u*vertical)*scale;
            if(pan.Length>15){pan.Normalize();pan*=15;}UpdateCamera();
        }
        public void ResetView(){yaw=34;pitch=38;zoom=1;pan=new Vector3D();UpdateCamera();}
        public void ToggleMotion(){MotionEnabled=!MotionEnabled;if(ViewChanged!=null)ViewChanged();}
        public void SetMoveMode(bool value){MoveMode=value;if(ViewChanged!=null)ViewChanged();}
        void UpdateCamera(){
            double y=yaw*Math.PI/180,p=pitch*Math.PI/180;var target=new Point3D(0,1,1.5)+pan;
            camera.Position=target+new Vector3D(42*Math.Sin(y)*Math.Cos(p),42*Math.Sin(p),42*Math.Cos(y)*Math.Cos(p));camera.LookDirection=target-camera.Position;
            double width=Math.Max(25,17*ActualWidth/Math.Max(1,ActualHeight));camera.Width=width/zoom;PositionLabels();if(ViewChanged!=null)ViewChanged();
        }
        bool IsButton(object source){var item=source as DependencyObject;while(item!=null){if(item is ButtonBase)return true;if(!(item is Visual)&&!(item is Visual3D))return false;item=VisualTreeHelper.GetParent(item);}return false;}
        protected override void OnMouseDown(MouseButtonEventArgs e){
            base.OnMouseDown(e);if(IsButton(e.OriginalSource))return;
            if(e.ChangedButton==MouseButton.Left&&e.ClickCount==2){ResetView();e.Handled=true;return;}
            if(e.ChangedButton!=MouseButton.Left&&e.ChangedButton!=MouseButton.Right&&e.ChangedButton!=MouseButton.Middle)return;
            Focus();dragging=true;panning=MoveMode||e.ChangedButton!=MouseButton.Left||(Keyboard.Modifiers&ModifierKeys.Shift)!=0;lastPointer=e.GetPosition(this);CaptureMouse();Cursor=panning?Cursors.SizeAll:Cursors.Hand;e.Handled=true;
        }
        protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);if(!dragging)return;var point=e.GetPosition(this);var delta=point-lastPointer;lastPointer=point;if(panning)Move(delta.X,delta.Y);else Rotate(delta.X*.38,delta.Y*.24);e.Handled=true;}
        protected override void OnMouseUp(MouseButtonEventArgs e){base.OnMouseUp(e);if(!dragging)return;dragging=false;ReleaseMouseCapture();Cursor=Cursors.Arrow;e.Handled=true;}
        protected override void OnMouseWheel(MouseWheelEventArgs e){base.OnMouseWheel(e);Focus();SetZoom(zoom*Math.Pow(1.12,e.Delta/120.0));e.Handled=true;}
        protected override void OnKeyDown(KeyEventArgs e){
            base.OnKeyDown(e);bool shift=(Keyboard.Modifiers&ModifierKeys.Shift)!=0;
            switch(e.Key){case Key.Left:if(shift)Move(35,0);else Rotate(-8,0);break;case Key.Right:if(shift)Move(-35,0);else Rotate(8,0);break;case Key.Up:if(shift)Move(0,35);else Rotate(0,-5);break;case Key.Down:if(shift)Move(0,-35);else Rotate(0,5);break;case Key.Add:case Key.OemPlus:SetZoom(zoom*1.12);break;case Key.Subtract:case Key.OemMinus:SetZoom(zoom/1.12);break;case Key.R:ResetView();break;case Key.Space:ToggleMotion();break;case Key.Escape:if(dragging){dragging=false;ReleaseMouseCapture();Cursor=Cursors.Arrow;}break;default:return;}e.Handled=true;
        }
        protected override void OnManipulationStarting(ManipulationStartingEventArgs e){base.OnManipulationStarting(e);e.ManipulationContainer=this;e.Mode=ManipulationModes.Translate|ManipulationModes.Scale|ManipulationModes.Rotate;e.Handled=true;}
        protected override void OnManipulationDelta(ManipulationDeltaEventArgs e){base.OnManipulationDelta(e);Move(e.DeltaManipulation.Translation.X,e.DeltaManipulation.Translation.Y);Rotate(e.DeltaManipulation.Rotation,0);SetZoom(zoom*e.DeltaManipulation.Scale.X);e.Handled=true;}
        public static string SelfCheck(){
            var scene=new OperationsScene();scene.Measure(new Size(1000,700));scene.Arrange(new Rect(0,0,1000,700));scene.ResetView();var initial=scene.camera.Position;double labelX=Canvas.GetLeft(scene.stations["dock"]);
            scene.Rotate(55,10);if((scene.camera.Position-initial).Length<1||Math.Abs(Canvas.GetLeft(scene.stations["dock"])-labelX)<1)throw new Exception("Orbit or projected station labels did not move.");
            var beforePan=scene.camera.Position;scene.Move(120,70);if((scene.camera.Position-beforePan).Length<1)throw new Exception("Camera pan did not move.");scene.SetZoom(100);if(Math.Abs(scene.ZoomPercent-190)>.001)throw new Exception("Upper zoom limit failed.");scene.SetZoom(.01);if(Math.Abs(scene.ZoomPercent-55)>.001)throw new Exception("Lower zoom limit failed.");scene.ResetView();if((scene.camera.Position-initial).Length>.001||scene.ZoomPercent!=100)throw new Exception("Reset did not restore the initial view.");
            scene.AnimateActors(1,.1);double actorX=scene.actors[0].X;scene.AnimateActors(2,.1);if(Math.Abs(actorX-scene.actors[0].X)<.001)throw new Exception("Idle robot did not move.");
            var resident=scene.villagers[0];
            double residentX=resident.Position.OffsetX;
            scene.WalkVillage(3);
            if(scene.villagers.Count!=4||Math.Abs(resident.Position.OffsetX-residentX)<1)
                throw new Exception("Village residents did not walk along the street.");
            for(int second=0;second<=45;second++){
                scene.WalkVillage(second);
                foreach(var walker in scene.villagers){
                    double x=walker.Position.OffsetX,z=walker.Position.OffsetZ;
                    bool onHorizontalStreet=Math.Abs(x)<=9.201&&(Math.Abs(z-2.8)<.001||Math.Abs(z-9.6)<.001);
                    bool onVerticalStreet=z>=2.799&&z<=9.601&&Math.Abs(Math.Abs(x)-9.2)<.001;
                    if(!onHorizontalStreet&&!onVerticalStreet)throw new Exception("A resident left the street.");
                }
            }
            scene.UpdateAgentStates(new Dictionary<string,string>{{"work","running"},{"dock","failed"}});
            for(int i=0;i<200;i++)scene.AnimateActors(3+i/30.0,1/30.0);
            var worker=scene.actors.Find(a=>a.Station=="work");if(Math.Abs(worker.X-worker.WorkX)>.02||Math.Abs(worker.Z-worker.WorkZ)>.02||worker.LeftArm.Angle>-40||worker.PacketScales[0].ScaleX!=1)throw new Exception("Running robot did not arrive, type, and send activity packets.");
            if(scene.actors.Find(a=>a.Station=="dock").Indicator.Color!=Gold)throw new Exception("Blocked status did not reach the robot indicator.");
            foreach(var actor in scene.actors)if(actor.Station!="work"&&actor.PacketScales[0].ScaleX!=0)throw new Exception("Idle station displayed work packets.");
            scene.UpdateAgentStates(new Dictionary<string,string>{{"work","done"}});if(worker.PacketScales[0].ScaleX!=0)throw new Exception("Work packets persisted after completion.");
            if(scene.actors.Count!=18||scene.actors.Select(a=>a.Agent).Distinct().Count()!=18)throw new Exception("Expected one robot per assigned role.");
            scene.UpdateRoleStates(new Dictionary<string,string>{{"blog-writing-agent","running"},{"affiliate-agent","pending"}});
            if(scene.actors.Count(a=>a.State=="running")!=1||scene.actors.Find(a=>a.Agent=="content-agent").VisibilityScale.ScaleX!=0||scene.actors.Find(a=>a.Agent=="affiliate-agent").State!="pending")throw new Exception("Role-specific motion or optional robot visibility failed.");
            scene.ToggleMotion();double angle=scene.crystalRotation.Angle;scene.Animate(null,EventArgs.Empty);if(scene.crystalRotation.Angle!=angle||scene.MotionEnabled)throw new Exception("Motion pause failed.");scene.ToggleMotion();if(!scene.MotionEnabled)throw new Exception("Motion resume failed.");
            return "PASS: four residents walking the village streets, 18 distinct role characters, per-role state and visibility, camera orbit and pan, station labels, zoom limits and reset, workflow animation, completion transitions, and motion pause and resume. No job files were changed.";
        }
        void PositionLabels() {
            double w=ActualWidth,h=ActualHeight;if(w<1||h<1)return;
            var f=camera.LookDirection;f.Normalize();var r=Vector3D.CrossProduct(f,camera.UpDirection);r.Normalize();var u=Vector3D.CrossProduct(r,f);u.Normalize();
            foreach(var pair in stations){var delta=positions[pair.Key]-camera.Position;double xx=w/2+Vector3D.DotProduct(delta,r)/camera.Width*w,yy=h/2-Vector3D.DotProduct(delta,u)/camera.Width*w;Canvas.SetLeft(pair.Value,xx-60);Canvas.SetTop(pair.Value,yy-9);}
        }
    }
}
