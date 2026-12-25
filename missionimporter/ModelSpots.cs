using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace MissionImporter
{
    /// <summary>
    /// An imported 3D model placed in a block (added 2026-12-22): its source file, its size, and once converted its game package
    /// (LowPoly.WritePackage: the 360's ob_cus_*.ynj/.ynt/.xvr). Saved with the mission as "models".
    /// </summary>
    public sealed class ModelSpot : Placed
    {
        [Category("Imported model"), Description("A short name for it.")] public string Id { get; set; } = "";
        [Category("Imported model"), ReadOnly(true), Description("The model file it was imported from (.obj, .3ds or .fbx), with its pictures beside it.")] public string Source { get; set; } = "";
        [Category("Imported model"), Description("Its size: game units for one unit of the model file (the beta's barrel, ob_uxx_sd0_barrel01, is about 21 units tall). Converting again after a change keeps the package in step.")]
        public float Size { get; set; } = 1;
        [Category("Converted"), ReadOnly(true), Description("The game package written by Convert to low poly (an NMLB with its .ynj and .ynt, and a TMLB with its .xvr pictures).")] public string Package { get; set; } = "";
        [Category("Converted"), ReadOnly(true), Description("The model's name in the package (ob_cus_...).")] public string GameName { get; set; } = "";
        [Category("Converted"), ReadOnly(true), Description("Triangles in the converted model.")] public int Triangles { get; set; }
        [Category("Converted"), ReadOnly(true), Description("The size it was converted at.")] public float ConvertedSize { get; set; }
        [Browsable(false)] public bool IsConverted => !string.IsNullOrEmpty(Package) && File.Exists(Package) && Math.Abs(ConvertedSize - Size) < 1e-4f;
        [Browsable(false)]
        public override string Label => "Model " + Id + " (" + Path.GetFileName(Source) + (IsConverted ? ", low poly " + Triangles + " triangles" : string.IsNullOrEmpty(Package) ? ", not converted" : ", convert again") + ")";

        public Dictionary<string, object> Row() => new Dictionary<string, object>
        {
            ["id"] = Id, ["block"] = Block, ["x"] = X, ["y"] = Y, ["z"] = Z, ["facing"] = Facing, ["locked"] = Locked,
            ["source"] = Source, ["size"] = Size, ["package"] = Package, ["gameName"] = GameName, ["triangles"] = Triangles, ["convertedSize"] = ConvertedSize
        };

        public static ModelSpot FromRow(Dictionary<string, object> d)
        {
            string S(string k) => d.TryGetValue(k, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : "";
            float F(string k, float o = 0) { try { return d.TryGetValue(k, out var v) && v != null ? Convert.ToSingle(v, CultureInfo.InvariantCulture) : o; } catch { return o; } }
            return new ModelSpot
            {
                Id = S("id"), Block = Math.Max(1, (int)F("block", 1)), X = F("x"), Y = F("y"), Z = F("z"), Facing = F("facing"), Locked = S("locked").Equals("True", StringComparison.OrdinalIgnoreCase),
                Source = S("source"), Size = F("size", 1), Package = S("package"), GameName = S("gameName"), Triangles = (int)F("triangles"), ConvertedSize = F("convertedSize")
            };
        }
    }

    /// <summary>The models the view draws, read once each: the low-poly package (read back with the Map Viewer's reader) or else the source file. Added 2026-12-22.</summary>
    static class ModelCache
    {
        public sealed class Entry
        {
            public ImportedModel Model;      // stood on y = 0, centred; in game units for a package, in file units for a source
            public bool FromPackage;
            public List<(int A, int B, int C, Color Col)> Draw = new List<(int, int, int, Color)>();
            public float W, H, D;
            public string Problem;
        }
        static readonly Dictionary<string, Entry> cache = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

        public static Entry Get(ModelSpot s)
        {
            bool pkg = s.IsConverted;
            string key = (pkg ? "pkg:" + s.Package : "src:" + s.Source);
            if (cache.TryGetValue(key, out var e)) return e;
            e = new Entry { FromPackage = pkg };
            try
            {
                ImportedModel m;
                if (pkg) m = LowPoly.ReadBack(File.ReadAllBytes(s.Package), out _);
                else { m = ModelImport.Load(s.Source); m.ScaleAndStand(1); }
                Prepare(e, m);
            }
            catch (Exception x) { e.Problem = x.Message; }
            return cache[key] = e;
        }

        public static void Put(string key, ImportedModel m, bool fromPackage) { var e = new Entry { FromPackage = fromPackage }; Prepare(e, m); cache[key] = e; }
        public static void Forget(string path) { foreach (var k in cache.Keys.Where(k => k.EndsWith(":" + path, StringComparison.OrdinalIgnoreCase)).ToList()) cache.Remove(k); }

        /// <summary>The triangles to draw (at most 3000: a bigger model is drawn cut down) and a colour each, its picture's colour at the middle of its texture places.</summary>
        public static void Prepare(Entry e, ImportedModel m)
        {
            var show = m.Tris.Count > 3000 ? LowPoly.Reduce(m, 3000, 65535) : m;
            e.Model = show;
            show.Bounds(out var x0, out var y0, out var z0, out var x1, out var y1, out var z1);
            e.W = x1 - x0; e.H = y1 - y0; e.D = z1 - z0;
            e.Draw = TriColours(show);
        }

        public static List<(int, int, int, Color)> TriColours(ImportedModel m)
        {
            var pix = new Dictionary<MMat, int[]>();
            foreach (var mat in m.Materials.Where(x => x.Texture != null && !pix.ContainsKey(x)))
                try { pix[mat] = ModelImport.Pixels(mat.Texture); } catch (Exception) { }
            var o = new List<(int, int, int, Color)>(m.Tris.Count);
            foreach (var t in m.Tris)
            {
                var mat = m.Materials[t.Mat];
                Color c = mat.Colour;
                if (mat.Texture != null && pix.TryGetValue(mat, out var p))
                {
                    MVert a = m.Verts[t.A], b = m.Verts[t.B], cc = m.Verts[t.C];
                    float u = (a.U + b.U + cc.U) / 3, v = (a.V + b.V + cc.V) / 3;
                    int w = mat.Texture.Width, h = mat.Texture.Height;
                    int x = (int)Math.Floor((u - Math.Floor(u)) * w), y = (int)Math.Floor((v - Math.Floor(v)) * h);
                    c = Color.FromArgb(p[Math.Min(h - 1, Math.Max(0, y)) * w + Math.Min(w - 1, Math.Max(0, x))]);
                }
                o.Add((t.A, t.B, t.C, Color.FromArgb(255, c)));
            }
            return o;
        }
    }

    /// <summary>A model turned and lit in a box: drag to turn it, wheel to come nearer. Added 2026-12-22.</summary>
    sealed class ModelPreview : Control
    {
        ImportedModel model;
        List<(int A, int B, int C, Color Col)> draw = new List<(int, int, int, Color)>();
        float yaw = 0.6f, pitch = 0.35f, dist = 2.6f;
        Point last;
        bool dragging;
        public string Caption = "";

        public ModelPreview() { DoubleBuffered = true; BackColor = Color.FromArgb(30, 32, 38); ForeColor = Color.Gainsboro; }

        public void Show(ImportedModel m, string caption)
        {
            model = m; Caption = caption ?? "";
            if (m == null) draw.Clear();
            else draw = ModelCache.TriColours(m.Tris.Count > 6000 ? (model = LowPoly.Reduce(m, 6000, 65535)) : m);
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e) { dragging = true; last = e.Location; Focus(); }
        protected override void OnMouseUp(MouseEventArgs e) { dragging = false; }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!dragging) return;
            yaw += (e.X - last.X) * 0.01f; pitch = Math.Max(-1.5f, Math.Min(1.5f, pitch + (e.Y - last.Y) * 0.01f));
            last = e.Location; Invalidate();
        }
        protected override void OnMouseWheel(MouseEventArgs e) { dist = Math.Max(1.2f, Math.Min(8f, dist * (e.Delta > 0 ? 0.9f : 1.1f))); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (model != null && model.Verts.Count > 0)
            {
                model.Bounds(out var x0, out var y0, out var z0, out var x1, out var y1, out var z1);
                float cx = (x0 + x1) / 2, cy = (y0 + y1) / 2, cz = (z0 + z1) / 2;
                float r = (float)Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0) + (z1 - z0) * (z1 - z0)) / 2;
                if (r <= 0) r = 1;
                float cyw = (float)Math.Cos(yaw), syw = (float)Math.Sin(yaw), cp = (float)Math.Cos(pitch), sp = (float)Math.Sin(pitch);
                float f = Math.Min(Width, Height) * 0.9f;
                var pts = new PointF[model.Verts.Count];
                var dep = new float[model.Verts.Count];
                for (int i = 0; i < model.Verts.Count; i++)
                {
                    var v = model.Verts[i];
                    float x = (v.X - cx) / r, y = (v.Y - cy) / r, z = (v.Z - cz) / r;
                    float x2 = x * cyw - z * syw, z2 = x * syw + z * cyw;
                    float y3 = y * cp - z2 * sp, z3 = y * sp + z2 * cp;
                    float d = dist + z3;
                    dep[i] = d;
                    pts[i] = new PointF(Width / 2f + x2 * f / Math.Max(0.2f, d), Height / 2f - y3 * f / Math.Max(0.2f, d));
                }
                var order = Enumerable.Range(0, draw.Count).OrderByDescending(i => dep[draw[i].A] + dep[draw[i].B] + dep[draw[i].C]).ToList();
                var poly = new PointF[3];
                using (var br = new SolidBrush(Color.White))
                    foreach (int i in order)
                    {
                        var t = draw[i];
                        PointF a = pts[t.A], b = pts[t.B], c = pts[t.C];
                        float cross = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
                        var va = model.Verts[t.A]; var vb = model.Verts[t.B]; var vc = model.Verts[t.C];
                        // light from the viewer's upper left, in model space turned with the view
                        double ux = vb.X - va.X, uy = vb.Y - va.Y, uz = vb.Z - va.Z, wx = vc.X - va.X, wy = vc.Y - va.Y, wz = vc.Z - va.Z;
                        double nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx, nl = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                        double shade = nl > 0 ? 0.45 + 0.55 * Math.Abs((nx * 0.35 + ny * 0.8 + nz * 0.45) / nl) : 0.7;
                        if (cross > 0) shade *= 0.55;      // a back face (seen from inside)
                        poly[0] = a; poly[1] = b; poly[2] = c;
                        br.Color = Color.FromArgb(255, (int)(t.Col.R * shade), (int)(t.Col.G * shade), (int)(t.Col.B * shade));
                        g.FillPolygon(br, poly);
                    }
            }
            else TextRenderer.DrawText(g, "no model", Font, ClientRectangle, ForeColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, Caption, Font, new Point(6, 6), ForeColor);
            TextRenderer.DrawText(g, "drag to turn, wheel to zoom", Font, new Point(6, Height - 20), Color.Gray);
        }
    }

    /// <summary>The imported models in the editor's view (added 2026-12-22): their shape from above in 2D, shaded in 3D.</summary>
    public sealed partial class SkyView
    {
        /// <summary>The point the view looks at (where Import model places a new model).</summary>
        public (float X, float Y, float Z) ViewCentre => (cx, cy, cz);

        void ModelSpotPlace(ModelSpot s, ModelCache.Entry e, float vx, float vy, float vz, out float x, out float y, out float z)
        {
            float k = e.FromPackage ? s.Size / Math.Max(1e-6f, s.ConvertedSize) : s.Size;
            double rad = s.Facing * Math.PI / 180.0;
            float cos = (float)Math.Cos(rad), sin = (float)Math.Sin(rad);
            vx *= k; vy *= k; vz *= k;
            x = s.X + vx * cos + vz * sin; y = s.Y + vy; z = s.Z - vx * sin + vz * cos;
        }

        /// <summary>How far a model reaches from the middle of its foot, in the map's units (added 2026-12-24).</summary>
        static float ModelReach(ModelSpot s)
        {
            var e = ModelCache.Get(s);
            if (e.Model == null) return 0;
            float k = e.FromPackage ? s.Size / Math.Max(1e-6f, s.ConvertedSize) : s.Size;
            return k * Math.Max(e.H, (float)Math.Sqrt(e.W * e.W + e.D * e.D) / 2);
        }

        /// <summary>Brings a model to the middle of the view, near enough to fill a good part of it, in 2D and 3D (added 2026-12-24: a whole map in view drew a new model a few dots wide).</summary>
        public void ShowModel(ModelSpot s)
        {
            float reach = Math.Max(4, ModelReach(s));
            cx = s.X; cz = s.Z; cy = s.Y + (ModelCache.Get(s).Model == null ? 0 : reach / 3);
            zoom = Math.Max(0.02f, Math.Min(20f, Math.Min(Math.Max(100, Width), Math.Max(100, Height)) / (reach * 6)));
            if (Map != null) fitted3DMap = Map;       // or turning 3D View on would go back to the whole map
            camPitch = 0.5f;
            camDist = Math.Max(40f, Math.Min(12000f, reach * 5));
            Invalidate();
        }

        /// <summary>Where a new model stands: the floor in the middle of the view; with no floor there (the hollow of a ring, or the view moved off the map), the nearest floor. Added 2026-12-24.</summary>
        public (float X, float Y, float Z) SpotForModel()
        {
            float? here = Map?.Ground(cx, cz);
            if (here != null) return (cx, here.Value, cz);
            var mids = Map?.Tris.Where(t => t.Floor).Select(t => (X: (t.A.X + t.B.X + t.C.X) / 3, Y: (t.A.Y + t.B.Y + t.C.Y) / 3, Z: (t.A.Z + t.B.Z + t.C.Z) / 3)).ToList();
            if (mids == null || mids.Count == 0) return (cx, cy, cz);
            var near = mids.OrderBy(t => (t.X - cx) * (t.X - cx) + (t.Z - cz) * (t.Z - cz)).First();
            return (near.X, Map.Ground(near.X, near.Z) ?? near.Y, near.Z);
        }

        void DrawModelSpot2D(Graphics g, ModelSpot s, bool sel, bool lck)
        {
            var e = ModelCache.Get(s);
            var col = Color.FromArgb(200, 140, 255);
            if (e.Model != null && e.Draw.Count > 0)
            {
                // from above, in its own colours, the lowest first (a faint violet shadow before 2026-12-24)
                var at = new PointF[e.Model.Verts.Count]; var high = new float[at.Length];
                for (int i = 0; i < at.Length; i++)
                {
                    var v = e.Model.Verts[i];
                    ModelSpotPlace(s, e, v.X, v.Y, v.Z, out var x, out high[i], out var z);
                    at[i] = Screen(x, z);
                }
                var poly = new PointF[3];
                using (var br = new SolidBrush(col))
                    foreach (var t in e.Draw.OrderBy(t => high[t.A] + high[t.B] + high[t.C]))
                    {
                        poly[0] = at[t.A]; poly[1] = at[t.B]; poly[2] = at[t.C];
                        if (poly.All(q => q.X < 0) || poly.All(q => q.X > Width) || poly.All(q => q.Y < 0) || poly.All(q => q.Y > Height)) continue;
                        MVert a = e.Model.Verts[t.A], b = e.Model.Verts[t.B], c = e.Model.Verts[t.C];
                        double ux = b.X - a.X, uy = b.Y - a.Y, uz = b.Z - a.Z, wx = c.X - a.X, wy = c.Y - a.Y, wz = c.Z - a.Z, nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx, nl = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                        double sh = nl > 0 ? 0.55 + 0.45 * Math.Min(1, Math.Abs((nx * 0.3 + ny * 0.85 + nz * 0.42) / nl)) : 0.8;
                        br.Color = Color.FromArgb(235, (int)(t.Col.R * sh), (int)(t.Col.G * sh), (int)(t.Col.B * sh));
                        g.FillPolygon(br, poly);
                    }
                float reach = Math.Max(5, ModelReach(s) * zoom);
                using (var pen = new Pen(sel ? RotationColor : col, sel ? 2 : 1)) { var o = Screen(s.X, s.Z); if (reach < 4000) g.DrawEllipse(pen, o.X - reach, o.Y - reach, reach * 2, reach * 2); }
            }
            Marker(g, s.X, s.Z, s.Facing, e.Problem != null ? Color.OrangeRed : col, s.Label + (e.Problem != null ? ": " + e.Problem : ""), sel, 7, square: true, locked: lck);
        }

        void DrawModelSpot3DMarker(Graphics g, Cam3D cam, ModelSpot s, bool sel, bool lck)
        {
            var e = ModelCache.Get(s);
            Marker3D(g, cam, s.X, s.Y, s.Z, s.Facing, e.Problem != null ? Color.OrangeRed : Color.FromArgb(200, 140, 255), s.Label + (e.Problem != null ? ": " + e.Problem : ""), sel, 7, square: true, locked: lck);
        }

        /// <summary>The block's imported models as shaded triangles, back to front.</summary>
        void DrawImportedModels3D(Graphics g, Cam3D cam)
        {
            if (Mission == null || BlockNumber <= 0) return;
            var tris = new List<DrawTri3D>();
            foreach (var s in Mission.Models.Where(m => m.Block == BlockNumber))
            {
                var e = ModelCache.Get(s);
                if (e.Model == null) continue;
                bool sel = s == Selected;
                var pts = new PointF[e.Model.Verts.Count];
                var dep = new float[pts.Length];
                var ok = new bool[pts.Length];
                var world = new MapData.Vector3[pts.Length];
                for (int i = 0; i < pts.Length; i++)
                {
                    var v = e.Model.Verts[i];
                    ModelSpotPlace(s, e, v.X, v.Y, v.Z, out var x, out var y, out var z);
                    world[i] = new MapData.Vector3(x, y, z);
                    ok[i] = Project3D(cam, x, y, z, out pts[i], out dep[i]);
                }
                foreach (var t in e.Draw)
                {
                    if (!ok[t.A] || !ok[t.B] || !ok[t.C]) continue;
                    PointF pa = pts[t.A], pb = pts[t.B], pc = pts[t.C];
                    if (Math.Max(pa.X, Math.Max(pb.X, pc.X)) < -16 || Math.Min(pa.X, Math.Min(pb.X, pc.X)) > Width + 16) continue;
                    if (Math.Max(pa.Y, Math.Max(pb.Y, pc.Y)) < -16 || Math.Min(pa.Y, Math.Min(pb.Y, pc.Y)) > Height + 16) continue;
                    MapData.Vector3 A = world[t.A], B = world[t.B], C = world[t.C];
                    float ux = B.X - A.X, uy = B.Y - A.Y, uz = B.Z - A.Z, wx = C.X - A.X, wy = C.Y - A.Y, wz = C.Z - A.Z;
                    float nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx, nl = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
                    float sh = nl > 0 ? 0.5f + 0.5f * Math.Abs((nx * 0.3f + ny * 0.85f + nz * 0.42f) / nl) : 0.75f;
                    if (sel) sh = Math.Min(1.2f, sh * 1.15f);
                    var fill = Color.FromArgb(235, Math.Min(255, (int)(t.Col.R * sh)), Math.Min(255, (int)(t.Col.G * sh)), Math.Min(255, (int)(t.Col.B * sh)));
                    tris.Add(new DrawTri3D { Ax = pa.X, Ay = pa.Y, Bx = pb.X, By = pb.Y, Cx = pc.X, Cy = pc.Y, Depth = (dep[t.A] + dep[t.B] + dep[t.C]) / 3f, Fill = fill, Stroke = sel && e.Draw.Count < 200 ? Color.FromArgb(120, RotationColor) : Color.FromArgb(e.Draw.Count < 600 ? 60 : 15, 0, 0, 0) });      // on a detailed model the lines would hide its colours (2026-12-24)
                }
            }
            if (tris.Count == 0) return;
            tris.Sort((u, v) => v.Depth.CompareTo(u.Depth));
            var poly = new PointF[3];
            using (var br = new SolidBrush(Color.White))
            using (var pen = new Pen(Color.White, 0.5f))
                foreach (var dt in tris)
                {
                    poly[0].X = dt.Ax; poly[0].Y = dt.Ay; poly[1].X = dt.Bx; poly[1].Y = dt.By; poly[2].X = dt.Cx; poly[2].Y = dt.Cy;
                    br.Color = dt.Fill; g.FillPolygon(br, poly);
                    pen.Color = dt.Stroke; g.DrawPolygon(pen, poly);
                }
        }
    }

    /// <summary>The Level Editor's "Import model" and "Convert to low poly" buttons and their windows (added 2026-12-22).</summary>
    public sealed partial class MainForm
    {
        /// <summary>Adds the two buttons to the panel under the block's object list.</summary>
        void HookModelButtons(FlowLayoutPanel panel)
        {
            var imp = new Button { Text = "Import model...", AutoSize = true, Tag = "aero", UseVisualStyleBackColor = true };
            imp.Click += (s, e) => ImportModel();
            var low = new Button { Text = "Convert to low poly...", AutoSize = true, Tag = "aero", UseVisualStyleBackColor = true };
            low.Click += (s, e) => ConvertModel();
            var tip = new ToolTip();
            tip.SetToolTip(imp, "Import a .obj (+ .mtl), .3ds or .fbx model and its pictures (.png, .jpg, .tga, .dds, .bmp) and place it in this block.");
            tip.SetToolTip(low, "Cut the selected imported model down to what the Xbox 360 draws well and write it as the game's own .ynj/.ynt/.xvr package.");
            panel.Controls.Add(imp);
            panel.Controls.Add(low);
            // a model file dropped on the map comes in the same way (added 2026-12-24)
            sky.AllowDrop = true;
            string Dropped(DragEventArgs e) => (e.Data.GetData(DataFormats.FileDrop) as string[])?.FirstOrDefault(ModelImport.Reads);
            sky.DragEnter += (s, e) => e.Effect = Dropped(e) != null ? DragDropEffects.Copy : DragDropEffects.None;
            sky.DragDrop += (s, e) => { var f = Dropped(e); if (f != null) BeginInvoke((Action)(() => ImportModel(f))); };
        }

        static string LastModelDir;

        /// <summary>
        /// "Level Editor.exe" --convert-model in.obj|.3ds|.fbx out.nbl [triangles 1500] [picture side 256] [height in game units, 0: as in the file]:
        /// Convert to low poly with no window (for tools and checks); prints the report and the read-back. Added 2026-12-22.
        /// </summary>
        internal static int ConvertModelCli(string[] a)
        {
            try
            {
                var m = ModelImport.Load(a[1]);
                int tris = a.Length > 3 ? int.Parse(a[3], CultureInfo.InvariantCulture) : 1500;
                int tex = a.Length > 4 ? int.Parse(a[4], CultureInfo.InvariantCulture) : 256;
                float height = a.Length > 5 ? float.Parse(a[5], CultureInfo.InvariantCulture) : 0;
                m.Bounds(out _, out var y0, out _, out _, out var y1, out _);
                m.ScaleAndStand(height > 0 && y1 > y0 ? height / (y1 - y0) : 1);
                Console.WriteLine("read " + m.Name + ": " + m.Tris.Count + " triangles, " + m.Verts.Count + " vertices, " + m.Materials.Count + " material(s), " + m.TextureCount + " picture(s)");
                foreach (var n in m.Notes.Distinct()) Console.WriteLine("  " + n);
                var opt = new LowPolyOptions { MaxTriangles = tris, MaxVertices = Math.Max(3000, tris * 2), MaxTexture = tex };
                var low = LowPoly.Reduce(m, opt.MaxTriangles, opt.MaxVertices);
                var pkg = LowPoly.WritePackage(low, LowPoly.GameName(Path.GetFileNameWithoutExtension(a[2])), opt, out var rep);
                var back = LowPoly.ReadBack(pkg, out var check);
                if (Environment.GetEnvironmentVariable("MODEL_DUMP") != null)      // the pictures as the reader decodes them, beside the package
                    foreach (var mat in back.Materials.Where(x => x.Texture != null)) mat.Texture.Save(Path.ChangeExtension(a[2], null) + "_" + mat.Name + ".png");
                Console.Write(rep);
                Console.WriteLine(check);
                foreach (var n in low.Notes.Skip(m.Notes.Count).Distinct()) Console.WriteLine("  " + n);
                var dir = Path.GetDirectoryName(Path.GetFullPath(a[2]));
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(a[2], pkg);
                return 0;
            }
            catch (Exception x) { Console.WriteLine("stopped: " + x.Message); return 1; }
        }

        void ImportModel() => ImportModel(null);

        /// <summary>
        /// Import model: reads the file (asked for when path is null), asks its size, places it on the floor in the middle of the view, converts it for the game
        /// and brings it into view. Whatever stops it is said in a window (converting by itself, the view and the plain words added 2026-12-24).
        /// </summary>
        void ImportModel(string path)
        {
            const string title = "Import model";
            if (lobbyMode || current == null || current.Blocks.Count == 0) { MessageBox.Show(this, "Open a mission that has a block first: a model is placed in a block.\n\nPick a mission on the left, or File > New mission and add a map as its first block.", title, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (path == null)
                using (var dlg = new OpenFileDialog { Title = "Import a 3D model", Filter = ModelImport.Filter, InitialDirectory = LastModelDir ?? "" })
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    path = dlg.FileName;
                }
            LastModelDir = Path.GetDirectoryName(path);
            ImportedModel m;
            string file = Path.GetFileName(path);
            Cursor = Cursors.WaitCursor;
            Say("Reading " + file + "...");
            try { m = ModelImport.Load(path); m.ScaleAndStand(1); }
            catch (Exception x) { Cursor = Cursors.Default; Say(file + " was not imported: " + x.Message); MessageBox.Show(this, file + " was not imported: " + x.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            Cursor = Cursors.Default;
            float size;
            using (var f = new ImportModelForm(m)) { if (f.ShowDialog(this) != DialogResult.OK) { Say(file + " was not placed: the window was closed without Place in this block."); return; } size = f.Size3D; }
            PlaceModel(path, m, size, out string trouble);
            if (trouble != null) MessageBox.Show(this, "The model is in the map, but it could not be converted for the game: " + trouble + "\n\nPress Convert to low poly... to try other settings. Until then players don't see it.", title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        /// <summary>The part of Import model after its windows: the model placed, converted (trouble: why not, or null), selected and in view. Added 2026-12-24.</summary>
        ModelSpot PlaceModel(string path, ImportedModel m, float size, out string trouble)
        {
            if (sky.BlockNumber != Block || sky.Mission != current) ShowBlock(Block);       // a map being looked at, or a lobby: back to the block the model goes in
            PushMissionUndo();
            var (x, y, z) = sky.SpotForModel();
            var spot = new ModelSpot { Id = NextId("b" + Block + "-model-", current.Models.Select(o => o.Id)), Block = Block, Source = path, Size = size, X = x, Z = z, Y = y };
            ModelCache.Put("src:" + path, m, false);
            current.Models.Add(spot);
            trouble = null;
            Cursor = Cursors.WaitCursor;
            try { Sharing.Needs.ConvertModels(new[] { spot }, dataDir); }
            catch (Exception e) { trouble = e.Message; }
            finally { Cursor = Cursors.Default; }
            FillThings();
            Select(spot);
            sky.ShowModel(spot);
            tabs.SelectedTab = tabs.TabPages.Cast<TabPage>().FirstOrDefault(p => p.Text == "In this block") ?? tabs.SelectedTab;      // where Convert to low poly is (added 2026-12-23)
            Say(spot.Id + ": " + Path.GetFileName(path) + (trouble == null ? " is in block " + Block + ", converted for the game (" + spot.Triangles + " triangles). Drag it where it goes, then Save to MongoDB. 3D View shows its shape, Fit the whole map."
                : " is in block " + Block + ", but not converted: " + trouble));
            return spot;
        }

        /// <summary>Before a save: models not converted yet, or changed in size since, are converted, since the server leaves the others out. False: the save was called off. Added 2026-12-24.</summary>
        bool ModelsReady()
        {
            if (current.Models.All(s => s.IsConverted)) return true;
            Cursor = Cursors.WaitCursor;
            try { Sharing.Needs.ConvertModels(current.Models, dataDir); FillThings(); thingGrid.Refresh(); sky.Invalidate(); return true; }
            catch (Exception x)
            {
                Cursor = Cursors.Default;
                return MessageBox.Show(this, "An imported model could not be converted for the game: " + x.Message + "\n\nSave anyway? The mission plays without it.", "Save", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
            }
            finally { Cursor = Cursors.Default; }
        }

        void ConvertModel()
        {
            var spot = (sky.Selected ?? things.SelectedItem) as ModelSpot;
            if (spot == null && current != null) spot = current.Models.LastOrDefault(o => o.Block == Block);
            ImportedModel src;
            string path = spot?.Source;
            float size = spot?.Size ?? 1;
            if (spot == null)
            {
                // nothing imported here: convert a model file straight to a package
                using (var dlg = new OpenFileDialog { Title = "Convert a 3D model to low poly", Filter = ModelImport.Filter, InitialDirectory = LastModelDir ?? "" })
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    path = dlg.FileName;
                }
                LastModelDir = Path.GetDirectoryName(path);
            }
            Cursor = Cursors.WaitCursor;
            try { src = ModelImport.Load(path); }
            catch (Exception x) { Cursor = Cursors.Default; MessageBox.Show(this, "That model could not be read: " + x.Message, "Convert to low poly", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            Cursor = Cursors.Default;
            if (spot == null)
            {
                src.ScaleAndStand(1);
                using (var f = new ImportModelForm(src) { Text = "Convert a model: its size" }) { if (f.ShowDialog(this) != DialogResult.OK) return; size = f.Size3D; }
                src = ModelImport.Load(path);
            }
            src.ScaleAndStand(size);
            string folder = Path.Combine(dataDir ?? Path.GetDirectoryName(path), "Custom Models");
            using (var f = new LowPolyForm(src, spot?.GameName is string gn && gn.Length > 0 ? gn : LowPoly.GameName(Path.GetFileNameWithoutExtension(path)), folder))
            {
                if (f.ShowDialog(this) != DialogResult.OK || f.Written == null) return;
                if (spot != null)
                {
                    PushMissionUndo();
                    ModelCache.Forget(f.Written);
                    spot.Package = f.Written; spot.GameName = f.GameNameUsed; spot.Triangles = f.TrianglesWritten; spot.ConvertedSize = spot.Size;
                    if (f.ReadBackModel != null) ModelCache.Put("pkg:" + f.Written, f.ReadBackModel, true);
                    FillThings();
                    thingGrid.Refresh();
                    sky.Invalidate();
                }
                Say("Written " + f.Written + " (" + f.TrianglesWritten + " triangles).");
            }
        }
    }

    /// <summary>Import model: the model's numbers, a preview and its size in the game. Added 2026-12-22.</summary>
    sealed class ImportModelForm : Form
    {
        readonly NumericUpDown height = new NumericUpDown { DecimalPlaces = 1, Minimum = 0.1m, Maximum = 100000, Width = 90, Increment = 5 };
        readonly NumericUpDown size = new NumericUpDown { DecimalPlaces = 6, Minimum = 0.000001m, Maximum = 1000000000, Width = 110, Increment = 0.1m };
        readonly float modelHeight;
        bool busy;
        public float Size3D => (float)size.Value;

        /// <summary>
        /// Game units for one unit of the file, to begin with: real size when the file gives its unit (FBX) and the model is then between a mug and a house, else
        /// as it is when its longest side is 4 to 400, else a longest side of 40. By the longest side since 2026-12-24: a flat model's height made it gigantic.
        /// </summary>
        internal static float StartSize(ImportedModel m)
        {
            const double UnitsAMetre = 10;
            m.Bounds(out var x0, out var y0, out var z0, out var x1, out var y1, out var z1);
            double longest = Math.Max(1e-12, Math.Max(x1 - x0, Math.Max(y1 - y0, z1 - z0))), metres = longest * m.UnitMetres;
            return (float)(metres >= 0.3 && metres <= 40 ? m.UnitMetres * UnitsAMetre : m.UnitMetres <= 0 && longest >= 4 && longest <= 400 ? 1 : 40 / longest);
        }

        public ImportModelForm(ImportedModel m)
        {
            Text = "Import model: " + m.Name;
            Width = 760; Height = 560; StartPosition = FormStartPosition.CenterParent; MinimizeBox = false;
            Font = new Font("Segoe UI", 9f);
            m.Bounds(out var x0, out var y0, out var z0, out var x1, out var y1, out var z1);
            modelHeight = Math.Max(1e-6f, y1 - y0);
            var preview = new ModelPreview { Dock = DockStyle.Fill };
            int pics = m.TextureCount, missing = m.Materials.Count(x => x.Texture == null && !string.IsNullOrEmpty(x.TextureWanted));
            preview.Show(m, m.Tris.Count + " triangles, " + m.Verts.Count + " vertices, " + m.Materials.Count + " material(s), " + pics + " picture(s)" + (missing > 0 ? ", " + missing + " missing" : ""));
            var side = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 260, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(8), AutoScroll = true };
            side.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(240, 0), Text = "File: " + Path.GetFileName(m.SourcePath) + "\r\nSize in the file: " + (x1 - x0).ToString("0.###") + " x " + (y1 - y0).ToString("0.###") + " x " + (z1 - z0).ToString("0.###") });
            side.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(240, 0), Text = "\r\nHeight in the game, in units (the beta's barrel is about 21 tall):" });
            side.Controls.Add(height);
            side.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(240, 0), Text = "or game units for one unit of the file:" });
            side.Controls.Add(size);
            float start = StartSize(m);
            bool flat = y1 - y0 < 1e-3f * Math.Max(x1 - x0, z1 - z0);      // a floor or a sign lying down has no height to go by
            if (flat) height.Enabled = false;
            decimal Fit(double v, NumericUpDown n) => (decimal)Math.Max((double)n.Minimum, Math.Min((double)n.Maximum, Math.Round(v, n.DecimalPlaces)));
            size.Value = Fit(start, size);
            height.Value = Fit(modelHeight * (double)size.Value, height);
            height.ValueChanged += (s, e) => { if (busy) return; busy = true; size.Value = Fit((double)height.Value / modelHeight, size); busy = false; };
            size.ValueChanged += (s, e) => { if (busy) return; busy = true; height.Value = Fit(modelHeight * (double)size.Value, height); busy = false; };
            var notes = string.Join("\r\n", m.Materials.Select(x => "material " + x.Name + ": " + (x.Texture != null ? Path.GetFileName(x.TexturePath ?? "(in the file)") + " " + x.Texture.Width + "x" + x.Texture.Height : string.IsNullOrEmpty(x.TextureWanted) ? "colour only" : "picture not found (" + x.TextureWanted + ")")).Take(12));
            side.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(240, 0), Text = "\r\n" + notes + (m.Notes.Count > 0 ? "\r\n" + string.Join("\r\n", m.Notes.Distinct().Take(6)) : "") });
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 38, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(4) };
            var ok = new Button { Text = "Place in this block", AutoSize = true, DialogResult = DialogResult.OK };
            var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
            buttons.Controls.Add(cancel); buttons.Controls.Add(ok);
            AcceptButton = ok; CancelButton = cancel;
            Controls.Add(preview); Controls.Add(side); Controls.Add(buttons);
        }
    }

    /// <summary>Convert to low poly: the limits, the original beside the converted model as the game's reader reads it, and where the package goes. Added 2026-12-22.</summary>
    sealed class LowPolyForm : Form
    {
        readonly ImportedModel src;
        readonly NumericUpDown tris = new NumericUpDown { Minimum = 12, Maximum = 20000, Value = 1500, Increment = 100, Width = 80 };
        readonly NumericUpDown verts = new NumericUpDown { Minimum = 24, Maximum = 65535, Value = 3000, Increment = 100, Width = 80 };
        readonly ComboBox texSize = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 80 };
        readonly CheckBox full = new CheckBox { Text = "32-bit pictures (ARGB8888)", AutoSize = true };
        readonly TextBox name = new TextBox { Width = 200 };
        readonly TextBox outPath = new TextBox { Width = 420 };
        readonly TextBox report = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Font = new Font("Consolas", 8.5f) };
        readonly ModelPreview before = new ModelPreview { Dock = DockStyle.Fill }, after = new ModelPreview { Dock = DockStyle.Fill };
        byte[] pkg;
        public string Written, GameNameUsed;
        public int TrianglesWritten;
        public ImportedModel ReadBackModel;

        public LowPolyForm(ImportedModel model, string gameName, string folder)
        {
            src = model;
            Text = "Convert to low poly: " + model.Name;
            Width = 1100; Height = 720; StartPosition = FormStartPosition.CenterParent; MinimizeBox = false;
            Font = new Font("Segoe UI", 9f);
            foreach (var s in new[] { "64", "128", "256", "512" }) texSize.Items.Add(s);
            texSize.SelectedItem = "256";
            if (model.Tris.Count < 1500) tris.Value = Math.Max(tris.Minimum, model.Tris.Count);
            name.Text = gameName;
            outPath.Text = Path.Combine(folder, gameName + ".nbl");
            name.TextChanged += (s, e) => { var g = LowPoly.GameName(name.Text.StartsWith("ob_cus_") ? name.Text.Substring(7) : name.Text); outPath.Text = Path.Combine(Path.GetDirectoryName(outPath.Text) ?? folder, g + ".nbl"); };
            before.Show(model, "original: " + model.Tris.Count + " triangles, " + model.Verts.Count + " vertices");
            after.Show(null, "converted (press Convert)");

            var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 64, Padding = new Padding(6), WrapContents = true };
            void L(string t) => top.Controls.Add(new Label { Text = t, AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
            L("Triangles at most:"); top.Controls.Add(tris);
            L("Vertices at most:"); top.Controls.Add(verts);
            L("Picture size at most:"); top.Controls.Add(texSize);
            top.Controls.Add(full);
            L("Name:"); top.Controls.Add(name);
            var go = new Button { Text = "Convert", AutoSize = true };
            go.Click += (s, e) => Run();
            top.Controls.Add(go);

            var split = new SplitContainer { Dock = DockStyle.Fill };
            Shown += (s, e) => split.SplitterDistance = Math.Max(split.Panel1MinSize, split.Width / 2);      // set before the window had its width, it left the converted model a sliver (2026-12-24)
            split.Panel1.Controls.Add(before); split.Panel2.Controls.Add(after);
            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 170 };
            var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 38, Padding = new Padding(4) };
            row.Controls.Add(new Label { Text = "Save to:", AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
            row.Controls.Add(outPath);
            var browse = new Button { Text = "...", AutoSize = true };
            browse.Click += (s, e) =>
            {
                using (var d = new SaveFileDialog { Filter = "Game package (*.nbl)|*.nbl", FileName = Path.GetFileName(outPath.Text), InitialDirectory = Path.GetDirectoryName(outPath.Text) })
                    if (d.ShowDialog(this) == DialogResult.OK) outPath.Text = d.FileName;
            };
            row.Controls.Add(browse);
            var save = new Button { Text = "Save package", AutoSize = true };
            save.Click += (s, e) => Save();
            var close = new Button { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel };
            row.Controls.Add(save); row.Controls.Add(close);
            CancelButton = close;
            bottom.Controls.Add(report); bottom.Controls.Add(row);
            Controls.Add(split); Controls.Add(bottom); Controls.Add(top);
            report.Text = "Set the limits and press Convert. The Xbox 360's own props are a few hundred to about a thousand triangles (a barrel 166, a savepoint about 400) with 64 to 256 pictures."
                + "\r\nThe package holds " + gameName + ".ynj (the shape), .ynt (its picture list) and the .xvr pictures, in the game's own layout, read back here with the Map Viewer's reader before it is saved.";
        }

        LowPolyOptions Options() => new LowPolyOptions { MaxTriangles = (int)tris.Value, MaxVertices = (int)verts.Value, MaxTexture = int.Parse((string)texSize.SelectedItem), FullColour = full.Checked };

        void Run()
        {
            Cursor = Cursors.WaitCursor;
            try
            {
                var opt = Options();
                string g = LowPoly.GameName(name.Text.StartsWith("ob_cus_") ? name.Text.Substring(7) : name.Text);
                var low = LowPoly.Reduce(src, opt.MaxTriangles, opt.MaxVertices);
                pkg = LowPoly.WritePackage(low, g, opt, out var rep);
                ReadBackModel = LowPoly.ReadBack(pkg, out var check);
                GameNameUsed = g;
                TrianglesWritten = low.Tris.Count;
                after.Show(ReadBackModel, "converted: " + low.Tris.Count + " triangles, " + low.Verts.Count + " vertices (as the game's reader reads it)");
                report.Text = "from " + src.Tris.Count + " triangles and " + src.Verts.Count + " vertices\r\n" + rep + check
                    + (low.Notes.Count > src.Notes.Count ? "\r\n" + string.Join("\r\n", low.Notes.Skip(src.Notes.Count).Distinct()) : "")
                    + "\r\nPress Save package to write it.";
            }
            catch (Exception x) { pkg = null; report.Text = "The conversion stopped: " + x.Message; }
            finally { Cursor = Cursors.Default; }
        }

        void Save()
        {
            if (pkg == null) Run();
            if (pkg == null) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(outPath.Text));
                File.WriteAllBytes(outPath.Text, pkg);
                Written = outPath.Text;
                DialogResult = DialogResult.OK;
            }
            catch (Exception x) { MessageBox.Show(this, "It could not be saved: " + x.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
    }
}
