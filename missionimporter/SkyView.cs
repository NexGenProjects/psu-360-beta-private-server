using System;                              // Core CLR types (Action, Math, Environment, StringComparison)
using System.Collections.Generic;          // List<T>, Dictionary<K,V>, HashSet<T> for 3D triangle sorting and hit-testing
using System.Drawing;                      // GDI+ Graphics, Color, Font, PointF, Pen, and SolidBrush for 2D/3D canvas rendering
using System.Drawing.Drawing2D;            // SmoothingMode, DashStyle, LineCap, and AdjustableArrowCap for markers and gizmos
using System.Drawing.Text;                 // InstalledFontCollection check for emoji padlock glyph support
using System.Linq;                         // LINQ queries over block entities, doors, keys, fences, and route nodes
using System.Windows.Forms;                // WinForms Control base class, mouse/wheel/keyboard events, and zoom buttons

namespace MissionImporter
{
    /// <summary>
    /// The 2D sky view and interactive 3D orbit view: a block's map from above or in 3D perspective, its walking routes (LndRoute.rel),
    /// traced Route Shape, player spawn, enemy groups (with their wake and walk circles), boxes, doors, warps and NPCs.
    /// In 2D: left click places or selects/drags; right/middle drag pans; wheel zooms.
    /// In 3D View: right drag (or left drag on empty space) orbits; middle or Shift+drag pans; wheel zooms; WASD/QE moves.
    /// </summary>
    public sealed partial class SkyView : Control      // partial: ModelSpots.cs draws imported models (added 2026-12-22)
    {
        public MapData Map;
        public Mission Mission;
        public int BlockNumber = 1;          // 0 = a lobby (the counter and NPCs)
        public string LobbyPlace;
        /// <summary>The Lobby editor's lobby (a place id), or null in the Mission editor.</summary>
        public string LobbyEdit;
        public string Tool = "select";
        public bool ShowRoute = true;
        /// <summary>Floor collision layer (default true, matching PSU's floor-scanned in-game minimap).</summary>
        public bool ShowFloorCollision = true;
        /// <summary>Wall collision layer (default false; toggle on separately to inspect walls and barriers).</summary>
        public bool ShowWallCollision = false;
        /// <summary>Traced and filled concave shape from the map's route nodes (LndRoute.rel), completely separate from floor and wall collision.</summary>
        public bool ShowRouteShape = false;
        /// <summary>Interactive 3D perspective orbit view for inspecting LndRoute.rel, Route Shape, Floor/Wall Collision, and placed objects in 3D.</summary>
        public bool View3D = false;
        /// <summary>Snap the selected object's X and Z onto the exact center of any floor vertex or vertical line (leaves Y unchanged unless SnapHeight is ON).</summary>
        public bool Snapping = false;
        /// <summary>Allows Snapping to also change the selected object's Y coordinate to the snapped line's center height.</summary>
        public bool SnapHeight = false;
        /// <summary>Render each mission map's 3D door model variant in 3D View and exact rotated doorway footprint in 2D Sky View (ON by default).</summary>
        public bool ShowDoorModels = true;
        /// <summary>Render each mission map's 3D box/container model variant in 3D View and rotated container footprint in 2D Sky View (ON by default).</summary>
        public bool ShowBoxModels = true;
        /// <summary>Dedicated Orange Y-axis rotation mode for the selected object (rotation gizmo only shows and activates when Rotate Y is enabled).</summary>
        public bool RotateMode = false;
        /// <summary>Height Detection heat map (default false = PSU #7F9191 minimap; true = 0 green, -Y red, +Y blue).</summary>
        public bool HeightDetection = false;
        /// <summary>Global XYZ lock override: when true, no object can be moved by dragging.</summary>
        public bool LockAll = false;
        /// <summary>When true (or when the OS lacks emoji font support), draws plain "[Lock]" text badges instead of 🔒.</summary>
        public bool UseTextFallback = !emojiFontAvailable;
        public object Selected;
        public event Action<float, float, float> Placed;      // x, y, z on the floor
        public event Action<object> Picked;
        /// <summary>Fired right before SkyView mutates an object during drag, rotation, or snapping so MainForm can capture a 32-step Undo snapshot.</summary>
        public event Action BeforeEdit;
        public event Action Moving;
        public event Action Moved;
        /// <summary>Fired when an object is snapped onto a floor vertex or vertical line center.</summary>
        public event Action<string> Snapped;
        /// <summary>Fired when the user tries to drag an object whose XYZ coordinates are locked.</summary>
        public event Action<object> LockedAttempt;
        /// <summary>Fired as the cursor moves across the map (world X, floor Y or null, world Z).</summary>
        public event Action<float, float?, float> CursorMoved;
        /// <summary>A laser fence drawn with the Laser fence tool: post A (pressed) and post B (let go), each on the floor.</summary>
        public event Action<float, float, float, float, float, float> FenceDrawn;
        // XYZ coordinate text colors: X = Red, Y = Blue #00FFFF, Z = Green #4CFF00; Y-Axis Rotation = Orange (#FF8C00)
        static readonly Color CoordColorX = Color.Red;
        static readonly Color CoordColorY = Color.FromArgb(0x00, 0xFF, 0xFF);
        static readonly Color CoordColorZ = Color.FromArgb(0x4C, 0xFF, 0x00);
        static readonly Color RotationColor = Color.FromArgb(255, 140, 0);
        static readonly Color RotationHighlight = Color.FromArgb(255, 180, 50);
        static readonly bool emojiFontAvailable = HasEmojiFont();
        /// <summary>Checks whether an OS emoji font is installed so lock badges can render cleanly.</summary>
        static bool HasEmojiFont()
        {
            try
            {
                using (var fonts = new InstalledFontCollection())
                    return fonts.Families.Any(f => f.Name.Equals("Segoe UI Emoji", StringComparison.OrdinalIgnoreCase)
                        || f.Name.Equals("Apple Color Emoji", StringComparison.OrdinalIgnoreCase)
                        || f.Name.Equals("Noto Color Emoji", StringComparison.OrdinalIgnoreCase));
            }
            catch { return false; }
        }
        string LockBadge => !UseTextFallback && emojiFontAvailable ? "🔒 " : "[Lock] ";
        /// <summary>Returns true if the individual placed object, block spawn, counter, or fence is XYZ-locked.</summary>
        public static bool IsLocked(object o)
        {
            switch (o)
            {
                case Placed p: return p.Locked;
                case Block b: return b.SpawnLocked;
                case NewCounter c: return c.Locked;
                case FenceEnd fe: return fe.Fence != null && fe.Fence.Locked;
                default: return false;
            }
        }
        /// <summary>Returns true if the target item cannot be dragged due to its own lock or the global Lock All override.</summary>
        public bool IsItemLocked(object o) => LockAll || IsLocked(o);
        PointF? fenceFrom;       // world x, z where a Laser fence drag started
        Point fenceTo;
        float cx, cy, cz, zoom = 0.5f;
        float camYaw = -0.45f, camPitch = 0.66f, camDist = 900f;
        MapData fitted3DMap;
        Point last, dragStart, lastHoverPoint, mousePos;
        int lastHoverTick;
        bool panning, orbiting, rotating, rotHover, camMoved, dragging, dragMoved, lockedDrag, lockedWarned, undoCapturedForGesture;
        float? hoverX, hoverY, hoverZ;
        MapData.SnapLine? hoveredSnap, pendingClickSnap;
        object pendingSnapTarget;
        readonly Button zoomIn = new Button { Text = "+", Size = new Size(34, 34), Font = new Font("Segoe UI", 13f, FontStyle.Bold), TabStop = false, Cursor = Cursors.Hand };
        readonly Button zoomOut = new Button { Text = "-", Size = new Size(34, 34), Font = new Font("Segoe UI", 13f, FontStyle.Bold), TabStop = false, Cursor = Cursors.Hand };
        struct Cam3D { public float CamX, CamY, CamZ, Fx, Fy, Fz, Rx, Rz, Ux, Uy, Uz, Focal, HalfW, HalfH; }
        struct DrawTri3D { public float Ax, Ay, Bx, By, Cx, Cy, Depth; public Color Fill, Stroke; }
        public SkyView()
        {
            DoubleBuffered = true;
            BackColor = Color.FromArgb(24, 24, 30);
            SetStyle(ControlStyles.Selectable, true);
            // 2026-11-21: + and - at the bottom right corner zoom in and out (round the middle of the view)
            foreach (var b in new[] { zoomIn, zoomOut })
            {
                b.BackColor = Color.FromArgb(55, 55, 68);
                b.ForeColor = Color.FromArgb(220, 220, 230);
                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderColor = Color.FromArgb(70, 70, 85);
                b.FlatAppearance.MouseOverBackColor = Color.FromArgb(70, 70, 90);
                b.UseVisualStyleBackColor = false;
                Controls.Add(b);
            }
            new ToolTip().SetToolTip(zoomIn, "Zoom in");
            new ToolTip().SetToolTip(zoomOut, "Zoom out");
            zoomIn.Click += (s, e) => ZoomBy(1.25f);
            zoomOut.Click += (s, e) => ZoomBy(1 / 1.25f);
            PlaceZoomButtons();
        }
        /// <summary>Switches between 2D top-down Sky View and interactive 3D orbit perspective View3D.</summary>
        public void SetView3D(bool on)
        {
            View3D = on;
            if (on && Map != null && fitted3DMap != Map) Init3DCamera(keepCenter: true);
            Invalidate();
        }
        /// <summary>Enables or disables vertex/edge line snapping and clears any transient snap preview state.</summary>
        public void SetSnapping(bool on)
        {
            Snapping = on;
            if (!on) { hoveredSnap = null; pendingClickSnap = null; pendingSnapTarget = null; }
            Invalidate();
        }
        /// <summary>Computes the active map's 3D bounding box from collision geometry or walking route nodes.</summary>
        void GetMapBounds(out float minX, out float maxX, out float minY, out float maxY, out float minZ, out float maxZ)
        {
            if (Map != null && Map.MinX != float.MaxValue)
            {
                minX = Map.MinX; maxX = Map.MaxX; minZ = Map.MinZ; maxZ = Map.MaxZ;
                minY = Map.MinY == float.MaxValue ? 0f : Map.MinY;
                maxY = Map.MaxY == float.MinValue ? minY : Map.MaxY;
                return;
            }
            if (Map != null && Map.Route.Count > 0)
            {
                minX = Map.Route.Min(r => r.X); maxX = Map.Route.Max(r => r.X);
                minY = Map.Route.Min(r => r.Y); maxY = Map.Route.Max(r => r.Y);
                minZ = Map.Route.Min(r => r.Z); maxZ = Map.Route.Max(r => r.Z);
                return;
            }
            minX = -200f; maxX = 200f; minY = 0f; maxY = 0f; minZ = -200f; maxZ = 200f;
        }
        /// <summary>Initializes the 3D orbit camera yaw, pitch, and distance to frame the loaded map.</summary>
        void Init3DCamera(bool keepCenter)
        {
            if (Map == null) return;
            GetMapBounds(out float minX, out float maxX, out float minY, out float maxY, out float minZ, out float maxZ);
            if (!keepCenter) { cx = (minX + maxX) * 0.5f; cz = (minZ + maxZ) * 0.5f; }
            cy = (minY + maxY) * 0.5f;
            float spanX = Math.Max(80f, maxX - minX), spanZ = Math.Max(80f, maxZ - minZ);
            float radius = (float)Math.Sqrt(spanX * spanX + spanZ * spanZ) * 0.5f;
            camYaw = -0.45f;
            camPitch = 0.66f;
            camDist = Math.Max(180f, radius * 1.65f);
            fitted3DMap = Map;
        }
        /// <summary>Zooms in or out by factor <paramref name="f"/> in either 2D Sky View or 3D orbit View.</summary>
        public void ZoomBy(float f)
        {
            if (View3D) camDist = Math.Max(40f, Math.Min(12000f, camDist / f));
            else zoom = Math.Max(0.02f, Math.Min(20f, zoom * f));
            Invalidate();
        }
        /// <summary>Positions the bottom-right + and - zoom buttons inside the viewport control.</summary>
        void PlaceZoomButtons()
        {
            zoomOut.Location = new Point(Width - zoomOut.Width - 10, Height - zoomOut.Height - 28);
            zoomIn.Location = new Point(zoomOut.Left, zoomOut.Top - zoomIn.Height - 4);
        }
        /// <summary>Centers and scales the camera so the entire active map fits inside the viewport.</summary>
        public void Fit()
        {
            if (Map == null || (Map.MinX == float.MaxValue && Map.Route.Count == 0)) return;
            GetMapBounds(out float minX, out float maxX, out float minY, out float maxY, out float minZ, out float maxZ);
            cx = (minX + maxX) * 0.5f; cy = (minY + maxY) * 0.5f; cz = (minZ + maxZ) * 0.5f;
            zoom = Math.Min(Width / Math.Max(1f, maxX - minX), Height / Math.Max(1f, maxZ - minZ)) * 0.92f;
            Init3DCamera(keepCenter: true);
            Invalidate();
        }
        /// <summary>Pans the camera center to the specified world XZ coordinates.</summary>
        public void CenterOn(float x, float z) { cx = x; cz = z; Invalidate(); }
        PointF Screen(float x, float z) => new PointF(Width / 2f + (x - cx) * zoom, Height / 2f + (z - cz) * zoom);
        (float X, float Z) World(Point p) => (cx + (p.X - Width / 2f) / zoom, cz + (p.Y - Height / 2f) / zoom);
        /// <summary>Constructs the current 3D perspective camera basis vectors (Forward, Right, Up) from yaw, pitch, and distance.</summary>
        Cam3D MakeCam3D()
        {
            float cosP = (float)Math.Cos(camPitch), sinP = (float)Math.Sin(camPitch);
            float sinY = (float)Math.Sin(camYaw), cosY = (float)Math.Cos(camYaw);
            return new Cam3D
            {
                CamX = cx + camDist * cosP * sinY,
                CamY = cy + camDist * sinP,
                CamZ = cz + camDist * cosP * cosY,
                Fx = -cosP * sinY,
                Fy = -sinP,
                Fz = -cosP * cosY,
                Rx = cosY,
                Rz = -sinY,
                Ux = -sinP * sinY,
                Uy = cosP,
                Uz = -sinP * cosY,
                Focal = Math.Max(120f, Math.Min(Width, Height) * 0.92f),
                HalfW = Width * 0.5f,
                HalfH = Height * 0.5f
            };
        }
        /// <summary>Projects a 3D world point onto 2D viewport pixel coordinates, returning false if behind the near clip plane.</summary>
        static bool Project3D(Cam3D c, float x, float y, float z, out PointF pt, out float depth)
        {
            float dx = x - c.CamX, dy = y - c.CamY, dz = z - c.CamZ;
            float vz = dx * c.Fx + dy * c.Fy + dz * c.Fz;
            if (vz <= 4f) { pt = PointF.Empty; depth = 0f; return false; }
            float vx = dx * c.Rx + dz * c.Rz;
            float vy = dx * c.Ux + dy * c.Uy + dz * c.Uz;
            float inv = c.Focal / vz;
            pt = new PointF(c.HalfW + vx * inv, c.HalfH - vy * inv);
            depth = vz;
            return true;
        }
        /// <summary>Intersects a 3D mouse ray with a horizontal ground plane at height <paramref name="planeY"/>.</summary>
        static bool RayPlane3D(Cam3D c, Point p, float planeY, out float wx, out float wz)
        {
            float nx = (p.X - c.HalfW) / c.Focal;
            float ny = -(p.Y - c.HalfH) / c.Focal;
            float dirX = c.Fx + nx * c.Rx + ny * c.Ux;
            float dirY = c.Fy + ny * c.Uy;
            float dirZ = c.Fz + nx * c.Rz + ny * c.Uz;
            if (Math.Abs(dirY) < 1e-5f) { wx = wz = 0f; return false; }
            float t = (planeY - c.CamY) / dirY;
            if (t <= 1f) { wx = wz = 0f; return false; }
            wx = c.CamX + t * dirX;
            wz = c.CamZ + t * dirZ;
            return true;
        }
        /// <summary>Converts a mouse pixel position to world XZ coordinates in either 2D or 3D mode.</summary>
        bool TryWorldAt(Point p, float refY, out float wx, out float wz)
        {
            if (!View3D) { var w = World(p); wx = w.X; wz = w.Z; return true; }
            return RayPlane3D(MakeCam3D(), p, refY, out wx, out wz);
        }
        IEnumerable<Placed> Things()
        {
            if (LobbyEdit != null) { foreach (var t in LobbyData.In(LobbyEdit)) yield return t; yield break; }
            if (Mission == null) yield break;
            if (BlockNumber > 0)
            {
                foreach (var g in Mission.Enemies.Where(x => x.Block == BlockNumber)) yield return g;
                foreach (var b in Mission.Boxes.Where(x => x.Block == BlockNumber)) yield return b;
                foreach (var d in Mission.Doors.Where(x => x.Block == BlockNumber)) yield return d;
                foreach (var k in Mission.Keys.Where(x => x.Block == BlockNumber)) yield return k;
                foreach (var f in Mission.Fences.Where(x => x.Block == BlockNumber)) { yield return f; yield return f.Terminal; }
                foreach (var t in Mission.Things.Where(x => x.Block == BlockNumber)) yield return t;
                foreach (var mo in Mission.Models.Where(x => x.Block == BlockNumber)) yield return mo;      // imported models (added 2026-12-22)
            }
            else foreach (var n in Mission.Npcs.Where(x => x.Place == LobbyPlace)) yield return n;
        }
        /// <summary>Extracts XYZ world coordinates from any supported mission or lobby entity (including FenceEnd Post B).</summary>
        static bool TryCoordsOf(object o, out float x, out float y, out float z)
        {
            switch (o)
            {
                case Placed p: x = p.X; y = p.Y; z = p.Z; return true;
                case Block b: x = b.X; y = b.Y; z = b.Z; return true;
                case NewCounter c: x = c.X; y = c.Y; z = c.Z; return true;
                case FenceEnd fe when fe.Fence != null: x = fe.Fence.EndX; y = fe.Fence.EndY; z = fe.Fence.EndZ; return true;
                default: x = y = z = 0; return false;
            }
        }
        /// <summary>Extracts the Y-axis rotation (Facing degrees) from a selectable entity if it supports rotation.</summary>
        public static bool TryFacingOf(object o, out float facing)
        {
            switch (o)
            {
                case WarpExit _: facing = 0f; return false;
                case MissionMark _: facing = 0f; return false;
                case FenceSpot _: facing = 0f; return false;
                case Placed p: facing = p.Facing; return true;
                case Block b: facing = b.Facing; return true;
                case NewCounter c: facing = c.Facing; return true;
                default: facing = 0f; return false;
            }
        }
        /// <summary>Normalizes and assigns the Y-axis rotation (0-360 degrees) on the selected entity.</summary>
        static bool SetFacingOf(object o, float facing)
        {
            facing = ((facing % 360f) + 360f) % 360f;
            if (Math.Abs(facing) < 1e-3f || Math.Abs(facing - 360f) < 1e-3f) facing = 0f;
            switch (o)
            {
                case WarpExit _: return false;
                case MissionMark _: return false;
                case FenceSpot _: return false;
                case Placed p: p.Facing = facing; return true;
                case Block b: b.Facing = facing; return true;
                case NewCounter c: c.Facing = facing; return true;
                default: return false;
            }
        }
        /// <summary>Renders the 2D Sky View (collision bitmap, route shape, doors, objects, gizmos) or delegates to <see cref="OnPaint3D"/>.</summary>
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            if (Map == null) { TextOut(g, "Pick a block (or a map) to see it from above.", 12, 12); return; }
            if (Map.Tris.Count == 0 && Map.Route.Count == 0) { TextOut(g, Map.File + ": " + (Map.Problem.Length > 0 ? Map.Problem : "nothing to draw"), 12, 12); return; }
            if (View3D)
            {
                if (fitted3DMap != Map) Init3DCamera(keepCenter: true);
                OnPaint3D(g);
                return;
            }
            if (Map.Tris.Count > 0 && (ShowFloorCollision || ShowWallCollision))
            {
                var bmp = Map.Sky(out float s, out float ox, out float oz, ShowFloorCollision, ShowWallCollision, HeightDetection);
                var tl = Screen(ox, oz);
                g.InterpolationMode = zoom > s * 1.5f ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBilinear;
                g.DrawImage(bmp, tl.X, tl.Y, bmp.Width / s * zoom, bmp.Height / s * zoom);
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (ShowRouteShape) DrawRouteShape(g);
            if (ShowRoute)
                using (var rb = new SolidBrush(Color.FromArgb(110, 255, 255, 255)))
                    foreach (var n in Map.Route) { var p = Screen(n.X, n.Z); g.FillEllipse(rb, p.X - 1.5f, p.Y - 1.5f, 3, 3); }
            if (Mission != null && BlockNumber > 0 && BlockNumber <= Mission.Blocks.Count)
            {
                var b = Mission.Blocks[BlockNumber - 1];
                if (!(b.X == 0 && b.Y == 0 && b.Z == 0 && b.SpawnFrom.StartsWith("not found")))
                    Marker(g, b.X, b.Z, b.Facing, Color.FromArgb(80, 220, 255), "Player spawn", b == Selected, 9, locked: IsItemLocked(b));
            }
            if (Mission != null && BlockNumber == 0 && Mission.NewCounter.Use && Mission.NewCounter.Place == LobbyPlace)
                Marker(g, Mission.NewCounter.X, Mission.NewCounter.Z, Mission.NewCounter.Facing, Color.FromArgb(255, 160, 60), "Counter " + Mission.NewCounter.Number, Selected == Mission.NewCounter, 9, locked: IsItemLocked(Mission.NewCounter));
            foreach (var t in Things())
            {
                bool sel = t == Selected;
                bool lck = IsItemLocked(t);
                switch (t)
                {
                    case EnemyGroup eg:
                        var c = Screen(eg.X, eg.Z);
                        using (var wake = new Pen(Color.FromArgb(150, 255, 80, 80), 1.5f) { DashStyle = DashStyle.Dash })
                            g.DrawEllipse(wake, c.X - eg.Wake * zoom, c.Y - eg.Wake * zoom, eg.Wake * 2 * zoom, eg.Wake * 2 * zoom);
                        using (var walk = new Pen(Color.FromArgb(110, 255, 200, 80), 1f))
                            g.DrawEllipse(walk, c.X - eg.Walk * zoom, c.Y - eg.Walk * zoom, eg.Walk * 2 * zoom, eg.Walk * 2 * zoom);
                        Marker(g, eg.X, eg.Z, eg.Facing, Color.FromArgb(240, 70, 70), eg.Id + " (" + eg.Enemies.Sum(x => x.Count) + eg.SequenceLabel + ")" + (eg.FromBox.Length > 0 ? " from box " + eg.FromBox : ""), sel, 8, locked: lck);
                        var from = Mission.Boxes.FirstOrDefault(b => b.Block == eg.Block && b.Id == eg.FromBox);
                        if (from != null) using (var pen = new Pen(Color.FromArgb(200, 240, 70, 70), 1.5f) { DashStyle = DashStyle.Dot }) g.DrawLine(pen, Screen(from.X, from.Z), c);
                        break;
                    case BoxSpot bx:
                        var p = Screen(bx.X, bx.Z);
                        if (ShowBoxModels)
                        {
                            var bm = Map.GetBoxMesh(bx.Model);
                            float hw = Math.Max(6f, bm.Width * 0.5f), hd = Math.Max(6f, bm.Depth * 0.5f);
                            double brad = bx.Facing * Math.PI / 180.0;
                            float bcos = (float)Math.Cos(brad), bsin = (float)Math.Sin(brad);
                            var boxCol = bx.Model == 0 ? Color.FromArgb(170, 155, 130) : (bx.Model == 20 || bx.Model == 40) ? Color.FromArgb(90, 200, 240) : Color.FromArgb(230, 190, 80);
                            var foot = new[]
                            {
                                Screen(bx.X - hw * bcos - hd * bsin, bx.Z + hw * bsin - hd * bcos),
                                Screen(bx.X + hw * bcos - hd * bsin, bx.Z - hw * bsin - hd * bcos),
                                Screen(bx.X + hw * bcos + hd * bsin, bx.Z - hw * bsin + hd * bcos),
                                Screen(bx.X - hw * bcos + hd * bsin, bx.Z + hw * bsin + hd * bcos)
                            };
                            using (var fbr = new SolidBrush(Color.FromArgb(118, boxCol))) g.FillPolygon(fbr, foot);
                            using (var fpen = new Pen(sel ? RotationColor : boxCol, sel ? 2f : 1.4f)) g.DrawPolygon(fpen, foot);
                            using (var fLine = new Pen(Color.FromArgb(190, 20, 20, 24), 1.4f))
                                g.DrawLine(fLine, p, Screen(bx.X + (float)Math.Sin(brad) * hd * 1.15f, bx.Z + (float)Math.Cos(brad) * hd * 1.15f));
                        }
                        using (var br = new SolidBrush(Color.FromArgb(230, 190, 80))) g.FillRectangle(br, p.X - 4, p.Y - 4, 8, 8);
                        if (sel) g.DrawRectangle(Pens.White, p.X - 7, p.Y - 7, 14, 14);
                        if (zoom > 0.6f) TextOut(g, (lck ? LockBadge : "") + bx.Id, p.X + 7, p.Y - 7, 7.5f);
                        else if (lck) TextOut(g, LockBadge.Trim(), p.X + 6, p.Y - 7, 7.5f);
                        break;
                    case DoorSpot d:
                        var col = d.Kind == "next" ? Color.FromArgb(90, 230, 120) : d.Kind == "back" ? Color.FromArgb(150, 200, 150) : d.Kind == "end" ? Color.FromArgb(80, 255, 200)
                            : d.Kind == "start" ? Color.FromArgb(200, 200, 90) : d.Kind == "warp" ? Color.FromArgb(240, 220, 60) : Color.FromArgb(200, 140, 255);
                        if (ShowDoorModels && d.Kind != "warp")
                        {
                            var dm = Map.GetDoorMesh(d.Model);
                            float hw = dm.Width * 0.5f, hd = Math.Max(4f, dm.Depth * 0.5f);
                            double drad = d.Facing * Math.PI / 180.0;
                            float dcos = (float)Math.Cos(drad), dsin = (float)Math.Sin(drad);
                            var box = new[]
                            {
                                Screen(d.X - hw * dcos - hd * dsin, d.Z + hw * dsin - hd * dcos),
                                Screen(d.X + hw * dcos - hd * dsin, d.Z - hw * dsin - hd * dcos),
                                Screen(d.X + hw * dcos + hd * dsin, d.Z - hw * dsin + hd * dcos),
                                Screen(d.X - hw * dcos + hd * dsin, d.Z + hw * dsin + hd * dcos)
                            };
                            using (var fbr = new SolidBrush(Color.FromArgb(108, col))) g.FillPolygon(fbr, box);
                            using (var fpen = new Pen(sel ? RotationColor : col, sel ? 2f : 1.4f)) g.DrawPolygon(fpen, box);
                        }
                        Marker(g, d.X, d.Z, d.Facing, col, d.Label, sel, 8, square: true, locked: lck);
                        if (d.Kind == "warp" && !(d.ArriveX == 0 && d.ArriveZ == 0))
                        {
                            var a = Screen(d.ArriveX, d.ArriveZ); var f = Screen(d.X, d.Z);
                            using (var pen = new Pen(col, 1.5f) { CustomEndCap = new AdjustableArrowCap(4, 5) }) g.DrawLine(pen, f, a);
                        }
                        break;
                    case KeySpot k:
                        var kc = k.Number == 0 ? Color.FromArgb(255, 70, 70) : k.Number == 1 ? Color.FromArgb(80, 160, 255) : Color.FromArgb(255, 220, 60);
                        var kp = Screen(k.X, k.Z);
                        using (var br = new SolidBrush(kc)) g.FillPolygon(br, new[] { new PointF(kp.X, kp.Y - 9), new PointF(kp.X + 7, kp.Y), new PointF(kp.X, kp.Y + 9), new PointF(kp.X - 7, kp.Y) });
                        if (sel) using (var pen = new Pen(Color.White, 2)) g.DrawEllipse(pen, kp.X - 12, kp.Y - 12, 24, 24);
                        TextOut(g, (lck ? LockBadge : "") + k.Label, kp.X + 10, kp.Y - 7, 8f);
                        Placed link = k.Appears == KeyAppears.WhenItsFightIsDefeated ? (Placed)Mission.Enemies.FirstOrDefault(o => o.Block == k.Block && o.Id == k.Fight)
                            : k.Appears == KeyAppears.WhenItsBoxBreaks ? Mission.Boxes.FirstOrDefault(o => o.Block == k.Block && o.Id == k.Box) : null;
                        if (link != null) using (var pen = new Pen(kc, 1.5f) { DashStyle = DashStyle.Dot }) g.DrawLine(pen, Screen(link.X, link.Z), kp);
                        foreach (var d in Mission.Doors.Where(o => o.Block == k.Block && o.Kind == "door" && o.OpensWithKey == k.Number))
                            using (var pen = new Pen(kc, 1f) { DashStyle = DashStyle.Dash }) g.DrawLine(pen, kp, Screen(d.X, d.Z));
                        foreach (var f in Mission.Fences.Where(o => o.Block == k.Block && o.OpensWithKey == k.Number))
                            using (var pen = new Pen(kc, 1f) { DashStyle = DashStyle.Dash }) g.DrawLine(pen, kp, Screen(f.Terminal.X, f.Terminal.Z));
                        break;
                    case Npc n:
                        Marker(g, n.X, n.Z, n.Facing, Color.FromArgb(255, 130, 200), "NPC " + n.Model, sel, 8, locked: lck);
                        break;
                    case LobbyNpc ln:
                        Marker(g, ln.X, ln.Z, ln.Facing, Color.FromArgb(255, 130, 200), ln.Label, sel, 8, locked: lck);
                        break;
                    case LobbyCounter lc:
                        Marker(g, lc.X, lc.Z, lc.Facing, Color.FromArgb(255, 160, 60), lc.Label, sel, 9, square: true, locked: lck);
                        break;
                    case ServerCounter sc:
                        Marker(g, sc.X, sc.Z, sc.Facing, Color.FromArgb(230, 120, 40), sc.Label, sel, 9, square: true, locked: lck);
                        break;
                    case ShopClerk ck:
                        Marker(g, ck.X, ck.Z, ck.Facing, Color.FromArgb(90, 200, 255), ck.Label, sel, 8, locked: lck);
                        break;
                    case WarpExit we:
                        {
                            var wc = Screen(we.X, we.Z);
                            using (var pen = new Pen(Color.FromArgb(200, 255, 220, 60), 2f) { DashStyle = DashStyle.Dash })
                                g.DrawEllipse(pen, wc.X - we.Radius * zoom, wc.Y - we.Radius * zoom, we.Radius * 2 * zoom, we.Radius * 2 * zoom);
                            Marker(g, we.X, we.Z, 0, Color.FromArgb(255, 220, 60), we.Label, sel, 7, square: true, locked: lck);
                            if (we.Arrival.Place == we.Place) using (var pen = new Pen(Color.FromArgb(160, 120, 255, 120), 1.5f) { DashStyle = DashStyle.Dot }) g.DrawLine(pen, wc, Screen(we.Arrival.X, we.Arrival.Z));
                        }
                        break;
                    case WarpArrival wa:
                        Marker(g, wa.X, wa.Z, wa.Facing, Color.FromArgb(120, 255, 120), wa.Label, sel, 7, locked: lck);
                        break;
                    case LiftArrival la:      // a lift's arrival (added 2026-12-21)
                        Marker(g, la.X, la.Z, la.Facing, Color.FromArgb(120, 255, 200), la.Label, sel, 7, locked: lck);
                        break;
                    case TransporterCube tc:
                        Marker(g, tc.X, tc.Z, tc.Facing, Color.FromArgb(60, 220, 200), tc.Label, sel, 8, square: true, locked: lck);
                        break;
                    case GrinderStation gs:
                        {
                            Marker(g, gs.X, gs.Z, gs.Facing, Color.FromArgb(190, 120, 255), gs.Label, sel, 8, locked: lck);
                            double ga = gs.Facing * Math.PI / 180;       // its counter, 30 in front
                            var gp = Screen(gs.X + 30 * (float)Math.Sin(ga), gs.Z + 30 * (float)Math.Cos(ga));
                            using (var br = new SolidBrush(Color.FromArgb(150, 190, 120, 255))) g.FillRectangle(br, gp.X - 6, gp.Y - 3, 12, 6);
                        }
                        break;
                    case MissionMark mm:
                        Marker(g, mm.X, mm.Z, mm.Facing, Color.FromArgb(150, 150, 150), mm.Label, sel, 7, square: mm.What.StartsWith("Counter"), locked: lck);
                        break;
                    case FenceSpot fs:
                        {
                            var a = Screen(fs.X, fs.Z); var b = Screen(fs.EndX, fs.EndZ);
                            using (var glow = new Pen(Color.FromArgb(90, 255, 40, 40), 7f)) g.DrawLine(glow, a, b);
                            using (var beam = new Pen(Color.FromArgb(255, 90, 90), 2f)) g.DrawLine(beam, a, b);
                            foreach (var post in new[] { a, b }) { g.FillRectangle(Brushes.Gainsboro, post.X - 4, post.Y - 4, 8, 8); g.DrawRectangle(Pens.Black, post.X - 4, post.Y - 4, 8, 8); }
                            if (sel || Selected == fs.End || Selected == fs.Terminal) using (var pen = new Pen(Color.White, 2)) { g.DrawEllipse(pen, a.X - 9, a.Y - 9, 18, 18); g.DrawEllipse(pen, b.X - 9, b.Y - 9, 18, 18); }
                            TextOut(g, (lck ? LockBadge : "") + fs.Label, (a.X + b.X) / 2 + 6, (a.Y + b.Y) / 2 + 4, 8f);
                            var fc = fs.OpensWithKey == 0 ? Color.FromArgb(255, 70, 70) : fs.OpensWithKey == 1 ? Color.FromArgb(80, 160, 255) : Color.FromArgb(255, 220, 60);
                            using (var pen = new Pen(fc, 1.5f) { DashStyle = DashStyle.Dot }) g.DrawLine(pen, Screen(fs.Terminal.X, fs.Terminal.Z), new PointF((a.X + b.X) / 2, (a.Y + b.Y) / 2));
                        }
                        break;
                    case TerminalSpot ts:
                        Marker(g, ts.X, ts.Z, ts.Facing, Color.FromArgb(120, 220, 255), ts.Label, sel, 7, square: true, locked: lck);
                        break;
                    case ThingSpot th:
                        var thc = th.Kind == "checkpoint" ? Color.FromArgb(255, 160, 40) : th.Kind == "heal" ? Color.FromArgb(90, 230, 120) : th.Kind == "pp" ? Color.FromArgb(90, 200, 255) : Color.FromArgb(150, 200, 120);
                        Marker(g, th.X, th.Z, th.Facing, thc, th.Label, sel, th.Kind == "scenery" ? 5 : 7, square: th.Kind != "scenery", locked: lck);
                        break;
                    case ModelSpot mo:      // an imported model (ModelSpots.cs, added 2026-12-22)
                        DrawModelSpot2D(g, mo, sel, lck);
                        break;
                }
            }
            if (fenceFrom is PointF ff)
            {
                var a = Screen(ff.X, ff.Y);
                using (var pen = new Pen(Color.FromArgb(255, 90, 90), 2f) { DashStyle = DashStyle.Dash }) g.DrawLine(pen, a, fenceTo);
                TextOut(g, "let go where the fence ends", fenceTo.X + 8, fenceTo.Y - 7, 8f);
            }
            if (RotateMode && Selected != null) DrawRotationGizmo(g, null);
            if (Snapping) DrawSnapOverlay(g, null);
            if (HeightDetection) DrawHeightLegend(g);
            DrawBottomHud(g);
        }
        // ---------------- 3D perspective orbit renderer ----------------
        /// <summary>Software 3D painter's-algorithm renderer for collision triangles, route shapes, 3D door models, objects, and XYZ axis gizmo.</summary>
        void OnPaint3D(Graphics g)
        {
            var cam = MakeCam3D();
            g.SmoothingMode = orbiting || panning ? SmoothingMode.Default : SmoothingMode.AntiAlias;
            GetMapBounds(out float minX, out float maxX, out float minY, out float maxY, out float minZ, out float maxZ);
            // 1. Subtle 3D Y = 0 ground reference grid so negative (-Y) and positive (+Y) elevations read immediately
            float span = Math.Max(200f, Math.Max(maxX - minX, maxZ - minZ));
            float step = 100f;
            while (span / step > 24f) step *= 2f;
            float gx0 = (float)Math.Floor((minX - step) / step) * step, gx1 = (float)Math.Ceiling((maxX + step) / step) * step;
            float gz0 = (float)Math.Floor((minZ - step) / step) * step, gz1 = (float)Math.Ceiling((maxZ + step) / step) * step;
            using (var gridPen = new Pen(Color.FromArgb(22, 255, 255, 255), 1f))
            {
                for (float x = gx0; x <= gx1; x += step)
                    if (Project3D(cam, x, 0f, gz0, out var p0, out _) && Project3D(cam, x, 0f, gz1, out var p1, out _))
                        g.DrawLine(gridPen, p0, p1);
                for (float z = gz0; z <= gz1; z += step)
                    if (Project3D(cam, gx0, 0f, z, out var p0, out _) && Project3D(cam, gx1, 0f, z, out var p1, out _))
                        g.DrawLine(gridPen, p0, p1);
            }
            // 2. 3D Floor & Wall Collision triangles (painter-sorted back-to-front, reusing a single SolidBrush & Pen for speed)
            if (Map.Tris.Count > 0 && (ShowFloorCollision || ShowWallCollision))
            {
                var tris = new List<DrawTri3D>(Map.Tris.Count);
                for (int i = 0; i < Map.Tris.Count; i++)
                {
                    var t = Map.Tris[i];
                    if (t.Floor && !ShowFloorCollision) continue;
                    if (!t.Floor && !ShowWallCollision) continue;
                    if (!Project3D(cam, t.A.X, t.A.Y, t.A.Z, out var pa, out float da)) continue;
                    if (!Project3D(cam, t.B.X, t.B.Y, t.B.Z, out var pb, out float db)) continue;
                    if (!Project3D(cam, t.C.X, t.C.Y, t.C.Z, out var pc, out float dc)) continue;
                    float sxMin = Math.Min(pa.X, Math.Min(pb.X, pc.X)), sxMax = Math.Max(pa.X, Math.Max(pb.X, pc.X));
                    float syMin = Math.Min(pa.Y, Math.Min(pb.Y, pc.Y)), syMax = Math.Max(pa.Y, Math.Max(pb.Y, pc.Y));
                    if (sxMax < -16f || sxMin > Width + 16f || syMax < -16f || syMin > Height + 16f) continue;
                    float midY = (t.A.Y + t.B.Y + t.C.Y) / 3f;
                    Color fill, stroke;
                    if (t.Floor)
                    {
                        fill = HeightDetection ? MapData.HeatColor(midY, minY, maxY) : MapData.MinimapColor(midY, minY, maxY);
                        stroke = HeightDetection ? Color.FromArgb(46, 0, 0, 0) : Color.FromArgb(30, 185, 205, 205);
                    }
                    else
                    {
                        if (HeightDetection)
                        {
                            var hc = MapData.HeatColor(midY, minY, maxY);
                            fill = Color.FromArgb(185, (int)(hc.R * 0.6f), (int)(hc.G * 0.6f), (int)(hc.B * 0.6f));
                            stroke = Color.FromArgb(145, hc);
                        }
                        else
                        {
                            fill = Color.FromArgb(185, 68, 72, 86);
                            stroke = Color.FromArgb(150, 125, 136, 158);
                        }
                    }
                    tris.Add(new DrawTri3D { Ax = pa.X, Ay = pa.Y, Bx = pb.X, By = pb.Y, Cx = pc.X, Cy = pc.Y, Depth = (da + db + dc) / 3f, Fill = fill, Stroke = stroke });
                }
                tris.Sort((u, v) => v.Depth.CompareTo(u.Depth));
                var poly = new PointF[3];
                using (var br = new SolidBrush(Color.White))
                using (var pen = new Pen(Color.White, 0.7f))
                {
                    for (int i = 0; i < tris.Count; i++)
                    {
                        var dt = tris[i];
                        poly[0].X = dt.Ax; poly[0].Y = dt.Ay;
                        poly[1].X = dt.Bx; poly[1].Y = dt.By;
                        poly[2].X = dt.Cx; poly[2].Y = dt.Cy;
                        br.Color = dt.Fill;
                        g.FillPolygon(br, poly);
                        pen.Color = dt.Stroke;
                        g.DrawPolygon(pen, poly);
                    }
                }
            }
            // 3. 3D LndRoute.rel Route Shape (traced & filled concave sheet at true 3D node Y heights)
            if (ShowRouteShape) DrawRouteShape3D(g, cam, minY, maxY);
            // 4. 3D LndRoute.rel Walking Route Nodes (at true X, Y, Z with vertical Y = 0 stems when Floor Collision is OFF)
            if (ShowRoute && Map.Route.Count > 0)
            {
                bool showStems = !ShowFloorCollision;
                using (var br = new SolidBrush(Color.FromArgb(215, 232, 245, 250)))
                using (var posStem = new Pen(Color.FromArgb(65, 0, 255, 255), 1f))
                using (var negStem = new Pen(Color.FromArgb(65, 255, 90, 90), 1f))
                {
                    foreach (var n in Map.Route)
                    {
                        if (!Project3D(cam, n.X, n.Y + 1.5f, n.Z, out var p, out float depth)) continue;
                        if (showStems && Math.Abs(n.Y) > 2f && Project3D(cam, n.X, 0f, n.Z, out var p0, out _))
                            g.DrawLine(n.Y >= 0f ? posStem : negStem, p0, p);
                        float dr = Math.Max(1.4f, Math.Min(3.4f, (cam.Focal / depth) * 1.5f));
                        br.Color = HeightDetection ? MapData.HeatColor(n.Y, minY, maxY) : Color.FromArgb(215, 232, 245, 250);
                        g.FillEllipse(br, p.X - dr, p.Y - dr, dr * 2f, dr * 2f);
                    }
                }
            }
            // 5. 3D Per-Mission Door Models + 3D Box/Container Models + 3D Placed Objects (depth-sorted back-to-front)
            if (ShowDoorModels) DrawDoorModels3D(g, cam);
            if (ShowBoxModels) DrawBoxModels3D(g, cam);
            DrawImportedModels3D(g, cam);      // imported models, shaded (ModelSpots.cs, added 2026-12-22)
            DrawObjects3D(g, cam);
            // 6. Orange Y-Axis Rotation Gizmo + Snapping Line Highlight + 3D XYZ Orientation Gizmo + Legend + Colored HUD
            if (RotateMode && Selected != null) DrawRotationGizmo(g, cam);
            if (Snapping) DrawSnapOverlay(g, cam);
            DrawAxisGizmo3D(g, cam);
            if (HeightDetection) DrawHeightLegend(g);
            DrawBottomHud(g);
        }
        /// <summary>Projects and depth-sorts 3D Sega NN-Conversion door meshes for every non-warp door in the active mission block.</summary>
        void DrawDoorModels3D(Graphics g, Cam3D cam)
        {
            if (Map == null || Mission == null || BlockNumber <= 0) return;
            var doors = Mission.Doors.Where(d => d.Block == BlockNumber && d.Kind != "warp").ToList();
            if (doors.Count == 0) return;
            var tris = new List<DrawTri3D>();
            foreach (var d in doors)
            {
                var dm = Map.GetDoorMesh(d.Model);
                if (dm == null || dm.Tris.Count == 0) continue;
                bool sel = d == Selected;
                bool isExit = d.Kind == "next" || d.Kind == "back" || d.Kind == "start" || d.Kind == "end";
                double rad = d.Facing * Math.PI / 180.0;
                float cos = (float)Math.Cos(rad), sin = (float)Math.Sin(rad);
                bool ProjLocal(MapData.Vector3 v, out PointF p, out float dep) =>
                    Project3D(cam, d.X + v.X * cos + v.Z * sin, d.Y + v.Y, d.Z - v.X * sin + v.Z * cos, out p, out dep);
                for (int i = 0; i < dm.Tris.Count; i++)
                {
                    var dt = dm.Tris[i];
                    if (!ProjLocal(dt.A, out var pa, out float da)) continue;
                    if (!ProjLocal(dt.B, out var pb, out float db)) continue;
                    if (!ProjLocal(dt.C, out var pc, out float dc)) continue;
                    float sxMin = Math.Min(pa.X, Math.Min(pb.X, pc.X)), sxMax = Math.Max(pa.X, Math.Max(pb.X, pc.X));
                    float syMin = Math.Min(pa.Y, Math.Min(pb.Y, pc.Y)), syMax = Math.Max(pa.Y, Math.Max(pb.Y, pc.Y));
                    if (sxMax < -16f || sxMin > Width + 16f || syMax < -16f || syMin > Height + 16f) continue;
                    float r, gr, bl;
                    int alpha = dt.Part == 2 ? 240 : 230;
                    Color stroke;
                    if (dt.Part == 2)
                    {
                        if (d.Kind == "door" && d.OpensWithKey == 0) { r = 255; gr = 75; bl = 75; }
                        else if (d.Kind == "door" && d.OpensWithKey == 1) { r = 80; gr = 175; bl = 255; }
                        else if (d.Kind == "door" && d.OpensWithKey == 2) { r = 255; gr = 220; bl = 70; }
                        else if (isExit) { r = 115; gr = 255; bl = 140; }
                        else { r = 175; gr = 135; bl = 255; }
                        stroke = Color.FromArgb(90, 255, 255, 255);
                    }
                    else if (dt.Part == 1)
                    {
                        if (isExit) { r = 74; gr = 152; bl = 104; }
                        else { r = 114; gr = 128; bl = 154; }
                        stroke = sel ? Color.FromArgb(170, RotationColor) : Color.FromArgb(135, 28, 34, 46);
                    }
                    else
                    {
                        if (isExit) { r = 98; gr = 130; bl = 112; }
                        else if (d.Kind == "door" && d.OpensWithKey >= 0) { r = 160; gr = 136; bl = 148; }
                        else { r = 150; gr = 156; bl = 172; }
                        stroke = sel ? Color.FromArgb(215, RotationColor) : Color.FromArgb(150, 22, 26, 36);
                    }
                    float sh = dt.Shade * (sel ? 1.15f : 1.0f);
                    Color fill = Color.FromArgb(alpha,
                        Math.Max(0, Math.Min(255, (int)(r * sh))),
                        Math.Max(0, Math.Min(255, (int)(gr * sh))),
                        Math.Max(0, Math.Min(255, (int)(bl * sh))));
                    tris.Add(new DrawTri3D { Ax = pa.X, Ay = pa.Y, Bx = pb.X, By = pb.Y, Cx = pc.X, Cy = pc.Y, Depth = (da + db + dc) / 3f, Fill = fill, Stroke = stroke });
                }
            }
            if (tris.Count == 0) return;
            tris.Sort((u, v) => v.Depth.CompareTo(u.Depth));
            var poly = new PointF[3];
            using (var br = new SolidBrush(Color.White))
            using (var pen = new Pen(Color.White, 0.7f))
            {
                for (int i = 0; i < tris.Count; i++)
                {
                    var dt = tris[i];
                    poly[0].X = dt.Ax; poly[0].Y = dt.Ay;
                    poly[1].X = dt.Bx; poly[1].Y = dt.By;
                    poly[2].X = dt.Cx; poly[2].Y = dt.Cy;
                    br.Color = dt.Fill;
                    g.FillPolygon(br, poly);
                    pen.Color = dt.Stroke;
                    g.DrawPolygon(pen, poly);
                }
            }
        }
        float GetRotRingRadius3D(object o)
        {
            float baseR = 34f;
            if (o is DoorSpot d && Map != null) baseR = Math.Max(36f, Map.GetDoorMesh(d.Model).Width * 0.62f);
            float distFactor = Math.Max(24f, Math.Min(82f, camDist * 0.055f));
            return Math.Max(baseR, distFactor);
        }
        float GetRotRingHeightOffset(object o) => o is DoorSpot ? 22f : 14f;
        /// <summary>Projects and depth-sorts 3D Sega NN-Conversion box/container meshes for every container in the active mission block.</summary>
        void DrawBoxModels3D(Graphics g, Cam3D cam)
        {
            if (Map == null || Mission == null || BlockNumber <= 0) return;
            var boxes = Mission.Boxes.Where(b => b.Block == BlockNumber).ToList();
            if (boxes.Count == 0) return;
            var tris = new List<DrawTri3D>();
            foreach (var bx in boxes)
            {
                var bm = Map.GetBoxMesh(bx.Model);
                if (bm == null || bm.Tris.Count == 0) continue;
                bool sel = bx == Selected;
                bool isRubble = bx.Model == 0;
                bool isCapsule = bx.Model == 20 || bx.Model == 40;
                bool isHay = bx.Model == 4 || bx.Model == 5;
                double rad = bx.Facing * Math.PI / 180.0;
                float cos = (float)Math.Cos(rad), sin = (float)Math.Sin(rad);
                bool ProjLocal(MapData.Vector3 v, out PointF p, out float dep) =>
                    Project3D(cam, bx.X + v.X * cos + v.Z * sin, bx.Y + v.Y, bx.Z - v.X * sin + v.Z * cos, out p, out dep);
                for (int i = 0; i < bm.Tris.Count; i++)
                {
                    var bt = bm.Tris[i];
                    if (!ProjLocal(bt.A, out var pa, out float da)) continue;
                    if (!ProjLocal(bt.B, out var pb, out float db)) continue;
                    if (!ProjLocal(bt.C, out var pc, out float dc)) continue;
                    float sxMin = Math.Min(pa.X, Math.Min(pb.X, pc.X)), sxMax = Math.Max(pa.X, Math.Max(pb.X, pc.X));
                    float syMin = Math.Min(pa.Y, Math.Min(pb.Y, pc.Y)), syMax = Math.Max(pa.Y, Math.Max(pb.Y, pc.Y));
                    if (sxMax < -16f || sxMin > Width + 16f || syMax < -16f || syMin > Height + 16f) continue;
                    float r, gr, bl;
                    int alpha = bt.Part == 2 ? 242 : 232;
                    Color stroke;
                    if (bt.Part == 2)
                    {
                        if (isCapsule) { r = 80; gr = 225; bl = 255; }
                        else if (isRubble) { r = 215; gr = 175; bl = 105; }
                        else { r = 255; gr = 205; bl = 65; }
                        stroke = Color.FromArgb(100, 255, 245, 210);
                    }
                    else if (bt.Part == 1)
                    {
                        if (isCapsule) { r = 74; gr = 148; bl = 192; }
                        else if (isRubble) { r = 135; gr = 122; bl = 104; }
                        else if (isHay) { r = 205; gr = 178; bl = 95; }
                        else { r = 208; gr = 166; bl = 68; }
                        stroke = sel ? Color.FromArgb(180, RotationColor) : Color.FromArgb(135, 36, 30, 18);
                    }
                    else
                    {
                        if (isCapsule) { r = 128; gr = 148; bl = 168; }
                        else if (isRubble) { r = 112; gr = 104; bl = 94; }
                        else if (isHay) { r = 152; gr = 126; bl = 64; }
                        else { r = 142; gr = 146; bl = 158; }
                        stroke = sel ? Color.FromArgb(220, RotationColor) : Color.FromArgb(150, 24, 24, 30);
                    }
                    float sh = bt.Shade * (sel ? 1.15f : 1.0f);
                    Color fill = Color.FromArgb(alpha,
                        Math.Max(0, Math.Min(255, (int)(r * sh))),
                        Math.Max(0, Math.Min(255, (int)(gr * sh))),
                        Math.Max(0, Math.Min(255, (int)(bl * sh))));
                    tris.Add(new DrawTri3D { Ax = pa.X, Ay = pa.Y, Bx = pb.X, By = pb.Y, Cx = pc.X, Cy = pc.Y, Depth = (da + db + dc) / 3f, Fill = fill, Stroke = stroke });
                }
            }
            if (tris.Count == 0) return;
            tris.Sort((u, v) => v.Depth.CompareTo(u.Depth));
            var poly = new PointF[3];
            using (var br = new SolidBrush(Color.White))
            using (var pen = new Pen(Color.White, 0.7f))
            {
                for (int i = 0; i < tris.Count; i++)
                {
                    var dt = tris[i];
                    poly[0].X = dt.Ax; poly[0].Y = dt.Ay;
                    poly[1].X = dt.Bx; poly[1].Y = dt.By;
                    poly[2].X = dt.Cx; poly[2].Y = dt.Cy;
                    br.Color = dt.Fill;
                    g.FillPolygon(br, poly);
                    pen.Color = dt.Stroke;
                    g.DrawPolygon(pen, poly);
                }
            }
        }
        /// <summary>Returns true if the cursor is over the selected object's orange Y-axis rotation ring or drag knob.</summary>
        bool HitTestRotationGizmo(Point p)
        {
            if (!RotateMode || Selected == null || !TryCoordsOf(Selected, out float ox, out float oy, out float oz) || !TryFacingOf(Selected, out float facing)) return false;
            double rad = facing * Math.PI / 180.0;
            if (View3D)
            {
                var cam = MakeCam3D();
                float ringR = GetRotRingRadius3D(Selected);
                float ringY = oy + GetRotRingHeightOffset(Selected);
                if (Project3D(cam, ox + (float)Math.Sin(rad) * ringR, ringY, oz + (float)Math.Cos(rad) * ringR, out var hp, out _))
                {
                    float hdx = hp.X - p.X, hdy = hp.Y - p.Y;
                    if (hdx * hdx + hdy * hdy <= 13f * 13f) return true;
                }
                const int segs = 36;
                PointF? prev = null;
                for (int i = 0; i <= segs; i++)
                {
                    double a = i * Math.PI * 2.0 / segs;
                    if (Project3D(cam, ox + (float)Math.Sin(a) * ringR, ringY, oz + (float)Math.Cos(a) * ringR, out var pt, out _))
                    {
                        if (prev.HasValue && DistToSegment2D(p.X, p.Y, prev.Value.X, prev.Value.Y, pt.X, pt.Y) <= 9f) return true;
                        prev = pt;
                    }
                    else prev = null;
                }
                return false;
            }
            var c = Screen(ox, oz);
            const float rPx = 28f;
            float kx = c.X + (float)Math.Sin(rad) * rPx, ky = c.Y + (float)Math.Cos(rad) * rPx;
            float kdx = kx - p.X, kdy = ky - p.Y;
            if (kdx * kdx + kdy * kdy <= 12f * 12f) return true;
            float dist = (float)Math.Sqrt((c.X - p.X) * (c.X - p.X) + (c.Y - p.Y) * (c.Y - p.Y));
            return Math.Abs(dist - rPx) <= 8f;
        }
        /// <summary>Draws the orange circular Y-axis rotation ring, handle knob, and live Rot Y degree readout in 2D or 3D.</summary>
        void DrawRotationGizmo(Graphics g, Cam3D? camOpt)
        {
            if (Selected == null || !TryCoordsOf(Selected, out float ox, out float oy, out float oz) || !TryFacingOf(Selected, out float facing)) return;
            double rad = facing * Math.PI / 180.0;
            bool active = rotating || rotHover || RotateMode;
            Color ringCol = active ? RotationHighlight : RotationColor;
            if (camOpt.HasValue)
            {
                var cam = camOpt.Value;
                float ringR = GetRotRingRadius3D(Selected);
                float ringY = oy + GetRotRingHeightOffset(Selected);
                float topY = oy + (Selected is DoorSpot d && Map != null ? Map.GetDoorMesh(d.Model).Height + 16f : 38f);
                // Vertical Orange dashed Y-height rotation spindle
                if (Project3D(cam, ox, oy, oz, out var yBot, out _) && Project3D(cam, ox, topY, oz, out var yTop, out _))
                    using (var spPen = new Pen(Color.FromArgb(185, RotationColor), 1.6f) { DashStyle = DashStyle.Dash }) g.DrawLine(spPen, yBot, yTop);
                // Horizontal Orange spin ring around vertical Y axis
                using (var backPen = new Pen(Color.FromArgb(175, 0, 0, 0), active ? 5.2f : 4f))
                using (var ringPen = new Pen(ringCol, active ? 2.8f : 2.1f))
                {
                    const int segs = 48;
                    PointF? prev = null;
                    for (int i = 0; i <= segs; i++)
                    {
                        double a = i * Math.PI * 2.0 / segs;
                        if (Project3D(cam, ox + (float)Math.Sin(a) * ringR, ringY, oz + (float)Math.Cos(a) * ringR, out var pt, out _))
                        {
                            if (prev.HasValue) { g.DrawLine(backPen, prev.Value, pt); g.DrawLine(ringPen, prev.Value, pt); }
                            prev = pt;
                        }
                        else prev = null;
                    }
                }
                // Curved Orange rotation arrowheads along the ring
                using (var arrBr = new SolidBrush(ringCol))
                {
                    foreach (double off in new[] { Math.PI * 0.45, -Math.PI * 0.45 })
                    {
                        double ah = rad + off, at = ah - (off > 0 ? 0.18 : -0.18);
                        if (Project3D(cam, ox + (float)Math.Sin(ah) * ringR, ringY, oz + (float)Math.Cos(ah) * ringR, out var ph, out _)
                            && Project3D(cam, ox + (float)Math.Sin(at) * ringR, ringY, oz + (float)Math.Cos(at) * ringR, out var pt, out _))
                        {
                            double ang = Math.Atan2(ph.Y - pt.Y, ph.X - pt.X);
                            g.FillPolygon(arrBr, new[]
                            {
                                ph,
                                new PointF(ph.X - (float)Math.Cos(ang - 0.5) * 8f, ph.Y - (float)Math.Sin(ang - 0.5) * 8f),
                                new PointF(ph.X - (float)Math.Cos(ang + 0.5) * 8f, ph.Y - (float)Math.Sin(ang + 0.5) * 8f)
                            });
                        }
                    }
                }
                if (Project3D(cam, ox, ringY, oz, out var pc, out _)
                    && Project3D(cam, ox + (float)Math.Sin(rad) * ringR, ringY, oz + (float)Math.Cos(rad) * ringR, out var phk, out _))
                {
                    using (var sp = new Pen(ringCol, 2.2f)) g.DrawLine(sp, pc, phk);
                    float kr = active ? 7.5f : 6f;
                    using (var kb = new SolidBrush(ringCol)) g.FillEllipse(kb, phk.X - kr, phk.Y - kr, kr * 2f, kr * 2f);
                    using (var kp = new Pen(Color.Black, 1.6f)) g.DrawEllipse(kp, phk.X - kr, phk.Y - kr, kr * 2f, kr * 2f);
                    string rText = "Rot Y: " + facing.ToString("0.0") + "°" + (rotating && (Snapping || (ModifierKeys & Keys.Shift) != 0) ? " (15°)" : "");
                    ColoredText(g, rText, phk.X + 10f, phk.Y - 6f, 8.2f, ringCol, bold: true);
                }
            }
            else
            {
                var c = Screen(ox, oz);
                const float rPx = 28f;
                using (var backPen = new Pen(Color.FromArgb(185, 0, 0, 0), active ? 5f : 3.8f)) g.DrawEllipse(backPen, c.X - rPx, c.Y - rPx, rPx * 2f, rPx * 2f);
                using (var ringPen = new Pen(ringCol, active ? 2.6f : 2f)) g.DrawEllipse(ringPen, c.X - rPx, c.Y - rPx, rPx * 2f, rPx * 2f);
                using (var arrBr = new SolidBrush(ringCol))
                {
                    foreach (double off in new[] { Math.PI * 0.45, -Math.PI * 0.45 })
                    {
                        double ah = rad + off, at = ah - (off > 0 ? 0.2 : -0.2);
                        float hx = c.X + (float)Math.Sin(ah) * rPx, hy = c.Y + (float)Math.Cos(ah) * rPx;
                        float tx = c.X + (float)Math.Sin(at) * rPx, ty = c.Y + (float)Math.Cos(at) * rPx;
                        double ang = Math.Atan2(hy - ty, hx - tx);
                        g.FillPolygon(arrBr, new[]
                        {
                            new PointF(hx, hy),
                            new PointF(hx - (float)Math.Cos(ang - 0.5) * 7.5f, hy - (float)Math.Sin(ang - 0.5) * 7.5f),
                            new PointF(hx - (float)Math.Cos(ang + 0.5) * 7.5f, hy - (float)Math.Sin(ang + 0.5) * 7.5f)
                        });
                    }
                }
                float kx = c.X + (float)Math.Sin(rad) * rPx, ky = c.Y + (float)Math.Cos(rad) * rPx;
                using (var sp = new Pen(ringCol, 2.2f)) g.DrawLine(sp, c.X, c.Y, kx, ky);
                float kr = active ? 7f : 5.5f;
                using (var kb = new SolidBrush(ringCol)) g.FillEllipse(kb, kx - kr, ky - kr, kr * 2f, kr * 2f);
                using (var kp = new Pen(Color.Black, 1.6f)) g.DrawEllipse(kp, kx - kr, ky - kr, kr * 2f, kr * 2f);
                string rText = "Rot Y: " + facing.ToString("0.0") + "°";
                ColoredText(g, rText, kx + 9f, ky - 6f, 8.2f, ringCol, bold: true);
            }
        }
        /// <summary>Computes and applies the new Y-axis Facing angle while dragging the rotation gizmo or in Rotate Mode.</summary>
        void UpdateRotationFromMouse(Point p)
        {
            if (Selected == null || !TryCoordsOf(Selected, out float ox, out float oy, out float oz)) return;
            float planeY = View3D ? oy + GetRotRingHeightOffset(Selected) : oy;
            if (!TryWorldAt(p, planeY, out float wx, out float wz)) return;
            float deg = (float)(Math.Atan2(wx - ox, wz - oz) * 180.0 / Math.PI);
            if (deg < 0f) deg += 360f;
            if (Snapping || (ModifierKeys & Keys.Shift) != 0)
                deg = (float)(Math.Round(deg / 15.0) * 15.0) % 360f;
            else
                deg = (float)Math.Round(deg, 1) % 360f;
            CaptureUndoOnce();
            if (SetFacingOf(Selected, deg))
            {
                dragMoved = true;
                Moving?.Invoke();
                Invalidate();
            }
        }
        /// <summary>Draws the alpha-shape traced from LndRoute.rel inside the 3D orbit view.</summary>
        void DrawRouteShape3D(Graphics g, Cam3D cam, float ylo, float yhi)
        {
            if (Map == null || Map.Route.Count < 2) return;
            var shape = Map.GetRouteShape();
            if (shape.Tris.Count == 0 && shape.Connectors.Count == 0) return;
            float liftY = ShowFloorCollision ? 1.5f : 0f;
            var draw = new List<DrawTri3D>(shape.Tris.Count);
            Color defFill = Color.FromArgb(115, 95, 200, 210);
            Color meshLine = HeightDetection ? Color.FromArgb(44, 255, 255, 255) : Color.FromArgb(52, 130, 235, 245);
            foreach (var tri in shape.Tris)
            {
                if (!Project3D(cam, tri.A.X, tri.A.Y + liftY, tri.A.Z, out var pa, out float da)) continue;
                if (!Project3D(cam, tri.B.X, tri.B.Y + liftY, tri.B.Z, out var pb, out float db)) continue;
                if (!Project3D(cam, tri.C.X, tri.C.Y + liftY, tri.C.Z, out var pc, out float dc)) continue;
                Color fill = HeightDetection
                    ? Color.FromArgb(148, MapData.HeatColor((tri.A.Y + tri.B.Y + tri.C.Y) / 3f, ylo, yhi))
                    : defFill;
                draw.Add(new DrawTri3D { Ax = pa.X, Ay = pa.Y, Bx = pb.X, By = pb.Y, Cx = pc.X, Cy = pc.Y, Depth = (da + db + dc) / 3f, Fill = fill, Stroke = meshLine });
            }
            draw.Sort((u, v) => v.Depth.CompareTo(u.Depth));
            var poly = new PointF[3];
            using (var br = new SolidBrush(defFill))
            using (var pen = new Pen(meshLine, 0.75f))
            {
                for (int i = 0; i < draw.Count; i++)
                {
                    var dt = draw[i];
                    poly[0].X = dt.Ax; poly[0].Y = dt.Ay;
                    poly[1].X = dt.Bx; poly[1].Y = dt.By;
                    poly[2].X = dt.Cx; poly[2].Y = dt.Cy;
                    br.Color = dt.Fill;
                    g.FillPolygon(br, poly);
                    g.DrawPolygon(pen, poly);
                }
            }
            using (var tracePen = new Pen(HeightDetection ? Color.FromArgb(230, 255, 255, 255) : Color.FromArgb(240, 110, 235, 245), 1.9f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                foreach (var edge in shape.Outline)
                    if (Project3D(cam, edge.A.X, edge.A.Y + liftY + 0.5f, edge.A.Z, out var pa, out _) && Project3D(cam, edge.B.X, edge.B.Y + liftY + 0.5f, edge.B.Z, out var pb, out _))
                        g.DrawLine(tracePen, pa, pb);
            }
            if (shape.Connectors.Count > 0)
            {
                using (var linkPen = new Pen(HeightDetection ? Color.FromArgb(215, 255, 255, 255) : Color.FromArgb(225, 110, 235, 245), 1.6f) { DashStyle = DashStyle.Dash, StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    foreach (var edge in shape.Connectors)
                        if (Project3D(cam, edge.A.X, edge.A.Y + liftY + 0.5f, edge.A.Z, out var pa, out _) && Project3D(cam, edge.B.X, edge.B.Y + liftY + 0.5f, edge.B.Z, out var pb, out _))
                            g.DrawLine(linkPen, pa, pb);
                }
            }
        }
        static void DrawCircle3D(Graphics g, Cam3D cam, float x, float y, float z, float radius, Pen pen, int segs = 28)
        {
            PointF? prev = null;
            for (int i = 0; i <= segs; i++)
            {
                double a = i * Math.PI * 2.0 / segs;
                if (Project3D(cam, x + (float)Math.Cos(a) * radius, y, z + (float)Math.Sin(a) * radius, out var pt, out _))
                {
                    if (prev.HasValue) g.DrawLine(pen, prev.Value, pt);
                    prev = pt;
                }
                else prev = null;
            }
        }
        static void DrawArc3D(Graphics g, Cam3D cam, float x0, float y0, float z0, float x1, float y1, float z1, Pen pen)
        {
            PointF? prev = null;
            const int steps = 16;
            for (int i = 0; i <= steps; i++)
            {
                float t = i / (float)steps;
                float lx = x0 + (x1 - x0) * t, lz = z0 + (z1 - z0) * t;
                float ly = y0 + (y1 - y0) * t + (float)Math.Sin(t * Math.PI) * 55f;
                if (Project3D(cam, lx, ly, lz, out var pt, out _))
                {
                    if (prev.HasValue) g.DrawLine(pen, prev.Value, pt);
                    prev = pt;
                }
                else prev = null;
            }
        }
        void Marker3D(Graphics g, Cam3D cam, float x, float y, float z, float facing, Color col, string label, bool sel, float r, bool square = false, bool locked = false)
        {
            if (!Project3D(cam, x, y + 4f, z, out var p, out _)) return;
            if (Project3D(cam, x, y, z, out var bpt, out _) && Project3D(cam, x, y + 14f, z, out var tpt, out _))
                using (var stem = new Pen(Color.FromArgb(115, 255, 255, 255), 1.2f)) g.DrawLine(stem, bpt, tpt);
            using (var b = new SolidBrush(col))
            {
                if (square) g.FillRectangle(b, p.X - r, p.Y - r, r * 2, r * 2); else g.FillEllipse(b, p.X - r, p.Y - r, r * 2, r * 2);
            }
            double a = facing * Math.PI / 180;
            if (Project3D(cam, x + (float)Math.Sin(a) * 18f, y + 4f, z + (float)Math.Cos(a) * 18f, out var fp, out _))
                using (var pen = new Pen(Color.Black, 2f)) g.DrawLine(pen, p, fp);
            if (sel) using (var pen = new Pen(Color.White, 2f)) g.DrawEllipse(pen, p.X - r - 3, p.Y - r - 3, r * 2 + 6, r * 2 + 6);
            TextOut(g, (locked ? LockBadge : "") + label, p.X + r + 3, p.Y - 7, 8f);
        }
        /// <summary>Depth-sorts and draws all placed mission or lobby entities, wake/walk circles, laser fences, and key links in 3D.</summary>
        void DrawObjects3D(Graphics g, Cam3D cam)
        {
            if (Mission != null && BlockNumber > 0 && BlockNumber <= Mission.Blocks.Count)
            {
                var b = Mission.Blocks[BlockNumber - 1];
                if (!(b.X == 0 && b.Y == 0 && b.Z == 0 && b.SpawnFrom.StartsWith("not found")))
                    Marker3D(g, cam, b.X, b.Y, b.Z, b.Facing, Color.FromArgb(80, 220, 255), "Player spawn", b == Selected, 9, locked: IsItemLocked(b));
            }
            if (Mission != null && BlockNumber == 0 && Mission.NewCounter.Use && Mission.NewCounter.Place == LobbyPlace)
                Marker3D(g, cam, Mission.NewCounter.X, Mission.NewCounter.Y, Mission.NewCounter.Z, Mission.NewCounter.Facing, Color.FromArgb(255, 160, 60), "Counter " + Mission.NewCounter.Number, Selected == Mission.NewCounter, 9, locked: IsItemLocked(Mission.NewCounter));
            var ordered = new List<(Placed Thing, float Depth)>();
            foreach (var t in Things())
                if (Project3D(cam, t.X, t.Y + 3f, t.Z, out _, out float d)) ordered.Add((t, d));
            ordered.Sort((u, v) => v.Depth.CompareTo(u.Depth));
            foreach (var item in ordered)
            {
                var t = item.Thing;
                bool sel = t == Selected;
                bool lck = IsItemLocked(t);
                switch (t)
                {
                    case EnemyGroup eg:
                        {
                            using (var wake = new Pen(Color.FromArgb(150, 255, 80, 80), 1.5f) { DashStyle = DashStyle.Dash })
                                DrawCircle3D(g, cam, eg.X, eg.Y + 1.5f, eg.Z, eg.Wake, wake);
                            using (var walk = new Pen(Color.FromArgb(110, 255, 200, 80), 1f))
                                DrawCircle3D(g, cam, eg.X, eg.Y + 1.5f, eg.Z, eg.Walk, walk);
                            Marker3D(g, cam, eg.X, eg.Y, eg.Z, eg.Facing, Color.FromArgb(240, 70, 70), eg.Id + " (" + eg.Enemies.Sum(x => x.Count) + eg.SequenceLabel + ")" + (eg.FromBox.Length > 0 ? " from box " + eg.FromBox : ""), sel, 8, locked: lck);
                            var from = Mission.Boxes.FirstOrDefault(b => b.Block == eg.Block && b.Id == eg.FromBox);
                            if (from != null && Project3D(cam, from.X, from.Y + 4f, from.Z, out var fp, out _) && Project3D(cam, eg.X, eg.Y + 4f, eg.Z, out var ep, out _))
                                using (var pen = new Pen(Color.FromArgb(200, 240, 70, 70), 1.5f) { DashStyle = DashStyle.Dot }) g.DrawLine(pen, fp, ep);
                        }
                        break;
                    case BoxSpot bx:
                        {
                            float labelY = ShowBoxModels ? bx.Y + (Map != null ? Map.GetBoxMesh(bx.Model).Height * 0.75f : 14f) : bx.Y + 3f;
                            if (Project3D(cam, bx.X, labelY, bx.Z, out var bp, out _))
                            {
                                if (!ShowBoxModels)
                                {
                                    using (var br = new SolidBrush(Color.FromArgb(230, 190, 80))) g.FillRectangle(br, bp.X - 5, bp.Y - 5, 10, 10);
                                    if (sel) g.DrawRectangle(Pens.White, bp.X - 7, bp.Y - 7, 14, 14);
                                }
                                else if (sel)
                                {
                                    using (var pen = new Pen(Color.White, 2f)) g.DrawEllipse(pen, bp.X - 11, bp.Y - 11, 22, 22);
                                }
                                if (camDist < 1200f || sel) TextOut(g, (lck ? LockBadge : "") + bx.Id, bp.X + 8, bp.Y - 7, 7.5f);
                                else if (lck) TextOut(g, LockBadge.Trim(), bp.X + 6, bp.Y - 7, 7.5f);
                            }
                        }
                        break;
                    case DoorSpot d:
                        {
                            var col = d.Kind == "next" ? Color.FromArgb(90, 230, 120) : d.Kind == "back" ? Color.FromArgb(150, 200, 150) : d.Kind == "end" ? Color.FromArgb(80, 255, 200)
                                : d.Kind == "start" ? Color.FromArgb(200, 200, 90) : d.Kind == "warp" ? Color.FromArgb(240, 220, 60) : Color.FromArgb(200, 140, 255);
                            Marker3D(g, cam, d.X, d.Y, d.Z, d.Facing, col, d.Label, sel, 8, square: true, locked: lck);
                            if (d.Kind == "warp" && !(d.ArriveX == 0 && d.ArriveZ == 0))
                                using (var pen = new Pen(col, 1.6f) { DashStyle = DashStyle.Dash }) DrawArc3D(g, cam, d.X, d.Y + 4f, d.Z, d.ArriveX, d.ArriveY + 4f, d.ArriveZ, pen);
                        }
                        break;
                    case KeySpot k:
                        {
                            var kc = k.Number == 0 ? Color.FromArgb(255, 70, 70) : k.Number == 1 ? Color.FromArgb(80, 160, 255) : Color.FromArgb(255, 220, 60);
                            if (Project3D(cam, k.X, k.Y + 5f, k.Z, out var kp, out _))
                            {
                                using (var br = new SolidBrush(kc)) g.FillPolygon(br, new[] { new PointF(kp.X, kp.Y - 9), new PointF(kp.X + 7, kp.Y), new PointF(kp.X, kp.Y + 9), new PointF(kp.X - 7, kp.Y) });
                                if (sel) using (var pen = new Pen(Color.White, 2)) g.DrawEllipse(pen, kp.X - 12, kp.Y - 12, 24, 24);
                                TextOut(g, (lck ? LockBadge : "") + k.Label, kp.X + 10, kp.Y - 7, 8f);
                                Placed link = k.Appears == KeyAppears.WhenItsFightIsDefeated ? (Placed)Mission.Enemies.FirstOrDefault(o => o.Block == k.Block && o.Id == k.Fight)
                                    : k.Appears == KeyAppears.WhenItsBoxBreaks ? Mission.Boxes.FirstOrDefault(o => o.Block == k.Block && o.Id == k.Box) : null;
                                if (link != null && Project3D(cam, link.X, link.Y + 4f, link.Z, out var lp, out _))
                                    using (var pen = new Pen(kc, 1.5f) { DashStyle = DashStyle.Dot }) g.DrawLine(pen, lp, kp);
                                foreach (var dr in Mission.Doors.Where(o => o.Block == k.Block && o.Kind == "door" && o.OpensWithKey == k.Number))
                                    if (Project3D(cam, dr.X, dr.Y + 4f, dr.Z, out var dp, out _))
                                        using (var pen = new Pen(kc, 1f) { DashStyle = DashStyle.Dash }) g.DrawLine(pen, kp, dp);
                                foreach (var fn in Mission.Fences.Where(o => o.Block == k.Block && o.OpensWithKey == k.Number))
                                    if (Project3D(cam, fn.Terminal.X, fn.Terminal.Y + 4f, fn.Terminal.Z, out var ktp, out _))
                                        using (var pen = new Pen(kc, 1f) { DashStyle = DashStyle.Dash }) g.DrawLine(pen, kp, ktp);
                            }
                        }
                        break;
                    case Npc n:
                        Marker3D(g, cam, n.X, n.Y, n.Z, n.Facing, Color.FromArgb(255, 130, 200), "NPC " + n.Model, sel, 8, locked: lck);
                        break;
                    case LobbyNpc ln:
                        Marker3D(g, cam, ln.X, ln.Y, ln.Z, ln.Facing, Color.FromArgb(255, 130, 200), ln.Label, sel, 8, locked: lck);
                        break;
                    case LobbyCounter lc:
                        Marker3D(g, cam, lc.X, lc.Y, lc.Z, lc.Facing, Color.FromArgb(255, 160, 60), lc.Label, sel, 9, square: true, locked: lck);
                        break;
                    case ServerCounter sc:
                        Marker3D(g, cam, sc.X, sc.Y, sc.Z, sc.Facing, Color.FromArgb(230, 120, 40), sc.Label, sel, 9, square: true, locked: lck);
                        break;
                    case ShopClerk ck:
                        Marker3D(g, cam, ck.X, ck.Y, ck.Z, ck.Facing, Color.FromArgb(90, 200, 255), ck.Label, sel, 8, locked: lck);
                        break;
                    case WarpExit we:
                        using (var pen = new Pen(Color.FromArgb(200, 255, 220, 60), 2f) { DashStyle = DashStyle.Dash })
                            DrawCircle3D(g, cam, we.X, we.Y, we.Z, we.Radius, pen);
                        Marker3D(g, cam, we.X, we.Y, we.Z, 0, Color.FromArgb(255, 220, 60), we.Label, sel, 7, square: true, locked: lck);
                        if (we.Arrival.Place == we.Place)
                            using (var pen = new Pen(Color.FromArgb(170, 120, 255, 120), 1.5f) { DashStyle = DashStyle.Dot })
                                DrawArc3D(g, cam, we.X, we.Y, we.Z, we.Arrival.X, we.Arrival.Y, we.Arrival.Z, pen);
                        break;
                    case WarpArrival wa:
                        Marker3D(g, cam, wa.X, wa.Y, wa.Z, wa.Facing, Color.FromArgb(120, 255, 120), wa.Label, sel, 7, locked: lck);
                        break;
                    case LiftArrival la:      // a lift's arrival (added 2026-12-21)
                        Marker3D(g, cam, la.X, la.Y, la.Z, la.Facing, Color.FromArgb(120, 255, 200), la.Label, sel, 7, locked: lck);
                        break;
                    case TransporterCube tc:
                        Marker3D(g, cam, tc.X, tc.Y, tc.Z, tc.Facing, Color.FromArgb(60, 220, 200), tc.Label, sel, 8, square: true, locked: lck);
                        break;
                    case GrinderStation gs:
                        Marker3D(g, cam, gs.X, gs.Y, gs.Z, gs.Facing, Color.FromArgb(190, 120, 255), gs.Label, sel, 8, locked: lck);
                        break;
                    case MissionMark mm:
                        Marker3D(g, cam, mm.X, mm.Y, mm.Z, mm.Facing, Color.FromArgb(150, 150, 150), mm.Label, sel, 7, square: mm.What.StartsWith("Counter"), locked: lck);
                        break;
                    case FenceSpot fs:
                        {
                            if (Project3D(cam, fs.X, fs.Y, fs.Z, out var a0, out _) && Project3D(cam, fs.EndX, fs.EndY, fs.EndZ, out var b0, out _)
                                && Project3D(cam, fs.X, fs.Y + 28f, fs.Z, out var a1, out _) && Project3D(cam, fs.EndX, fs.EndY + 28f, fs.EndZ, out var b1, out _))
                            {
                                using (var wallBr = new SolidBrush(Color.FromArgb(95, 255, 50, 50))) g.FillPolygon(wallBr, new[] { a0, b0, b1, a1 });
                                using (var beam = new Pen(Color.FromArgb(255, 95, 95), 2f)) { g.DrawLine(beam, a0, b0); g.DrawLine(beam, a1, b1); }
                                using (var postPen = new Pen(Color.Gainsboro, 3f)) { g.DrawLine(postPen, a0, a1); g.DrawLine(postPen, b0, b1); }
                                if (sel || Selected == fs.End || Selected == fs.Terminal) using (var pen = new Pen(Color.White, 2)) { g.DrawEllipse(pen, a0.X - 9, a0.Y - 9, 18, 18); g.DrawEllipse(pen, b0.X - 9, b0.Y - 9, 18, 18); }
                                TextOut(g, (lck ? LockBadge : "") + fs.Label, (a1.X + b1.X) / 2f + 6f, (a1.Y + b1.Y) / 2f, 8f);
                                var fc = fs.OpensWithKey == 0 ? Color.FromArgb(255, 70, 70) : fs.OpensWithKey == 1 ? Color.FromArgb(80, 160, 255) : Color.FromArgb(255, 220, 60);
                                if (Project3D(cam, fs.Terminal.X, fs.Terminal.Y + 4f, fs.Terminal.Z, out var ftp, out _))
                                    using (var pen = new Pen(fc, 1.5f) { DashStyle = DashStyle.Dot }) g.DrawLine(pen, ftp, new PointF((a0.X + b0.X) / 2f, (a0.Y + b0.Y) / 2f));
                            }
                        }
                        break;
                    case TerminalSpot ts:
                        Marker3D(g, cam, ts.X, ts.Y, ts.Z, ts.Facing, Color.FromArgb(120, 220, 255), ts.Label, sel, 7, square: true, locked: lck);
                        break;
                    case ThingSpot th:
                        var thc = th.Kind == "checkpoint" ? Color.FromArgb(255, 160, 40) : th.Kind == "heal" ? Color.FromArgb(90, 230, 120) : th.Kind == "pp" ? Color.FromArgb(90, 200, 255) : Color.FromArgb(150, 200, 120);
                        Marker3D(g, cam, th.X, th.Y, th.Z, th.Facing, thc, th.Label, sel, th.Kind == "scenery" ? 5 : 7, square: th.Kind != "scenery", locked: lck);
                        break;
                    case ModelSpot mo:      // an imported model (added 2026-12-22)
                        DrawModelSpot3DMarker(g, cam, mo, sel, lck);
                        break;
                }
            }
        }
        /// <summary>Draws the RGB XYZ orientation triad in the bottom-left corner of the 3D viewport.</summary>
        void DrawAxisGizmo3D(Graphics g, Cam3D cam)
        {
            if (Width < 160 || Height < 160) return;
            float gx = 44f, gy = Height - 62f, len = 24f;
            using (var bg = new SolidBrush(Color.FromArgb(195, 24, 24, 30)))
            using (var border = new Pen(Color.FromArgb(70, 70, 85), 1f))
            {
                g.FillEllipse(bg, gx - 32f, gy - 32f, 64f, 64f);
                g.DrawEllipse(border, gx - 32f, gy - 32f, 64f, 64f);
            }
            var axes = new[]
            {
                (Label: "X", Color: CoordColorX, Vx: cam.Rx, Vy: cam.Ux, Vz: cam.Fx),
                (Label: "Y", Color: CoordColorY, Vx: 0f, Vy: cam.Uy, Vz: cam.Fy),
                (Label: "Z", Color: CoordColorZ, Vx: cam.Rz, Vy: cam.Uz, Vz: cam.Fz)
            };
            Array.Sort(axes, (a, b) => b.Vz.CompareTo(a.Vz));
            foreach (var ax in axes)
            {
                float ex = gx + ax.Vx * len, ey = gy - ax.Vy * len;
                using (var pen = new Pen(ax.Color, 2f)) g.DrawLine(pen, gx, gy, ex, ey);
                ColoredText(g, ax.Label, ex + (ax.Vx >= 0 ? 2f : -10f), ey + (ax.Vy >= 0 ? -12f : 1f), 8f, ax.Color, bold: true);
            }
        }
        static float DistToSegment2D(float px, float py, float ax, float ay, float bx, float by)
        {
            float vx = bx - ax, vy = by - ay;
            float len2 = vx * vx + vy * vy;
            if (len2 < 1e-6f) return (float)Math.Sqrt((px - ax) * (px - ax) + (py - ay) * (py - ay));
            float t = Math.Max(0f, Math.Min(1f, ((px - ax) * vx + (py - ay) * vy) / len2));
            float dx = px - (ax + t * vx), dy = py - (ay + t * vy);
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }
        /// <summary>Finds the nearest floor, route-shape, or wall collision line segment under the cursor for Snapping.</summary>
        MapData.SnapLine? FindSnapLine(Point p)
        {
            if (!Snapping || Map == null) return null;
            var cam = View3D ? MakeCam3D() : default(Cam3D);
            MapData.SnapLine? best = null;
            float bestScore = 15f;
            float bestDepth = float.MaxValue;
            void TestEdge(MapData.SnapLine ln, float penalty)
            {
                PointF pa, pb;
                float depth = 0f;
                if (View3D)
                {
                    if (!Project3D(cam, ln.A.X, ln.A.Y, ln.A.Z, out pa, out float da)) return;
                    if (!Project3D(cam, ln.B.X, ln.B.Y, ln.B.Z, out pb, out float db)) return;
                    depth = (da + db) * 0.5f;
                }
                else
                {
                    pa = Screen(ln.A.X, ln.A.Z);
                    pb = Screen(ln.B.X, ln.B.Z);
                }
                if (Math.Max(pa.X, pb.X) < p.X - 20f || Math.Min(pa.X, pb.X) > p.X + 20f ||
                    Math.Max(pa.Y, pb.Y) < p.Y - 20f || Math.Min(pa.Y, pb.Y) > p.Y + 20f) return;
                float d = DistToSegment2D(p.X, p.Y, pa.X, pa.Y, pb.X, pb.Y);
                if (d > 14f) return;
                float score = d + penalty;
                if (score < bestScore - 1.5f || (Math.Abs(score - bestScore) <= 1.5f && depth < bestDepth))
                {
                    bestScore = score;
                    bestDepth = depth;
                    best = ln;
                }
            }
            if (Map.Tris.Count > 0 && (ShowFloorCollision || !ShowRouteShape))
                foreach (var ln in Map.GetFloorLines()) TestEdge(ln, 0f);
            if (ShowRouteShape && Map.Route.Count >= 2)
            {
                var rs = Map.GetRouteShape();
                float Clean(float v) => Math.Abs(v) < 1e-4f ? 0f : v;
                foreach (var e in rs.Outline)
                    TestEdge(new MapData.SnapLine { A = e.A, B = e.B, Mid = new MapData.Vector3(Clean((e.A.X + e.B.X) * 0.5f), (e.A.Y + e.B.Y) * 0.5f, Clean((e.A.Z + e.B.Z) * 0.5f)), IsFloor = true }, 0.4f);
                foreach (var e in rs.Connectors)
                    TestEdge(new MapData.SnapLine { A = e.A, B = e.B, Mid = new MapData.Vector3(Clean((e.A.X + e.B.X) * 0.5f), (e.A.Y + e.B.Y) * 0.5f, Clean((e.A.Z + e.B.Z) * 0.5f)), IsFloor = true }, 0.4f);
            }
            if (Map.Tris.Count > 0 && ShowWallCollision)
                foreach (var ln in Map.GetWallLines()) TestEdge(ln, 3.0f);
            return best;
        }
        /// <summary>Highlights the hovered snap line in yellow with a center diamond and XZ/XYZ snap tooltip.</summary>
        void DrawSnapOverlay(Graphics g, Cam3D? camOpt)
        {
            if (Map == null) return;
            // In 2D Sky View, show subtle floor vertex edge guides near the cursor so lines are easy to target
            if (!camOpt.HasValue && ShowFloorCollision && Map.Tris.Count > 0 && hoverX.HasValue)
            {
                using (var guidePen = new Pen(Color.FromArgb(62, 255, 255, 255), 1f))
                {
                    foreach (var ln in Map.GetFloorLines())
                    {
                        var pm = Screen(ln.Mid.X, ln.Mid.Z);
                        float dx = pm.X - mousePos.X, dy = pm.Y - mousePos.Y;
                        if (dx * dx + dy * dy > 140f * 140f) continue;
                        g.DrawLine(guidePen, Screen(ln.A.X, ln.A.Z), Screen(ln.B.X, ln.B.Z));
                    }
                }
            }
            if (!hoveredSnap.HasValue) return;
            var snap = hoveredSnap.Value;
            PointF pa, pb, pmid;
            if (camOpt.HasValue)
            {
                var cam = camOpt.Value;
                if (!Project3D(cam, snap.A.X, snap.A.Y + 0.8f, snap.A.Z, out pa, out _)) return;
                if (!Project3D(cam, snap.B.X, snap.B.Y + 0.8f, snap.B.Z, out pb, out _)) return;
                if (!Project3D(cam, snap.Mid.X, snap.Mid.Y + 0.8f, snap.Mid.Z, out pmid, out _)) return;
            }
            else
            {
                pa = Screen(snap.A.X, snap.A.Z);
                pb = Screen(snap.B.X, snap.B.Z);
                pmid = Screen(snap.Mid.X, snap.Mid.Z);
            }
            using (var backPen = new Pen(Color.FromArgb(215, 0, 0, 0), 5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var hiPen = new Pen(Color.FromArgb(255, 230, 0), 2.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var dotBr = new SolidBrush(Color.FromArgb(255, 230, 0)))
            {
                g.DrawLine(backPen, pa, pb);
                g.DrawLine(hiPen, pa, pb);
                g.FillEllipse(dotBr, pa.X - 3f, pa.Y - 3f, 6f, 6f);
                g.FillEllipse(dotBr, pb.X - 3f, pb.Y - 3f, 6f, 6f);
            }
            var diamond = new[]
            {
                new PointF(pmid.X, pmid.Y - 6f),
                new PointF(pmid.X + 6f, pmid.Y),
                new PointF(pmid.X, pmid.Y + 6f),
                new PointF(pmid.X - 6f, pmid.Y)
            };
            g.FillPolygon(Brushes.White, diamond);
            using (var pen = new Pen(Color.Black, 1.5f)) g.DrawPolygon(pen, diamond);
            string tag = SnapHeight
                ? "Snap XYZ center (Y: " + MapData.NormalizeY(snap.Mid.Y).ToString("0.00") + ")"
                : "Snap XZ center (Y kept)";
            ColoredText(g, tag, pmid.X + 10f, pmid.Y - 12f, 8.2f, Color.FromArgb(255, 230, 0), bold: true);
        }
        /// <summary>Snaps the target entity's XZ (and Y if <see cref="SnapHeight"/> is enabled) onto the midpoint of a collision line.</summary>
        bool ApplySnap(object target, MapData.SnapLine line, bool fireNotice)
        {
            if (target == null || target is LobbyThing lt && lt.Fixed) return false;
            if (IsItemLocked(target)) { LockedAttempt?.Invoke(target); return false; }
            float mx = line.Mid.X, my = MapData.NormalizeY(line.Mid.Y), mz = line.Mid.Z;
            float keptY = 0f;
            switch (target)
            {
                case WarpExit we:
                    we.X = mx; we.Z = mz;
                    if (SnapHeight) { we.Y = my; we.LowestHeight = my - 10f; }
                    keptY = we.Y;
                    break;
                case Placed p:
                    p.X = mx; p.Z = mz;
                    if (SnapHeight) p.Y = my;
                    keptY = p.Y;
                    break;
                case Block b:
                    b.X = mx; b.Z = mz;
                    if (SnapHeight) b.Y = my;
                    b.SpawnFrom = "snapped on the sky view";
                    keptY = b.Y;
                    break;
                case NewCounter c:
                    c.X = mx; c.Z = mz;
                    if (SnapHeight) c.Y = my;
                    keptY = c.Y;
                    break;
                case FenceEnd fe when fe.Fence != null:
                    fe.Fence.EndX = mx; fe.Fence.EndZ = mz;
                    if (SnapHeight) fe.Fence.EndY = my;
                    keptY = fe.Fence.EndY;
                    break;
                default:
                    return false;
            }
            if (fireNotice)
            {
                string msg = SnapHeight
                    ? "Snapped to line center (X: " + mx.ToString("0.00") + ", Y: " + keptY.ToString("0.00") + ", Z: " + mz.ToString("0.00") + ")."
                    : "Snapped to line center (X: " + mx.ToString("0.00") + ", Z: " + mz.ToString("0.00") + "; Y kept at " + keptY.ToString("0.00") + ").";
                Snapped?.Invoke(msg);
            }
            return true;
        }
        /// <summary>Draws the filled concave route polygon and outline traced from LndRoute.rel in 2D Sky View.</summary>
        void DrawRouteShape(Graphics g)
        {
            if (Map == null || Map.Route.Count < 2) return;
            var shape = Map.GetRouteShape();
            if (shape.Tris.Count == 0 && shape.Connectors.Count == 0) return;
            float ylo = Map.MinY == float.MaxValue ? Map.Route.Min(r => r.Y) : Map.MinY;
            float yhi = Map.MaxY == float.MinValue ? Map.Route.Max(r => r.Y) : Map.MaxY;
            using (var defaultFill = new SolidBrush(Color.FromArgb(108, 95, 200, 210)))
            using (var meshPen = new Pen(HeightDetection ? Color.FromArgb(36, 255, 255, 255) : Color.FromArgb(42, 130, 235, 245), 0.75f))
            {
                foreach (var tri in shape.Tris)
                {
                    var pts = new[] { Screen(tri.A.X, tri.A.Z), Screen(tri.B.X, tri.B.Z), Screen(tri.C.X, tri.C.Z) };
                    if (HeightDetection)
                    {
                        float midY = (tri.A.Y + tri.B.Y + tri.C.Y) / 3f;
                        var hc = MapData.HeatColor(midY, ylo, yhi);
                        using (var br = new SolidBrush(Color.FromArgb(150, hc))) g.FillPolygon(br, pts);
                    }
                    else
                    {
                        g.FillPolygon(defaultFill, pts);
                    }
                    g.DrawPolygon(meshPen, pts);
                }
            }
            using (var tracePen = new Pen(HeightDetection ? Color.FromArgb(225, 255, 255, 255) : Color.FromArgb(235, 110, 235, 245), 1.9f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                foreach (var edge in shape.Outline)
                    g.DrawLine(tracePen, Screen(edge.A.X, edge.A.Z), Screen(edge.B.X, edge.B.Z));
            }
            if (shape.Connectors.Count > 0)
            {
                using (var linkPen = new Pen(HeightDetection ? Color.FromArgb(210, 255, 255, 255) : Color.FromArgb(220, 110, 235, 245), 1.6f) { DashStyle = DashStyle.Dash, StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    foreach (var edge in shape.Connectors)
                        g.DrawLine(linkPen, Screen(edge.A.X, edge.A.Z), Screen(edge.B.X, edge.B.Z));
                }
            }
        }
        /// <summary>Draws the vertical color scale legend in the top-right corner when Height Detection is active.</summary>
        void DrawHeightLegend(Graphics g)
        {
            if (Map == null || Width < 220 || Height < 200) return;
            float ylo = Map.MinY == float.MaxValue ? -24f : Math.Min(Map.MinY, -1f);
            float yhi = Map.MaxY == float.MinValue ? 24f : Math.Max(Map.MaxY, 1f);
            int panelW = 118, panelH = 152;
            int px = Width - panelW - 10, py = 10;
            using (var bg = new SolidBrush(Color.FromArgb(228, 28, 28, 34)))
            using (var border = new Pen(Color.FromArgb(70, 70, 85), 1f))
            {
                g.FillRectangle(bg, px, py, panelW, panelH);
                g.DrawRectangle(border, px, py, panelW, panelH);
            }
            TextOut(g, "Height Detection", px + 7, py + 5, 8f);
            int barX = px + 10, barY = py + 24, barW = 14, barH = 114;
            for (int row = 0; row < barH; row++)
            {
                float yVal = yhi - (yhi - ylo) * (row / (float)Math.Max(1, barH - 1));
                using (var pen = new Pen(MapData.HeatColor(yVal, ylo, yhi))) g.DrawLine(pen, barX, barY + row, barX + barW, barY + row);
            }
            using (var border = new Pen(Color.FromArgb(140, 255, 255, 255), 1f)) g.DrawRectangle(border, barX, barY, barW, barH);
            float span = Math.Max(1f, yhi - ylo);
            float zeroPos = barY + Math.Max(0f, Math.Min(1f, (yhi - 0f) / span)) * barH;
            using (var zp = new Pen(Color.White, 2f)) g.DrawLine(zp, barX - 2, zeroPos, barX + barW + 2, zeroPos);
            if (hoverY.HasValue)
            {
                float curPos = barY + Math.Max(0f, Math.Min(1f, (yhi - hoverY.Value) / span)) * barH;
                using (var cp = new Pen(CoordColorY, 2f)) g.DrawLine(cp, barX - 4, curPos, barX + barW + 4, curPos);
            }
            int tx = barX + barW + 6;
            ColoredText(g, "+" + yhi.ToString("0") + " High", tx, barY - 2, 7.5f, Color.FromArgb(100, 180, 255));
            ColoredText(g, "0.0 Base", tx, Math.Max(barY + 14, Math.Min(barY + barH - 28, zeroPos - 6)), 7.5f, Color.FromArgb(80, 255, 80));
            ColoredText(g, ylo.ToString("0") + " Low", tx, barY + barH - 12, 7.5f, Color.FromArgb(255, 100, 100));
        }
        /// <summary>Draws the bottom status HUD strip showing map filename, active tool, and colored XYZ / Rot Y coordinates.</summary>
        void DrawBottomHud(Graphics g)
        {
            string modeNote = View3D ? "3D View (drag: orbit, Mid/Shift: pan, wheel: zoom, WASD/QE: move)" : "(+X right, +Z down)";
            string info = Map.File + "   " + (LobbyEdit != null ? "lobby " + LobbyEdit : BlockNumber > 0 ? "block " + BlockNumber : "lobby " + LobbyPlace) + "   tool: " + Tool + "   " + modeNote;
            float y = Height - 20;
            float x = 8;
            float cxVal, cyVal, czVal;
            bool hasSel = TryCoordsOf(Selected, out cxVal, out cyVal, out czVal);
            bool hasHover = !hasSel && hoverX.HasValue && hoverZ.HasValue;
            x += ColoredText(g, hasSel || hasHover ? info + "   |   " : info, x, y, 8.5f, Color.White);
            if (hasSel)
            {
                x += ColoredText(g, "X: " + cxVal.ToString("0.00") + "  ", x, y, 8.5f, CoordColorX, bold: true);
                x += ColoredText(g, "Y: " + cyVal.ToString("0.00") + "  ", x, y, 8.5f, CoordColorY, bold: true);
                x += ColoredText(g, "Z: " + czVal.ToString("0.00") + "  ", x, y, 8.5f, CoordColorZ, bold: true);
                if (TryFacingOf(Selected, out float selRot))
                    ColoredText(g, "Rot Y: " + selRot.ToString("0.0") + "°", x, y, 8.5f, RotationColor, bold: true);
            }
            else if (hasHover)
            {
                x += ColoredText(g, "X: " + hoverX.Value.ToString("0.00") + "  ", x, y, 8.5f, CoordColorX, bold: true);
                x += ColoredText(g, "Y: " + (hoverY.HasValue ? hoverY.Value.ToString("0.00") : "--") + "  ", x, y, 8.5f, CoordColorY, bold: true);
                ColoredText(g, "Z: " + hoverZ.Value.ToString("0.00"), x, y, 8.5f, CoordColorZ, bold: true);
            }
        }
        void Marker(Graphics g, float x, float z, float facing, Color col, string label, bool sel, float r, bool square = false, bool locked = false)
        {
            var p = Screen(x, z);
            using (var b = new SolidBrush(col))
            {
                if (square) g.FillRectangle(b, p.X - r, p.Y - r, r * 2, r * 2); else g.FillEllipse(b, p.X - r, p.Y - r, r * 2, r * 2);
            }
            double a = facing * Math.PI / 180;
            using (var pen = new Pen(Color.Black, 2)) g.DrawLine(pen, p.X, p.Y, p.X + (float)Math.Sin(a) * r * 1.6f, p.Y + (float)Math.Cos(a) * r * 1.6f);
            if (sel) using (var pen = new Pen(Color.White, 2)) g.DrawEllipse(pen, p.X - r - 3, p.Y - r - 3, r * 2 + 6, r * 2 + 6);
            TextOut(g, (locked ? LockBadge : "") + label, p.X + r + 3, p.Y - 7, 8f);
        }
        static void TextOut(Graphics g, string s, float x, float y, float size = 9.5f)
        {
            using (var f = new Font("Segoe UI", size))
            {
                g.DrawString(s, f, Brushes.Black, x + 1, y + 1);
                g.DrawString(s, f, Brushes.White, x, y);
            }
        }
        static float ColoredText(Graphics g, string s, float x, float y, float size, Color color, bool bold = false)
        {
            using (var f = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular))
            using (var br = new SolidBrush(color))
            using (var fmt = (StringFormat)StringFormat.GenericTypographic.Clone())
            {
                fmt.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
                g.DrawString(s, f, Brushes.Black, x + 1, y + 1, fmt);
                g.DrawString(s, f, br, x, y, fmt);
                return g.MeasureString(s, f, PointF.Empty, fmt).Width;
            }
        }
        /// <summary>Returns the closest selectable entity within 14px of the mouse cursor in 2D or 3D projection.</summary>
        object HitTest(Point p)
        {
            object best = null; float bestD = 14;
            var cam = View3D ? MakeCam3D() : default(Cam3D);
            void Try(object o, float x, float y, float z)
            {
                PointF s;
                if (View3D) { if (!Project3D(cam, x, y + 4f, z, out s, out _)) return; }
                else s = Screen(x, z);
                float d = (float)Math.Sqrt((s.X - p.X) * (s.X - p.X) + (s.Y - p.Y) * (s.Y - p.Y));
                if (d < bestD) { bestD = d; best = o; }
            }
            foreach (var t in Things()) Try(t, t.X, t.Y, t.Z);
            if (Mission != null && BlockNumber > 0) foreach (var f in Mission.Fences.Where(x => x.Block == BlockNumber)) Try(f.End, f.EndX, f.EndY, f.EndZ);
            if (Mission != null && BlockNumber > 0 && BlockNumber <= Mission.Blocks.Count) { var b = Mission.Blocks[BlockNumber - 1]; Try(b, b.X, b.Y, b.Z); }
            if (Mission != null && BlockNumber == 0 && Mission.NewCounter.Use && Mission.NewCounter.Place == LobbyPlace) Try(Mission.NewCounter, Mission.NewCounter.X, Mission.NewCounter.Y, Mission.NewCounter.Z);
            return best;
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            last = dragStart = mousePos = e.Location;
            camMoved = dragMoved = lockedDrag = lockedWarned = undoCapturedForGesture = false;
            pendingClickSnap = null;
            pendingSnapTarget = null;
            if (View3D)
            {
                bool shift = (ModifierKeys & Keys.Shift) != 0;
                if (e.Button == MouseButtons.Middle || (e.Button == MouseButtons.Right && shift)) { panning = true; return; }
                if (e.Button == MouseButtons.Right) { orbiting = true; return; }
                if (e.Button != MouseButtons.Left || Map == null) return;
                if (Tool == "select")
                {
                    if (RotateMode && !shift && Selected != null && TryFacingOf(Selected, out _))
                    {
                        rotating = true;
                        UpdateRotationFromMouse(e.Location);
                        return;
                    }
                    var hit = shift ? null : HitTest(e.Location);
                    if (hit != null)
                    {
                        Selected = hit;
                        bool canEdit = !(Selected is LobbyThing lt && lt.Fixed);
                        if (canEdit && IsItemLocked(Selected)) { dragging = false; lockedDrag = true; }
                        else dragging = canEdit;
                        Picked?.Invoke(Selected);
                    }
                    else
                    {
                        var snap = !shift && Snapping && Selected != null ? FindSnapLine(e.Location) : null;
                        if (snap.HasValue)
                        {
                            pendingClickSnap = snap;
                            pendingSnapTarget = Selected;
                            orbiting = true;       // dragging still orbits freely; a quick click snaps Selected onto the line center!
                        }
                        else
                        {
                            Selected = null;
                            Picked?.Invoke(null);
                            if (shift) panning = true; else orbiting = true;
                        }
                    }
                    Invalidate();
                    return;
                }
                float? near3 = Mission != null && BlockNumber > 0 && BlockNumber <= Mission.Blocks.Count ? Mission.Blocks[BlockNumber - 1].Y : (float?)null;
                if (!TryWorldAt(e.Location, near3 ?? cy, out float wx3, out float wz3)) return;
                if (Tool == "fence") { fenceFrom = new PointF(wx3, wz3); fenceTo = e.Location; Invalidate(); return; }
                float y3 = MapData.NormalizeY(Map.Ground(wx3, wz3, near3) ?? near3 ?? 0f);
                Placed?.Invoke(wx3, y3, wz3);
                Invalidate();
                return;
            }
            if (e.Button == MouseButtons.Right || e.Button == MouseButtons.Middle) { panning = true; return; }
            if (e.Button != MouseButtons.Left || Map == null) return;
            if (Tool == "select")
            {
                if (RotateMode && Selected != null && TryFacingOf(Selected, out _))
                {
                    rotating = true;
                    UpdateRotationFromMouse(e.Location);
                    return;
                }
                var hit = HitTest(e.Location);
                if (hit != null)
                {
                    Selected = hit;
                    bool canEdit = !(Selected is LobbyThing lt && lt.Fixed);       // a mission's own counter or NPC moves in the Mission editor
                    if (canEdit && IsItemLocked(Selected)) { dragging = false; lockedDrag = true; }
                    else dragging = canEdit;
                    Picked?.Invoke(Selected);
                }
                else
                {
                    var snap = Snapping && Selected != null ? FindSnapLine(e.Location) : null;
                    if (snap.HasValue)
                    {
                        pendingClickSnap = snap;
                        pendingSnapTarget = Selected;
                    }
                    else
                    {
                        Selected = null;
                        Picked?.Invoke(null);
                    }
                }
                Invalidate();
                return;
            }
            var w = World(e.Location);
            if (Tool == "fence") { fenceFrom = new PointF(w.X, w.Z); fenceTo = e.Location; Invalidate(); return; }      // drag to post B
            float? near = Mission != null && BlockNumber > 0 && BlockNumber <= Mission.Blocks.Count ? Mission.Blocks[BlockNumber - 1].Y : (float?)null;
            float y = MapData.NormalizeY(Map.Ground(w.X, w.Z, near) ?? near ?? 0f);
            Placed?.Invoke(w.X, y, w.Z);
            Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            mousePos = e.Location;
            if (rotating) { UpdateRotationFromMouse(e.Location); return; }
            if (orbiting)
            {
                int odx = e.X - dragStart.X, ody = e.Y - dragStart.Y;
                if (odx * odx + ody * ody > 16) { camMoved = true; pendingClickSnap = null; }
                camYaw -= (e.X - last.X) * 0.008f;
                camPitch = Math.Max(0.10f, Math.Min(1.54f, camPitch + (e.Y - last.Y) * 0.008f));
                last = e.Location;
                Invalidate();
                return;
            }
            if (panning)
            {
                int pdx = e.X - dragStart.X, pdy = e.Y - dragStart.Y;
                if (pdx * pdx + pdy * pdy > 16) { camMoved = true; pendingClickSnap = null; }
                if (View3D)
                {
                    var cam = MakeCam3D();
                    float scale = camDist / Math.Max(150f, cam.Focal);
                    float dx = e.X - last.X, dy = e.Y - last.Y;
                    float sinY = (float)Math.Sin(camYaw), cosY = (float)Math.Cos(camYaw);
                    cx -= (dx * cosY + dy * sinY) * scale;
                    cz -= (-dx * sinY + dy * cosY) * scale;
                }
                else
                {
                    cx -= (e.X - last.X) / zoom;
                    cz -= (e.Y - last.Y) / zoom;
                }
                last = e.Location;
                Invalidate();
                return;
            }
            if (fenceFrom != null) { fenceTo = e.Location; Invalidate(); return; }
            if (lockedDrag && Selected != null)
            {
                int dx = e.X - dragStart.X, dy = e.Y - dragStart.Y;
                if (!lockedWarned && dx * dx + dy * dy > 16)
                {
                    lockedWarned = true;
                    LockedAttempt?.Invoke(Selected);
                }
                return;
            }
            if (dragging && Selected != null && Map != null)
            {
                int dx = e.X - dragStart.X, dy = e.Y - dragStart.Y;
                if (!dragMoved && dx * dx + dy * dy <= 9) return;       // small click tolerance avoids accidental moves on simple clicks
                CaptureUndoOnce();
                if (Snapping)
                {
                    hoveredSnap = FindSnapLine(e.Location);
                    if (hoveredSnap.HasValue)
                    {
                        dragMoved = true;
                        ApplySnap(Selected, hoveredSnap.Value, fireNotice: false);
                        Moving?.Invoke();
                        Invalidate();
                        return;
                    }
                }
                float refY = TryCoordsOf(Selected, out _, out float sy, out _) ? sy : cy;
                if (!TryWorldAt(e.Location, refY, out float wx, out float wz)) return;
                dragMoved = true;
                bool keepY = Snapping && !SnapHeight;       // when Snapping is ON and Snap Height is OFF, never alter Y
                switch (Selected)
                {
                    case Placed p: p.X = wx; p.Z = wz; if (!keepY) p.Y = MapData.NormalizeY(Map.Ground(wx, wz, p.Y) ?? p.Y); break;
                    case Block b: b.X = wx; b.Z = wz; if (!keepY) b.Y = MapData.NormalizeY(Map.Ground(wx, wz, b.Y) ?? b.Y); b.SpawnFrom = "set on the sky view"; break;
                    case NewCounter c: c.X = wx; c.Z = wz; if (!keepY) c.Y = MapData.NormalizeY(Map.Ground(wx, wz, c.Y) ?? c.Y); break;
                    case FenceEnd fe: fe.Fence.EndX = wx; fe.Fence.EndZ = wz; if (!keepY) fe.Fence.EndY = MapData.NormalizeY(Map.Ground(wx, wz, fe.Fence.EndY) ?? fe.Fence.EndY); break;
                }
                Moving?.Invoke();
                Invalidate();
                return;
            }
            if (Map != null && (Map.Tris.Count > 0 || Map.Route.Count > 0))
            {
                int now = Environment.TickCount;
                int hdx = e.X - lastHoverPoint.X, hdy = e.Y - lastHoverPoint.Y;
                if (now - lastHoverTick >= 35 || hdx * hdx + hdy * hdy >= 16)
                {
                    lastHoverTick = now;
                    lastHoverPoint = e.Location;
                    float? near = Mission != null && BlockNumber > 0 && BlockNumber <= Mission.Blocks.Count ? Mission.Blocks[BlockNumber - 1].Y : (float?)null;
                    if (TryWorldAt(e.Location, near ?? cy, out float wx, out float wz))
                    {
                        hoverX = wx;
                        hoverZ = wz;
                        hoverY = Map.Tris.Count > 0 ? Map.Ground(wx, wz, near) : (float?)null;
                        CursorMoved?.Invoke(hoverX.Value, hoverY, hoverZ.Value);
                    }
                    bool rotHoverChanged = false;
                    bool nowRotHover = RotateMode && Tool == "select" && Selected != null && TryFacingOf(Selected, out _) && HitTestRotationGizmo(e.Location);
                    if (nowRotHover != rotHover)
                    {
                        rotHover = nowRotHover;
                        Cursor = rotHover || RotateMode ? Cursors.SizeWE : Cursors.Default;
                        rotHoverChanged = true;
                    }
                    bool snapVisualChanged = false;
                    if (Snapping && Tool == "select")
                    {
                        hoveredSnap = FindSnapLine(e.Location);
                        snapVisualChanged = true;
                    }
                    else if (hoveredSnap.HasValue)
                    {
                        hoveredSnap = null;
                        snapVisualChanged = true;
                    }
                    if (rotHoverChanged || snapVisualChanged || HeightDetection || Selected == null) Invalidate();
                }
            }
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (rotating)
            {
                rotating = false;
                if (dragMoved) Moved?.Invoke();
                dragMoved = false;
                Invalidate();
                return;
            }
            if (!camMoved && pendingClickSnap.HasValue && pendingSnapTarget != null)
            {
                CaptureUndoOnce();
                if (ApplySnap(pendingSnapTarget, pendingClickSnap.Value, fireNotice: true))
                {
                    Moved?.Invoke();
                    Invalidate();
                }
            }
            if (dragging && dragMoved)
            {
                if (Snapping && hoveredSnap.HasValue && Selected != null)
                {
                    var line = hoveredSnap.Value;
                    float curY = TryCoordsOf(Selected, out _, out float sy, out _) ? sy : 0f;
                    Snapped?.Invoke(SnapHeight
                        ? "Snapped to line center (X: " + line.Mid.X.ToString("0.00") + ", Y: " + curY.ToString("0.00") + ", Z: " + line.Mid.Z.ToString("0.00") + ")."
                        : "Snapped to line center (X: " + line.Mid.X.ToString("0.00") + ", Z: " + line.Mid.Z.ToString("0.00") + "; Y kept at " + curY.ToString("0.00") + ").");
                }
                Moved?.Invoke();
            }
            if (fenceFrom is PointF ff && Map != null)
            {
                fenceFrom = null;
                float? near = Mission != null && BlockNumber > 0 && BlockNumber <= Mission.Blocks.Count ? Mission.Blocks[BlockNumber - 1].Y : (float?)null;
                if (TryWorldAt(e.Location, near ?? cy, out float wx, out float wz))
                {
                    float ya = MapData.NormalizeY(Map.Ground(ff.X, ff.Y, near) ?? near ?? 0f);
                    float yb = MapData.NormalizeY(Map.Ground(wx, wz, ya) ?? ya);
                    FenceDrawn?.Invoke(ff.X, ya, ff.Y, wx, yb, wz);
                }
                Invalidate();
            }
            bool wasMovingCam = orbiting || panning;
            panning = orbiting = rotating = camMoved = dragging = dragMoved = lockedDrag = lockedWarned = undoCapturedForGesture = false;
            pendingClickSnap = null;
            pendingSnapTarget = null;
            if (wasMovingCam && View3D) Invalidate();       // crisp anti-aliased redraw once orbit/pan ends
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hoverX = hoverY = hoverZ = null;
            hoveredSnap = null;
            rotHover = false;
            Cursor = Cursors.Default;
            Invalidate();
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (View3D)
            {
                camDist = Math.Max(40f, Math.Min(12000f, camDist * (e.Delta > 0 ? 0.85f : 1.18f)));
                Invalidate();
                return;
            }
            var before = World(e.Location);
            zoom = Math.Max(0.02f, Math.Min(20f, zoom * (e.Delta > 0 ? 1.2f : 1 / 1.2f)));
            var after = World(e.Location);
            cx += before.X - after.X; cz += before.Z - after.Z;
            Invalidate();
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!View3D) return;
            float step = Math.Max(12f, camDist * 0.045f);
            float sinY = (float)Math.Sin(camYaw), cosY = (float)Math.Cos(camYaw);
            switch (e.KeyCode)
            {
                case Keys.W: cx -= sinY * step; cz -= cosY * step; Invalidate(); e.Handled = true; break;
                case Keys.S: cx += sinY * step; cz += cosY * step; Invalidate(); e.Handled = true; break;
                case Keys.A: cx -= cosY * step; cz += sinY * step; Invalidate(); e.Handled = true; break;
                case Keys.D: cx += cosY * step; cz -= sinY * step; Invalidate(); e.Handled = true; break;
                case Keys.E: cy += step * 0.6f; Invalidate(); e.Handled = true; break;
                case Keys.Q: cy -= step * 0.6f; Invalidate(); e.Handled = true; break;
            }
        }
        /// <summary>Fires <see cref="BeforeEdit"/> at most once per mouse drag/rotate gesture so Undo captures the pre-drag state.</summary>
        void CaptureUndoOnce() { if (!undoCapturedForGesture) { undoCapturedForGesture = true; BeforeEdit?.Invoke(); } }
        protected override void OnResize(EventArgs e) { base.OnResize(e); PlaceZoomButtons(); Invalidate(); }
    }
}
