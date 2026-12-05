using System;                              // Core CLR types (Math, BitConverter, StringComparison)
using System.Collections.Generic;          // List<T>, Dictionary<K,V>, HashSet<T> for collision triangles, routes, and caches
using System.Drawing;                      // GDI+ Bitmap, Color, PointF, Pen, and SolidBrush for 2D sky-view rendering
using System.Drawing.Drawing2D;            // SmoothingMode for anti-aliased collision and route-shape bitmaps
using System.Drawing.Imaging;              // PixelFormat.Format32bppArgb for off-screen sky-view bitmap caching
using System.IO;                           // Reading .nbl map archive files from DATA\Scene and Scene2
using System.Linq;                         // LINQ queries over NBL entries, collision triangles, and obj_param rows
using NpcViewer;                           // Shared Nbl / Bin big-endian binary readers

namespace MissionImporter
{
    /// <summary>
    /// What a map file of the game holds that a mission can use (read from the player's own DATA\Scene and Scene2):
    /// collision.ynr, the floor (12-byte vertices, 16-byte triangles; its pointers count from the archive's body), LndRoute.rel, the walking
    /// routes (0x94-byte nodes: position at +0x84, radius at +0x44), and the object models it carries (boxes, doors, warp pads, save points...).
    /// The map file places no objects and has no player start of its own: in this beta the server sends those (set_r0.rel).
    /// </summary>
    public sealed class MapData
    {
        public string File, Path;
        public readonly List<(Vector3 A, Vector3 B, Vector3 C, bool Floor)> Tris = new List<(Vector3, Vector3, Vector3, bool)>();
        public readonly List<(float X, float Y, float Z, float R)> Route = new List<(float, float, float, float)>();
        public readonly List<string> Objects = new List<string>();
        /// <summary>
        /// The objects this beta map carries ready to place (2026-11-23: 'read the unique objects that can be placed for each different map file for just the
        /// beta files'): its obj_param.ynr rows with the model each shows (entry +0 -> +8 the model's name; a row with no model of its own, a laser wall, +0x10 -> +0xC),
        /// grouped by sheets/map_objects.json. Empty for a PSP map.
        /// </summary>
        public readonly List<(int Row, string Name)> Things = new List<(int, string)>();
        public bool Beta => Path != null && Path.IndexOf("DLC-PSP", StringComparison.OrdinalIgnoreCase) < 0 && !Path.EndsWith(".psp", StringComparison.OrdinalIgnoreCase);
        /// <summary>The map the property list's model choices come from (the block shown on the sky view).</summary>
        public static MapData Shown;
        /// <summary>When true, snaps near-zero floating-point floor heights (e.g. 4.87E-13) cleanly to 0 and defaults newly spawned objects to Y = 0; when false, preserves raw legacy barycentric floor heights for PSU coordinate compatibility.</summary>
        public static bool NormalizeHeight = true;
        public static float NormalizeY(float y) => NormalizeHeight && Math.Abs(y) < 1e-4f ? 0f : y;
        public static PsuServer.Generated.Zones.MapObjectKind KindOf(int row) => PsuServer.Generated.Zones.MapObjectKinds.FirstOrDefault(k => row >= k.First && row <= k.Last);
        /// <summary>The model numbers this map has for a kind the editor places (map_objects.json model_base): its boxes, doors, terminals, fence posts or laser walls.</summary>
        public List<int> ModelsOf(string kind)
        {
            var k = PsuServer.Generated.Zones.MapObjectKinds.FirstOrDefault(x => x.Id == kind);
            if (k == null || k.ModelBase < 0) return new List<int>();
            return Things.Where(t => t.Row >= k.First && t.Row <= k.Last).Select(t => t.Row - k.ModelBase).Distinct().OrderBy(n => n).ToList();
        }
        /// <summary>The full un-shortened model name a kind's number shows on this map ("ob_sk0_door01"), or null when none.</summary>
        public string RawNameOf(string kind, int model)
        {
            var k = PsuServer.Generated.Zones.MapObjectKinds.FirstOrDefault(x => x.Id == kind);
            if (k == null || k.ModelBase < 0) return null;
            var t = Things.FirstOrDefault(x => x.Row == k.ModelBase + model && x.Row >= k.First && x.Row <= k.Last);
            return string.IsNullOrEmpty(t.Name) ? null : t.Name;
        }
        /// <summary>The name of the model a kind's number shows on this map ("sk0_door01"), or null when the map has none.</summary>
        public string NameOf(string kind, int model)
        {
            var raw = RawNameOf(kind, model);
            return raw == null ? null : Short(raw);
        }
        public static string Short(string name) => name.StartsWith("ob_") && name.Length > 7 ? name.Substring(7) : name;
        /// <summary>The object rows its obj_param.ynr has (700 terminal, 800-849 fence posts, 850-899 laser walls...): what objects the game can show on it.</summary>
        public readonly HashSet<int> ObjRows = new HashSet<int>();
        public float MinX = float.MaxValue, MaxX = float.MinValue, MinZ = float.MaxValue, MaxZ = float.MinValue, MinY = float.MaxValue, MaxY = float.MinValue;
        public string Problem = "";
        public struct Vector3 { public float X, Y, Z; public Vector3(float x, float y, float z) { X = x; Y = y; Z = z; } }
        /// <summary>In-memory cache of parsed map files keyed by filename without extension.</summary>
        public static readonly Dictionary<string, MapData> Cache = new Dictionary<string, MapData>();
        public static MapData Load(string path)
        {
            string file = System.IO.Path.GetFileNameWithoutExtension(path);
            if (Cache.TryGetValue(file, out var have)) return have;
            var m = new MapData { File = file, Path = path };
            try
            {
                var bytes = System.IO.File.ReadAllBytes(path);
                bool beNbl = bytes.Length < 4 || bytes[3] == (byte)'B';
                var nbl = Nbl.Read(bytes);
                foreach (var f in nbl.Files)
                {
                    string n = f.Name;
                    if (n.StartsWith("ob_") || n.StartsWith("bx") || n.Contains("warp") || n.StartsWith("chkp") || n.StartsWith("healdv"))
                    {
                        string bare = n.Substring(0, n.LastIndexOf('.') < 0 ? n.Length : n.LastIndexOf('.'));
                        if (!m.Objects.Contains(bare)) m.Objects.Add(bare);
                    }
                }
                var col = nbl.Files.FirstOrDefault(f => f.Name == "collision.ynr");
                if (col != null) m.ReadCollision(nbl.Body, col.Pos);
                else m.Problem = "this map file has no floor (collision.ynr)";
                var op = nbl.Files.FirstOrDefault(f => f.Name == "obj_param.ynr");
                if (op != null)
                {
                    int root = (int)Bin.Be32(nbl.Body, op.Pos + 8) + op.Pos, n = (int)Bin.Be32(nbl.Body, root), toc = (int)Bin.Be32(nbl.Body, root + 4);   // toc: a body offset
                    for (int i = 0; i < n && toc + 8 * i + 4 <= nbl.Body.Length; i++) m.ObjRows.Add((int)Bin.Be32(nbl.Body, toc + 8 * i));
                    if (m.Beta)
                        for (int i = 0; i < n && toc + 8 * i + 8 <= nbl.Body.Length; i++)
                            m.Things.Add(((int)Bin.Be32(nbl.Body, toc + 8 * i), ModelName(nbl.Body, (int)Bin.Be32(nbl.Body, toc + 8 * i + 4))));
                }
                var route = nbl.Files.FirstOrDefault(f => f.Name == "LndRoute.rel");
                if (route != null) m.ReadRoute(nbl.Body, route.Pos, route.Size);
                m.LoadDoorModels(nbl, beNbl);
                m.LoadBoxModels(nbl, beNbl);
            }
            catch (Exception e) { m.Problem = e.Message; }
            return Cache[file] = m;
        }
        /// <summary>An obj_param row's model: the entry's first word leads to {.., .., name}; a row without (a laser wall) names its look in its state list.</summary>
        static string ModelName(byte[] body, int entry)
        {
            string At(long ptr)
            {
                if (ptr <= 0 || ptr >= body.Length) return null;
                int end = (int)ptr;
                while (end < body.Length && body[end] != 0 && end - ptr < 64) end++;
                if (end == ptr || end >= body.Length || body[end] != 0) return null;
                for (long i = ptr; i < end; i++) if (body[i] < 32 || body[i] > 126) return null;
                return System.Text.Encoding.ASCII.GetString(body, (int)ptr, end - (int)ptr);
            }
            long Word(long at) => at >= 0 && at + 4 <= body.Length ? Bin.Be32(body, (int)at) : 0;
            if (entry <= 0 || entry + 0x14 > body.Length) return "";
            long first = Word(entry);
            if (first != 0) return At(Word(first + 8)) ?? "";
            long states = Word(entry + 0x10);           // a laser wall: its look (ob_fxx_all_laser_blue) at +0x10 -> +4 -> +4 -> +0, its plain model at +0x10 -> +0xC
            return At(Word(Word(Word(states + 4) + 4))) ?? At(Word(states + 0xC)) ?? "";
        }
        /// <summary>Parses collision.ynr vertices and triangles, classifying upward-facing surfaces as walkable floor vs. walls.</summary>
        void ReadCollision(byte[] body, int pos)
        {
            int root = (int)Bin.Be32(body, pos + 8) + pos;
            int nv = (int)Bin.Be32(body, root), pv = (int)Bin.Be32(body, root + 4), nt = (int)Bin.Be32(body, root + 8), pt = (int)Bin.Be32(body, root + 12);
            if (nv <= 0 || nt <= 0 || pv < 0 || pt < 0 || pv + nv * 12 > body.Length || pt + nt * 16 > body.Length) { Problem = "its floor could not be read"; return; }
            var v = new Vector3[nv];
            for (int i = 0; i < nv; i++) v[i] = new Vector3(Bin.BeF(body, pv + i * 12), Bin.BeF(body, pv + i * 12 + 4), Bin.BeF(body, pv + i * 12 + 8));
            int down = 0;
            for (int i = 0; i < nt; i++)
            {
                int o = pt + i * 16, a = Bin.Be16(body, o), b = Bin.Be16(body, o + 2), c = Bin.Be16(body, o + 4);
                if (a >= nv || b >= nv || c >= nv) continue;
                Vector3 A = v[a], B = v[b], C = v[c];
                float ux = B.X - A.X, uy = B.Y - A.Y, uz = B.Z - A.Z, wx = C.X - A.X, wy = C.Y - A.Y, wz = C.Z - A.Z;
                float nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx;
                float len = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
                // a floor faces up: a corridor's roof faces down (PSP maps, which have no LndRoute.rel to tell them apart, 2026-11-20: Plant Recovery's
                // doors, warps and boxes were put on the roof, sn7005 floors face up at 0, roofs down at about 93; beta sn1200 the same)
                bool floor = len > 0 && ny / len > 0.5f;
                if (len > 0 && -ny / len > 0.5f) down++;
                Tris.Add((A, B, C, floor));
                foreach (var p in new[] { A, B, C })
                {
                    if (Math.Abs(p.X) > 50000 || Math.Abs(p.Z) > 50000) continue;
                    MinX = Math.Min(MinX, p.X); MaxX = Math.Max(MaxX, p.X); MinZ = Math.Min(MinZ, p.Z); MaxZ = Math.Max(MaxZ, p.Z);
                    if (floor) { MinY = Math.Min(MinY, p.Y); MaxY = Math.Max(MaxY, p.Y); }
                }
            }
            if (!Tris.Any(t => t.Floor) && down > 0)          // a map wound the other way round: its floors are the ones facing 'down'
            {
                for (int k = 0; k < Tris.Count; k++)
                {
                    var t = Tris[k];
                    float ux = t.B.X - t.A.X, uy = t.B.Y - t.A.Y, uz = t.B.Z - t.A.Z, wx = t.C.X - t.A.X, wy = t.C.Y - t.A.Y, wz = t.C.Z - t.A.Z;
                    float nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx, len = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
                    Tris[k] = (t.A, t.B, t.C, len > 0 && -ny / len > 0.5f);
                }
                MinY = Tris.Where(t => t.Floor).Select(t => Math.Min(t.A.Y, Math.Min(t.B.Y, t.C.Y))).DefaultIfEmpty(0).Min();
                MaxY = Tris.Where(t => t.Floor).Select(t => Math.Max(t.A.Y, Math.Max(t.B.Y, t.C.Y))).DefaultIfEmpty(0).Max();
            }
        }
        /// <summary>Parses LndRoute.rel 0x94-byte walking route nodes (+0x84 XYZ position, +0x44 node radius).</summary>
        void ReadRoute(byte[] body, int pos, int size)
        {
            for (int o = 0x10; o + 0x94 <= size; o += 0x94)
            {
                float x = Bin.BeF(body, pos + o + 0x84), y = Bin.BeF(body, pos + o + 0x88), z = Bin.BeF(body, pos + o + 0x8C), r = Bin.BeF(body, pos + o + 0x44);
                if (Math.Abs(x) < 20000 && Math.Abs(z) < 20000 && Math.Abs(y) < 5000 && r > 0 && r < 2000) Route.Add((x, y, z, r));
            }
        }
        /// <summary>The floor heights under a point, highest first (a map with floors above each other has several).</summary>
        public List<float> FloorsAt(float x, float z)
        {
            var ys = new List<float>();
            foreach (var t in Tris)
            {
                if (!t.Floor) continue;
                var A = t.A; var B = t.B; var C = t.C;
                float d0 = (B.Z - C.Z) * (A.X - C.X) + (C.X - B.X) * (A.Z - C.Z);
                if (Math.Abs(d0) < 1e-6) continue;
                float l1 = ((B.Z - C.Z) * (x - C.X) + (C.X - B.X) * (z - C.Z)) / d0;
                float l2 = ((C.Z - A.Z) * (x - C.X) + (A.X - C.X) * (z - C.Z)) / d0;
                float l3 = 1 - l1 - l2;
                if (l1 >= -1e-4 && l2 >= -1e-4 && l3 >= -1e-4)
                    ys.Add(NormalizeY(l1 * A.Y + l2 * B.Y + l3 * C.Y));
            }
            return ys.Distinct().OrderByDescending(y => y).ToList();
        }
        /// <summary>The floor height nearest a given height under a point (or the highest), or null over no floor.</summary>
        public float? FloorNear(float x, float z, float? near = null)
        {
            var ys = FloorsAt(x, z);
            if (ys.Count == 0) return null;
            return near.HasValue ? ys.OrderBy(y => Math.Abs(y - near.Value)).First() : ys[0];
        }
        /// <summary>
        /// The floor players walk on under a point: the floor nearest the height of the map's closest walking route (routes run at floor level), so a
        /// corridor's roof, which the collision also holds as an upward surface (Unsafe Passage: floor 0, roof about 93), is never taken for it.
        /// A map without routes takes the floor nearest the given height.
        /// </summary>
        public float? Ground(float x, float z, float? near = null)
        {
            if (Route.Count > 0) near = Route.OrderBy(r => (r.X - x) * (r.X - x) + (r.Z - z) * (r.Z - z)).First().Y;
            return FloorNear(x, z, near);
        }
        /// <summary>Open, walkable ground: floor here and at four points around it (radius r), all within a step of each other.</summary>
        public bool Open(float x, float z, float r, out float y, float? near = null)
        {
            y = 0;
            var c = FloorNear(x, z, near);
            if (c == null) return false;
            y = c.Value;
            foreach (var (dx, dz) in new[] { (r, 0f), (-r, 0f), (0f, r), (0f, -r) })
            {
                var f = FloorNear(x + dx, z + dz, c.Value);
                if (f == null || Math.Abs(f.Value - c.Value) > 6) return false;
            }
            return true;
        }
        /// <summary>Returns a short comma-separated summary of built-in object types discovered in the map archive.</summary>
        public string ObjectNote()
        {
            var parts = new List<string>();
            if (Objects.Any(o => o.Contains("gareki"))) parts.Add("rubble");
            if (Objects.Any(o => o.Contains("contena"))) parts.Add("containers");
            if (Objects.Any(o => o.Contains("caprea") || o.Contains("bxb_prm"))) parts.Add("capsules");
            if (Objects.Any(o => o.Contains("door"))) parts.Add("doors");
            if (Objects.Any(o => o.Contains("warp"))) parts.Add("warp pads");
            if (Objects.Any(o => o.Contains("savepoint"))) parts.Add("save point");
            if (Objects.Any(o => o.Contains("key"))) parts.Add("keys");
            if (Objects.Any(o => o.Contains("switch"))) parts.Add("switches");
            return parts.Count > 0 ? string.Join(", ", parts) : "no objects of its own";
        }
        readonly Dictionary<int, Bitmap> skyCache = new Dictionary<int, Bitmap>();
        float skyScale;
        /// <summary>
        /// Height Detection heat map color for a Y coordinate: 0 height is green by default, lower than 0 (-Y) fades to red,
        /// and higher than 0 (+Y) fades to blue.
        /// </summary>
        public static Color HeatColor(float y, float minY, float maxY)
        {
            float negSpan = Math.Max(24f, Math.Abs(Math.Min(minY, -1f)));
            float posSpan = Math.Max(24f, Math.Max(maxY, 1f));
            float r = 0f, g = 255f, b = 0f;
            if (y < 0f)
            {
                float t = Math.Min(1f, -y / negSpan);
                if (t < 0.45f) { r = 255f * (t / 0.45f); g = 255f; b = 0f; }
                else if (t < 0.80f) { r = 255f; g = 255f - 140f * ((t - 0.45f) / 0.35f); b = 0f; }
                else { float u = (t - 0.80f) / 0.20f; r = 255f - 25f * u; g = 115f - 100f * u; b = 10f * u; }
            }
            else if (y > 0f)
            {
                float t = Math.Min(1f, y / posSpan);
                if (t < 0.45f) { r = 0f; g = 255f; b = 255f * (t / 0.45f); }
                else if (t < 0.80f) { r = 0f; g = 255f - 140f * ((t - 0.45f) / 0.35f); b = 255f; }
                else { float u = (t - 0.80f) / 0.20f; r = 15f * u; g = 115f - 90f * u; b = 255f - 15f * u; }
            }
            return Color.FromArgb(255,
                Math.Max(0, Math.Min(255, (int)Math.Round(r))),
                Math.Max(0, Math.Min(255, (int)Math.Round(g))),
                Math.Max(0, Math.Min(255, (int)Math.Round(b))));
        }
        /// <summary>
        /// Default PSU minimap color (#7F9191) when Height Detection is off, keeping the height-based brightness fade
        /// untouched so lower parts of the map fade darker.
        /// </summary>
        public static Color MinimapColor(float y, float minY, float maxY)
        {
            const float baseR = 0x7F, baseG = 0x91, baseB = 0x91;     // #7F9191 (PSU in-game minimap color)
            float span = maxY - minY;
            float brightness;
            if (span < 0.5f)
            {
                brightness = 1f;
            }
            else
            {
                float k = Math.Max(0f, Math.Min(1f, (y - minY) / span));
                // Matches the original MissionImporter height brightness curve (lower parts fade darker) while keeping #7F9191 hue
                brightness = 0.61f + 0.72f * k;
            }
            return Color.FromArgb(255,
                Math.Max(0, Math.Min(255, (int)Math.Round(baseR * brightness))),
                Math.Max(0, Math.Min(255, (int)Math.Round(baseG * brightness))),
                Math.Max(0, Math.Min(255, (int)Math.Round(baseB * brightness))));
        }
        /// <summary>The map seen from above using default PSU minimap settings (floor collision on, wall collision off, Height Detection off).</summary>
        public Bitmap Sky(out float scale, out float originX, out float originZ) => Sky(out scale, out originX, out originZ, true, false, false);
        /// <summary>
        /// The map seen from above with separate Floor and Wall collision toggles and optional Height Detection heat map.
        /// Drawn and cached once per toggle combination per map.
        /// </summary>
        public Bitmap Sky(out float scale, out float originX, out float originZ, bool showFloor, bool showWall, bool heightDetection)
        {
            originX = MinX; originZ = MinZ;
            int key = (showFloor ? 1 : 0) | (showWall ? 2 : 0) | (heightDetection ? 4 : 0);
            if (skyCache.TryGetValue(key, out var cached)) { scale = skyScale; return cached; }
            float w = Math.Max(1, MaxX - MinX), h = Math.Max(1, MaxZ - MinZ);
            scale = Math.Min(2048f / w, 2048f / h);
            skyScale = scale;
            int bw = Math.Max(16, (int)(w * scale) + 2), bh = Math.Max(16, (int)(h * scale) + 2);
            var bmp = new Bitmap(bw, bh, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(24, 24, 30));
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float ylo = MinY == float.MaxValue ? 0 : MinY;
                float yhi = MaxY == float.MinValue ? ylo : MaxY;
                float s = scale, ox = MinX, oz = MinZ;
                PointF P(Vector3 v) => new PointF((v.X - ox) * s, (v.Z - oz) * s);
                if (showWall)
                {
                    if (heightDetection)
                    {
                        foreach (var t in Tris.Where(t => !t.Floor).OrderBy(t => t.A.Y + t.B.Y + t.C.Y))
                        {
                            float midY = (t.A.Y + t.B.Y + t.C.Y) / 3f;
                            var hc = HeatColor(midY, ylo, yhi);
                            var col = Color.FromArgb(200, (int)(hc.R * 0.6f), (int)(hc.G * 0.6f), (int)(hc.B * 0.6f));
                            var pts = new[] { P(t.A), P(t.B), P(t.C) };
                            using (var b = new SolidBrush(col)) g.FillPolygon(b, pts);
                            using (var pen = new Pen(Color.FromArgb(170, hc), 1f)) g.DrawPolygon(pen, pts);
                        }
                    }
                    else
                    {
                        using (var wall = new SolidBrush(Color.FromArgb(60, 64, 76)))
                        using (var wallEdge = new Pen(Color.FromArgb(145, 115, 125, 145), 1f))
                            foreach (var t in Tris.Where(t => !t.Floor))
                            {
                                var pts = new[] { P(t.A), P(t.B), P(t.C) };
                                g.FillPolygon(wall, pts);
                                g.DrawPolygon(wallEdge, pts);
                            }
                    }
                }
                if (showFloor)
                {
                    foreach (var t in Tris.Where(t => t.Floor).OrderBy(t => t.A.Y + t.B.Y + t.C.Y))
                    {
                        float midY = (t.A.Y + t.B.Y + t.C.Y) / 3f;
                        var col = heightDetection ? HeatColor(midY, ylo, yhi) : MinimapColor(midY, ylo, yhi);
                        using (var b = new SolidBrush(col)) g.FillPolygon(b, new[] { P(t.A), P(t.B), P(t.C) });
                    }
                }
            }
            return skyCache[key] = bmp;
        }
        /// <summary>Traced and filled concave shape built from the map's walking route nodes (LndRoute.rel), separate from floor and wall collision.</summary>
        public sealed class RouteShapeData
        {
            public readonly List<(Vector3 A, Vector3 B, Vector3 C)> Tris = new List<(Vector3, Vector3, Vector3)>();
            public readonly List<(Vector3 A, Vector3 B)> Outline = new List<(Vector3, Vector3)>();
            public readonly List<(Vector3 A, Vector3 B)> Connectors = new List<(Vector3, Vector3)>();
        }
        RouteShapeData routeShape;
        struct RouteTriIdx { public int A, B, C; public double Ux, Uz, R2, R; }
        /// <summary>Computes the 2D XZ circumcircle of three route points for Bowyer-Watson Delaunay triangulation.</summary>
        static bool TryCircumcircle(List<Vector3> pts, int a, int b, int c, out RouteTriIdx tri)
        {
            var pa = pts[a]; var pb = pts[b]; var pc = pts[c];
            double ax = pa.X, az = pa.Z, bx = pb.X, bz = pb.Z, cx = pc.X, cz = pc.Z;
            double d = 2.0 * (ax * (bz - cz) + bx * (cz - az) + cx * (az - bz));
            if (Math.Abs(d) < 1e-8) { tri = default(RouteTriIdx); return false; }
            double a2 = ax * ax + az * az, b2 = bx * bx + bz * bz, c2 = cx * cx + cz * cz;
            double ux = (a2 * (bz - cz) + b2 * (cz - az) + c2 * (az - bz)) / d;
            double uz = (a2 * (cx - bx) + b2 * (ax - cx) + c2 * (bx - ax)) / d;
            double r2 = (ax - ux) * (ax - ux) + (az - uz) * (az - uz);
            tri = new RouteTriIdx { A = a, B = b, C = c, Ux = ux, Uz = uz, R2 = r2, R = Math.Sqrt(r2) };
            return true;
        }
        static long EdgeKey(int u, int v) => u < v ? ((long)u << 32) | (uint)v : ((long)v << 32) | (uint)u;
        /// <summary>
        /// Builds and caches a concave shape traced and filled from Route (LndRoute.rel) nodes via 2D Delaunay triangulation + adaptive Alpha-Shape filtering.
        /// Preserves corridors, loops, rooms, and pillar holes without stretching across empty voids.
        /// </summary>
        public RouteShapeData GetRouteShape()
        {
            if (routeShape != null) return routeShape;
            var shape = new RouteShapeData();
            // 1. Deduplicate near-coincident XZ nodes so stacked route points never create zero-area triangles
            var pts = new List<Vector3>();
            foreach (var r in Route)
            {
                bool dup = false;
                for (int i = 0; i < pts.Count; i++)
                {
                    float dx = pts[i].X - r.X, dz = pts[i].Z - r.Z;
                    if (dx * dx + dz * dz < 1f) { dup = true; break; }
                }
                if (!dup) pts.Add(new Vector3(r.X, r.Y, r.Z));
            }
            if (pts.Count < 2) return routeShape = shape;
            if (pts.Count == 2) { shape.Connectors.Add((pts[0], pts[1])); return routeShape = shape; }
            // 2. Adaptive local spacing from 80th percentile of each node's 2nd-nearest neighbor distance
            var d2 = new List<double>(pts.Count);
            for (int i = 0; i < pts.Count; i++)
            {
                double b1 = double.MaxValue, b2 = double.MaxValue;
                for (int j = 0; j < pts.Count; j++)
                {
                    if (i == j) continue;
                    double dx = pts[i].X - pts[j].X, dz = pts[i].Z - pts[j].Z;
                    double dist = Math.Sqrt(dx * dx + dz * dz);
                    if (dist < b1) { b2 = b1; b1 = dist; }
                    else if (dist < b2) b2 = dist;
                }
                if (b2 < double.MaxValue) d2.Add(b2);
            }
            d2.Sort();
            double step = Math.Max(24.0, d2.Count > 0 ? d2[Math.Min(d2.Count - 1, (int)(d2.Count * 0.80))] : 60.0);
            double maxTriEdge = step * 2.05;
            double maxCircumR = step * 1.38;
            double maxConnectorEdge = step * 1.75;
            // 3. Enclosing super-triangle
            double loX = double.MaxValue, hiX = double.MinValue, loZ = double.MaxValue, hiZ = double.MinValue;
            foreach (var p in pts) { if (p.X < loX) loX = p.X; if (p.X > hiX) hiX = p.X; if (p.Z < loZ) loZ = p.Z; if (p.Z > hiZ) hiZ = p.Z; }
            double midX = (loX + hiX) * 0.5, midZ = (loZ + hiZ) * 0.5;
            double delta = Math.Max(hiX - loX, hiZ - loZ) * 10.0 + 1000.0;
            int n = pts.Count;
            var work = new List<Vector3>(pts)
            {
                new Vector3((float)(midX - 2.0 * delta), 0, (float)(midZ - delta)),
                new Vector3((float)midX, 0, (float)(midZ + 2.0 * delta)),
                new Vector3((float)(midX + 2.0 * delta), 0, (float)(midZ - delta))
            };
            if (!TryCircumcircle(work, n, n + 1, n + 2, out var superTri)) return routeShape = shape;
            var tris = new List<RouteTriIdx> { superTri };
            // 4. Bowyer-Watson incremental Delaunay insertion
            for (int i = 0; i < n; i++)
            {
                var p = work[i];
                var bad = new List<RouteTriIdx>();
                var keep = new List<RouteTriIdx>(tris.Count);
                for (int t = 0; t < tris.Count; t++)
                {
                    var tr = tris[t];
                    double dx = p.X - tr.Ux, dz = p.Z - tr.Uz;
                    if (dx * dx + dz * dz <= tr.R2 + 1e-6) bad.Add(tr);
                    else keep.Add(tr);
                }
                var cavity = new Dictionary<long, (int U, int V, int Count)>();
                void AddCavityEdge(int u, int v)
                {
                    long k = EdgeKey(u, v);
                    if (cavity.TryGetValue(k, out var cur)) cavity[k] = (cur.U, cur.V, cur.Count + 1);
                    else cavity[k] = (u, v, 1);
                }
                foreach (var tr in bad) { AddCavityEdge(tr.A, tr.B); AddCavityEdge(tr.B, tr.C); AddCavityEdge(tr.C, tr.A); }
                foreach (var kv in cavity)
                    if (kv.Value.Count == 1 && TryCircumcircle(work, kv.Value.U, kv.Value.V, i, out var nt)) keep.Add(nt);
                tris = keep;
            }
            // 5. Drop super-triangle vertices and filter via Alpha-Shape criterion
            double Dist(int u, int v) { double dx = pts[u].X - pts[v].X, dz = pts[u].Z - pts[v].Z; return Math.Sqrt(dx * dx + dz * dz); }
            var triEdgeCounts = new Dictionary<long, (int U, int V, int Count)>();
            var allEdges = new Dictionary<long, (int U, int V)>();
            foreach (var tr in tris)
            {
                if (tr.A >= n || tr.B >= n || tr.C >= n) continue;
                allEdges[EdgeKey(tr.A, tr.B)] = (tr.A, tr.B);
                allEdges[EdgeKey(tr.B, tr.C)] = (tr.B, tr.C);
                allEdges[EdgeKey(tr.C, tr.A)] = (tr.C, tr.A);
                double maxLen = Math.Max(Dist(tr.A, tr.B), Math.Max(Dist(tr.B, tr.C), Dist(tr.C, tr.A)));
                if (maxLen <= maxTriEdge && tr.R <= maxCircumR)
                {
                    shape.Tris.Add((pts[tr.A], pts[tr.B], pts[tr.C]));
                    foreach (var e in new[] { (tr.A, tr.B), (tr.B, tr.C), (tr.C, tr.A) })
                    {
                        long k = EdgeKey(e.Item1, e.Item2);
                        if (triEdgeCounts.TryGetValue(k, out var cur)) triEdgeCounts[k] = (cur.U, cur.V, cur.Count + 1);
                        else triEdgeCounts[k] = (e.Item1, e.Item2, 1);
                    }
                }
            }
            shape.Tris.Sort((x, y) => (x.A.Y + x.B.Y + x.C.Y).CompareTo(y.A.Y + y.B.Y + y.C.Y));
            foreach (var kv in triEdgeCounts)
                if (kv.Value.Count == 1) shape.Outline.Add((pts[kv.Value.U], pts[kv.Value.V]));
            foreach (var kv in allEdges)
                if (!triEdgeCounts.ContainsKey(kv.Key) && Dist(kv.Value.U, kv.Value.V) <= maxConnectorEdge)
                    shape.Connectors.Add((pts[kv.Value.U], pts[kv.Value.V]));
            return routeShape = shape;
        }
        /// <summary>A deduplicated floor or vertical vertex edge used by Snapping, together with its exact zero-cleaned midpoint.</summary>
        public struct SnapLine { public Vector3 A, B, Mid; public bool IsFloor; }
        List<SnapLine> floorLines, wallLines;
        static float CleanZero(float v) => Math.Abs(v) < 1e-4f ? 0f : v;
        /// <summary>Deduplicates collision triangle edges into unique <see cref="SnapLine"/> segments with clean zeroed midpoints.</summary>
        List<SnapLine> CollectLines(bool floor)
        {
            var list = new List<SnapLine>();
            var seen = new HashSet<string>();
            void Add(Vector3 a, Vector3 b)
            {
                float dx = b.X - a.X, dy = b.Y - a.Y, dz = b.Z - a.Z;
                if (dx * dx + dy * dy + dz * dz < 0.25f) return;
                if (floor && dx * dx + dz * dz < 0.25f) return;
                string ka = ((int)Math.Round(a.X * 20)) + "," + ((int)Math.Round(a.Y * 20)) + "," + ((int)Math.Round(a.Z * 20));
                string kb = ((int)Math.Round(b.X * 20)) + "," + ((int)Math.Round(b.Y * 20)) + "," + ((int)Math.Round(b.Z * 20));
                string key = string.CompareOrdinal(ka, kb) < 0 ? ka + "|" + kb : kb + "|" + ka;
                if (!seen.Add(key)) return;
                var mid = new Vector3(CleanZero((a.X + b.X) * 0.5f), (a.Y + b.Y) * 0.5f, CleanZero((a.Z + b.Z) * 0.5f));
                list.Add(new SnapLine { A = a, B = b, Mid = mid, IsFloor = floor });
            }
            foreach (var t in Tris)
            {
                if (t.Floor != floor) continue;
                Add(t.A, t.B);
                Add(t.B, t.C);
                Add(t.C, t.A);
            }
            return list;
        }
        /// <summary>Cached deduplicated floor collision triangle edges (horizontal, vertical, and diagonal vertex lines on the floor).</summary>
        public List<SnapLine> GetFloorLines() => floorLines ?? (floorLines = CollectLines(true));
        /// <summary>Cached deduplicated wall collision triangle edges (including vertical corner lines in 3D View).</summary>
        public List<SnapLine> GetWallLines() => wallLines ?? (wallLines = CollectLines(false));
        /// <summary>A 3D door model loaded directly from this map's NBL archive (.ynj / .xnj), or an architectural PSU door fallback if none is embedded.</summary>
        public sealed class DoorModelMesh
        {
            public string SourceName = "fallback-door";
            public bool FromGameFile;
            public float Width = 62f, Height = 46f, Depth = 12f;
            /// <summary>Part: 0 = frame/body, 1 = door panel, 2 = illuminated trim/status bar.</summary>
            public readonly List<(Vector3 A, Vector3 B, Vector3 C, float Shade, byte Part)> Tris = new List<(Vector3, Vector3, Vector3, float, byte)>();
        }
        /// <summary>Named visual box/container mesh option shown in the editor's Switch Box Model menu.</summary>
        public sealed class BoxMeshChoice
        {
            public string Label;
            public DoorModelMesh Mesh;
        }
        readonly Dictionary<int, DoorModelMesh> doorMeshes = new Dictionary<int, DoorModelMesh>();
        readonly Dictionary<int, DoorModelMesh> boxMeshes = new Dictionary<int, DoorModelMesh>();
        readonly List<BoxMeshChoice> archiveBoxChoices = new List<BoxMeshChoice>();
        List<BoxMeshChoice> allBoxChoices;
        DoorModelMesh defaultDoorMesh, defaultBoxMesh;
        static DoorModelMesh fallbackDoorMesh;
        static readonly Dictionary<int, DoorModelMesh> fallbackBoxMeshes = new Dictionary<int, DoorModelMesh>();
        /// <summary>Editor-only visual override index (-1 = Auto by box Model ID; 0+ = entry in <see cref="GetBoxMeshChoices"/>). Never saved or sent to the game.</summary>
        public int BoxVisualIndex { get; set; } = -1;
        /// <summary>Returns this map's 3D door model for the given door model number (falls back to the map's primary door .ynj or procedural PSU bulkhead door).</summary>
        public DoorModelMesh GetDoorMesh(int model)
        {
            if (doorMeshes.TryGetValue(model, out var exact)) return exact;
            if (defaultDoorMesh != null) return defaultDoorMesh;
            return fallbackDoorMesh ?? (fallbackDoorMesh = BuildFallbackDoorMesh());
        }
        /// <summary>Returns all visual 3D box/container model choices available for this map in the editor (archive .ynj/.xnj assets + procedural PSU presets).</summary>
        public List<BoxMeshChoice> GetBoxMeshChoices()
        {
            if (allBoxChoices != null) return allBoxChoices;
            var list = new List<BoxMeshChoice>(archiveBoxChoices);
            foreach (var preset in new[]
            {
                (Model: 10, Label: "PSU Container (editor visual)"),
                (Model: 20, Label: "PSU Photon Capsule (editor visual)"),
                (Model: 4,  Label: "PSU Hay Bale (editor visual)"),
                (Model: 0,  Label: "PSU Rubble / Debris (editor visual)")
            })
            {
                if (!fallbackBoxMeshes.TryGetValue(preset.Model, out var fb))
                    fallbackBoxMeshes[preset.Model] = fb = BuildFallbackBoxMesh(preset.Model);
                list.Add(new BoxMeshChoice { Label = preset.Label, Mesh = fb });
            }
            return allBoxChoices = list;
        }
        /// <summary>Returns the human-readable name of the active editor-only visual box model override (or "Auto").</summary>
        public string ActiveVisualBoxLabel()
        {
            var choices = GetBoxMeshChoices();
            return BoxVisualIndex >= 0 && BoxVisualIndex < choices.Count ? choices[BoxVisualIndex].Label : "Auto (by Box Model ID)";
        }
        /// <summary>Returns this map's 3D box/container model for the given box model number (respecting editor-only <see cref="BoxVisualIndex"/> when set).</summary>
        public DoorModelMesh GetBoxMesh(int model)
        {
            if (BoxVisualIndex >= 0)
            {
                var choices = GetBoxMeshChoices();
                if (BoxVisualIndex < choices.Count) return choices[BoxVisualIndex].Mesh;
            }
            if (boxMeshes.TryGetValue(model, out var exact)) return exact;
            if (model != 0 && model != 4 && model != 5 && model != 20 && model != 40 && defaultBoxMesh != null) return defaultBoxMesh;
            if (!fallbackBoxMeshes.TryGetValue(model, out var fb))
                fallbackBoxMeshes[model] = fb = BuildFallbackBoxMesh(model);
            return fb;
        }
        /// <summary>Extracts embedded Sega NN-Conversion (.ynj / .xnj) 3D door meshes from the map's NBL archive and maps them by model ID.</summary>
        void LoadDoorModels(Nbl nbl, bool beNbl)
        {
            if (nbl == null || nbl.Body == null || nbl.Body.Length < 64) return;
            var modelEntries = nbl.Files.Where(f =>
                f.Name.EndsWith(".ynj", StringComparison.OrdinalIgnoreCase) ||
                f.Name.EndsWith(".xnj", StringComparison.OrdinalIgnoreCase)).ToList();
            if (modelEntries.Count == 0) return;
            NblEntry FindModelEntry(string rawName)
            {
                if (string.IsNullOrEmpty(rawName)) return null;
                string bare = rawName.EndsWith(".ynj", StringComparison.OrdinalIgnoreCase) || rawName.EndsWith(".xnj", StringComparison.OrdinalIgnoreCase)
                    ? rawName.Substring(0, rawName.Length - 4) : rawName;
                string shortName = Short(bare);
                return modelEntries.FirstOrDefault(f =>
                        f.Name.Equals(bare + ".ynj", StringComparison.OrdinalIgnoreCase) ||
                        f.Name.Equals(bare + ".xnj", StringComparison.OrdinalIgnoreCase))
                    ?? modelEntries.FirstOrDefault(f =>
                        f.Name.IndexOf(bare, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        (shortName.Length >= 4 && f.Name.IndexOf(shortName, StringComparison.OrdinalIgnoreCase) >= 0));
            }
            var parsedByFile = new Dictionary<string, DoorModelMesh>(StringComparer.OrdinalIgnoreCase);
            DoorModelMesh ParseEntry(NblEntry entry)
            {
                if (entry == null) return null;
                if (parsedByFile.TryGetValue(entry.Name, out var cached)) return cached;
                var mesh = ParseNnModel(nbl.Body, entry.Pos, entry.Size, entry.Name, beNbl);
                parsedByFile[entry.Name] = mesh;
                return mesh;
            }
            // 1. Load each exact door variant listed in this map's obj_param.ynr
            foreach (int modelId in ModelsOf("door"))
            {
                var entry = FindModelEntry(RawNameOf("door", modelId));
                var mesh = ParseEntry(entry);
                if (mesh != null && mesh.Tris.Count > 0)
                {
                    doorMeshes[modelId] = mesh;
                    if (defaultDoorMesh == null) defaultDoorMesh = mesh;
                }
            }
            // 2. Also discover any door .ynj/.xnj models carried directly by the archive (e.g. PSP maps or default model 0)
            var looseDoors = modelEntries.Where(f => f.Name.IndexOf("door", StringComparison.OrdinalIgnoreCase) >= 0).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
            for (int i = 0; i < looseDoors.Count; i++)
            {
                var mesh = ParseEntry(looseDoors[i]);
                if (mesh == null || mesh.Tris.Count == 0) continue;
                if (defaultDoorMesh == null) defaultDoorMesh = mesh;
                if (!doorMeshes.ContainsKey(i)) doorMeshes[i] = mesh;
            }
        }
        /// <summary>Extracts embedded Sega NN-Conversion (.ynj / .xnj) 3D box/container/crate/capsule/rubble meshes from the map's NBL archive and maps them by model ID.</summary>
        void LoadBoxModels(Nbl nbl, bool beNbl)
        {
            if (nbl == null || nbl.Body == null || nbl.Body.Length < 64) return;
            var modelEntries = nbl.Files.Where(f =>
                f.Name.EndsWith(".ynj", StringComparison.OrdinalIgnoreCase) ||
                f.Name.EndsWith(".xnj", StringComparison.OrdinalIgnoreCase)).ToList();
            if (modelEntries.Count == 0) return;
            NblEntry FindModelEntry(string rawName)
            {
                if (string.IsNullOrEmpty(rawName)) return null;
                string bare = rawName.EndsWith(".ynj", StringComparison.OrdinalIgnoreCase) || rawName.EndsWith(".xnj", StringComparison.OrdinalIgnoreCase)
                    ? rawName.Substring(0, rawName.Length - 4) : rawName;
                string shortName = Short(bare);
                return modelEntries.FirstOrDefault(f =>
                        f.Name.Equals(bare + ".ynj", StringComparison.OrdinalIgnoreCase) ||
                        f.Name.Equals(bare + ".xnj", StringComparison.OrdinalIgnoreCase))
                    ?? modelEntries.FirstOrDefault(f =>
                        f.Name.IndexOf(bare, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        (shortName.Length >= 4 && f.Name.IndexOf(shortName, StringComparison.OrdinalIgnoreCase) >= 0));
            }
            var parsedByFile = new Dictionary<string, DoorModelMesh>(StringComparer.OrdinalIgnoreCase);
            DoorModelMesh ParseEntry(NblEntry entry)
            {
                if (entry == null) return null;
                if (parsedByFile.TryGetValue(entry.Name, out var cached)) return cached;
                var mesh = ParseNnModel(nbl.Body, entry.Pos, entry.Size, entry.Name, beNbl);
                parsedByFile[entry.Name] = mesh;
                return mesh;
            }
            void AddArchiveChoice(string label, DoorModelMesh mesh)
            {
                if (mesh == null || mesh.Tris.Count == 0) return;
                if (!archiveBoxChoices.Any(c => string.Equals(c.Mesh.SourceName, mesh.SourceName, StringComparison.OrdinalIgnoreCase)))
                    archiveBoxChoices.Add(new BoxMeshChoice { Label = label, Mesh = mesh });
            }
            // 1. Load each exact box/container variant listed in this map's obj_param.ynr (rows 100-199)
            foreach (int modelId in ModelsOf("box"))
            {
                string raw = RawNameOf("box", modelId);
                var entry = FindModelEntry(raw);
                var mesh = ParseEntry(entry);
                if (mesh != null && mesh.Tris.Count > 0)
                {
                    boxMeshes[modelId] = mesh;
                    AddArchiveChoice(mesh.SourceName + " (model " + modelId + ")", mesh);
                    if (modelId == 10 || (modelId != 0 && defaultBoxMesh == null)) defaultBoxMesh = mesh;
                }
            }
            // 2. Also discover loose container/box/crate/rubble/capsule .ynj/.xnj models carried directly by the archive (e.g. Ruins/Relics or PSP maps)
            bool IsBoxAsset(string name)
            {
                string ln = name.ToLowerInvariant();
                if (ln.Contains("door") || ln.Contains("terminal") || ln.Contains("laser") || ln.Contains("fence") || ln.Contains("warp")) return false;
                return ln.StartsWith("bx") || ln.Contains("bxx") || ln.Contains("contena") || ln.Contains("container")
                    || ln.Contains("caprea") || ln.Contains("capsule") || ln.Contains("gareki") || ln.Contains("hay")
                    || ln.Contains("crate") || ln.Contains("_box");
            }
            var looseBoxes = modelEntries.Where(f => IsBoxAsset(f.Name)).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var entry in looseBoxes)
            {
                var mesh = ParseEntry(entry);
                if (mesh == null || mesh.Tris.Count == 0) continue;
                AddArchiveChoice(entry.Name, mesh);
                string ln = entry.Name.ToLowerInvariant();
                bool isDebris = ln.Contains("gareki") || ln.Contains("debris") || ln.Contains("rubble");
                bool isHay = ln.Contains("hay");
                bool isCapsule = ln.Contains("caprea") || ln.Contains("capsule");
                bool isContainer = ln.Contains("contena") || ln.Contains("container") || ln.Contains("crate") || ln.Contains("_box");
                int guessedId = isDebris ? 0 : isHay ? 4 : isCapsule ? 20 : 10;
                if (!boxMeshes.ContainsKey(guessedId)) boxMeshes[guessedId] = mesh;
                // Never let debris/rubble overwrite or become defaultBoxMesh if an actual container/crate exists
                if (!isDebris && (defaultBoxMesh == null || isContainer)) defaultBoxMesh = mesh;
            }
        }
        struct Mat4 { public float[] M; }
        static Mat4 MatIdentity() => new Mat4 { M = new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 } };
        static Mat4 MatMul(Mat4 a, Mat4 b)
        {
            var r = new float[16];
            for (int row = 0; row < 4; row++)
                for (int col = 0; col < 4; col++)
                    r[row * 4 + col] = a.M[row * 4 + 0] * b.M[0 * 4 + col] + a.M[row * 4 + 1] * b.M[1 * 4 + col]
                                     + a.M[row * 4 + 2] * b.M[2 * 4 + col] + a.M[row * 4 + 3] * b.M[3 * 4 + col];
            return new Mat4 { M = r };
        }
        static Mat4 MatTrs(float tx, float ty, float tz, double rx, double ry, double rz, float sx, float sy, float sz)
        {
            float cx = (float)Math.Cos(rx), sxr = (float)Math.Sin(rx);
            float cy = (float)Math.Cos(ry), syr = (float)Math.Sin(ry);
            float cz = (float)Math.Cos(rz), szr = (float)Math.Sin(rz);
            var mRx = new Mat4 { M = new float[] { 1, 0, 0, 0, 0, cx, -sxr, 0, 0, sxr, cx, 0, 0, 0, 0, 1 } };
            var mRy = new Mat4 { M = new float[] { cy, 0, syr, 0, 0, 1, 0, 0, -syr, 0, cy, 0, 0, 0, 0, 1 } };
            var mRz = new Mat4 { M = new float[] { cz, -szr, 0, 0, szr, cz, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 } };
            var mS = new Mat4 { M = new float[] { sx, 0, 0, 0, 0, sy, 0, 0, 0, 0, sz, 0, 0, 0, 0, 1 } };
            var mT = new Mat4 { M = new float[] { 1, 0, 0, tx, 0, 1, 0, ty, 0, 0, 1, tz, 0, 0, 0, 1 } };
            return MatMul(mT, MatMul(mRy, MatMul(mRz, MatMul(mRx, mS))));
        }
        static Vector3 MatPoint(Mat4 m, Vector3 v) => new Vector3(
            m.M[0] * v.X + m.M[1] * v.Y + m.M[2] * v.Z + m.M[3],
            m.M[4] * v.X + m.M[5] * v.Y + m.M[6] * v.Z + m.M[7],
            m.M[8] * v.X + m.M[9] * v.Y + m.M[10] * v.Z + m.M[11]);
        /// <summary>Computes simple directional lambertian shading intensity (0.42-1.0) for a 3D door mesh triangle.</summary>
        static float TriShade(Vector3 a, Vector3 b, Vector3 c)
        {
            float ux = b.X - a.X, uy = b.Y - a.Y, uz = b.Z - a.Z;
            float vx = c.X - a.X, vy = c.Y - a.Y, vz = c.Z - a.Z;
            float nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
            float len = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (len < 1e-6f) return 0.78f;
            float dot = Math.Abs((nx / len) * 0.35f + (ny / len) * 0.72f + (nz / len) * 0.60f);
            return 0.56f + 0.44f * Math.Min(1f, dot);
        }
        /// <summary>
        /// Based on SegaNN's .ynj / .xnj, NYOB / NXOB 3D model parser reading directly from an NBL archive body.
        /// Supports Xbox 360 Big-Endian and PC Little-Endian archives, both body-relative and chunk-relative offsets, triangle strips/lists, and node transforms.
        /// </summary>
        static DoorModelMesh ParseNnModel(byte[] body, int pos, int size, string sourceName, bool beNbl)
        {
            try
            {
                if (pos < 0 || size < 0x40 || pos + 0x40 > body.Length) return null;
                int end = Math.Min(body.Length, pos + size);
                // Find the NYOB / NXOB object chunk inside the entry
                int chunkPos = -1;
                bool be = beNbl;
                for (int p = pos; p + 12 <= end; p += 4)
                {
                    byte b0 = body[p], b1 = body[p + 1], b2 = body[p + 2], b3 = body[p + 3];
                    if (b0 == (byte)'N' && (b1 == (byte)'Y' || b1 == (byte)'X') && b2 == (byte)'O' && b3 == (byte)'B')
                    {
                        chunkPos = p;
                        be = b1 == (byte)'Y' || beNbl;
                        break;
                    }
                }
                if (chunkPos < 0) return null;
                uint U32(int o) => (o < 0 || o + 4 > body.Length) ? 0u : (be ? Bin.Be32(body, o) : BitConverter.ToUInt32(body, o));
                int I32(int o) => unchecked((int)U32(o));
                ushort U16(int o) => (o < 0 || o + 2 > body.Length) ? (ushort)0 : (be ? Bin.Be16(body, o) : BitConverter.ToUInt16(body, o));
                short I16(int o) => unchecked((short)U16(o));
                float F32(int o) => (o < 0 || o + 4 > body.Length) ? 0f : (be ? Bin.BeF(body, o) : BitConverter.ToSingle(body, o));
                bool ValidOff(int o, int need) => o >= 0 && o + need <= body.Length;
                int rawHdr = I32(chunkPos + 8);
                int root = -1;
                if (ValidOff(chunkPos + rawHdr, 0x40) && chunkPos + rawHdr >= chunkPos && chunkPos + rawHdr < end) root = chunkPos + rawHdr;
                else if (ValidOff(rawHdr, 0x40) && rawHdr >= pos && rawHdr < end) root = rawHdr;
                if (root < 0) return null;
                int vertGroupCount = I32(root + 0x18), vertGroupOff = I32(root + 0x1C);
                int faceGroupCount = I32(root + 0x20), faceGroupOff = I32(root + 0x24);
                int boneCount = I32(root + 0x28), boneOff = I32(root + 0x30);
                int drawCount = I32(root + 0x38), drawOff = I32(root + 0x3C);
                if (vertGroupCount <= 0 || vertGroupCount > 512 || faceGroupCount <= 0 || faceGroupCount > 512) return null;
                // Auto-detect whether internal pointers count from nbl.Body (0, standard PSU NBL) or from chunkPos
                int ptrBase = 0;
                if (ValidOff(vertGroupOff, vertGroupCount * 8) && vertGroupOff >= pos && vertGroupOff < end) ptrBase = 0;
                else if (ValidOff(chunkPos + vertGroupOff, vertGroupCount * 8) && chunkPos + vertGroupOff < end) ptrBase = chunkPos;
                else if (!ValidOff(vertGroupOff, vertGroupCount * 8)) return null;
                int Ptr(int raw)
                {
                    if (raw <= 0) return -1;
                    int p = ptrBase + raw;
                    if (p >= 0 && p < body.Length) return p;
                    if (ptrBase != chunkPos && chunkPos + raw >= 0 && chunkPos + raw < body.Length) return chunkPos + raw;
                    return -1;
                }
                // 1. Read bone node hierarchy transforms (auto-detecting 0x90 vs 0x80 node struct size)
                var nodeWorld = new Mat4[Math.Max(0, Math.Min(boneCount, 256))];
                int boneBase = Ptr(boneOff);
                if (nodeWorld.Length > 0 && boneBase >= 0)
                {
                    int nodeStride = 0x90;
                    if (nodeWorld.Length > 1 && ValidOff(boneBase + 0x80 + 12, 4))
                    {
                        short p90 = ValidOff(boneBase + 0x90 + 8, 2) ? I16(boneBase + 0x90 + 6) : (short)-999;
                        short p80 = I16(boneBase + 0x80 + 6);
                        if ((p90 < -1 || p90 >= nodeWorld.Length) && (p80 >= -1 && p80 < nodeWorld.Length)) nodeStride = 0x80;
                    }
                    var parents = new int[nodeWorld.Length];
                    var locals = new Mat4[nodeWorld.Length];
                    for (int i = 0; i < nodeWorld.Length; i++)
                    {
                        int no = boneBase + i * nodeStride;
                        if (!ValidOff(no, 0x30)) { parents[i] = -1; locals[i] = MatIdentity(); continue; }
                        int par = I16(no + 6);
                        parents[i] = par >= 0 && par < nodeWorld.Length && par != i ? par : -1;
                        float tx = F32(no + 0x0C), ty = F32(no + 0x10), tz = F32(no + 0x14);
                        double rx = I32(no + 0x18) * (Math.PI * 2.0 / 65536.0);
                        double ry = I32(no + 0x1C) * (Math.PI * 2.0 / 65536.0);
                        double rz = I32(no + 0x20) * (Math.PI * 2.0 / 65536.0);
                        float sx = F32(no + 0x24), sy = F32(no + 0x28), sz = F32(no + 0x2C);
                        if (float.IsNaN(sx) || Math.Abs(sx) < 1e-5f || Math.Abs(sx) > 1000f) sx = 1f;
                        if (float.IsNaN(sy) || Math.Abs(sy) < 1e-5f || Math.Abs(sy) > 1000f) sy = 1f;
                        if (float.IsNaN(sz) || Math.Abs(sz) < 1e-5f || Math.Abs(sz) > 1000f) sz = 1f;
                        if (float.IsNaN(tx) || Math.Abs(tx) > 10000f) tx = 0f;
                        if (float.IsNaN(ty) || Math.Abs(ty) > 10000f) ty = 0f;
                        if (float.IsNaN(tz) || Math.Abs(tz) > 10000f) tz = 0f;
                        locals[i] = MatTrs(tx, ty, tz, rx, ry, rz, sx, sy, sz);
                    }
                    var done = new bool[nodeWorld.Length];
                    Mat4 Resolve(int idx, int depth)
                    {
                        if (done[idx]) return nodeWorld[idx];
                        if (depth > 32 || parents[idx] < 0) { done[idx] = true; return nodeWorld[idx] = locals[idx]; }
                        nodeWorld[idx] = MatMul(Resolve(parents[idx], depth + 1), locals[idx]);
                        done[idx] = true;
                        return nodeWorld[idx];
                    }
                    for (int i = 0; i < nodeWorld.Length; i++) Resolve(i, 0);
                }
                // 2. Read vertex groups (positions are always the first 12 bytes of each vertex at stride intervals)
                int vertTableOff = I32(chunkPos + 0x14);
                var vtxLists = new List<(Vector3[] Verts, bool Skinned)>(vertGroupCount);
                int vgBase = Ptr(vertGroupOff);
                for (int i = 0; i < vertGroupCount; i++)
                {
                    int entryOff = vgBase >= 0 ? vgBase + i * 8 : -1;
                    int vset = entryOff >= 0 ? Ptr(I32(entryOff + 4)) : -1;
                    if (vset < 0 || !ValidOff(vset, 0x1C)) { vtxLists.Add((new Vector3[0], false)); continue; }
                    int stride = I32(vset + 0x08);
                    int vcount = I32(vset + 0x0C);
                    int vRawOff = I32(vset + 0x10);
                    int bonePalCount = I32(vset + 0x14);
                    if (stride < 12 || stride > 256 || vcount <= 0 || vcount > 65535) { vtxLists.Add((new Vector3[0], false)); continue; }
                    int voff = Ptr(vRawOff);
                    if (voff < 0 || !ValidOff(voff, vcount * stride))
                    {
                        int alt = chunkPos + vertTableOff + vRawOff;
                        if (vertTableOff > 0 && ValidOff(alt, vcount * stride)) voff = alt;
                        else { vtxLists.Add((new Vector3[0], false)); continue; }
                    }
                    var verts = new Vector3[vcount];
                    for (int v = 0; v < vcount; v++)
                    {
                        int vo = voff + v * stride;
                        verts[v] = new Vector3(F32(vo), F32(vo + 4), F32(vo + 8));
                    }
                    vtxLists.Add((verts, bonePalCount > 0));
                }
                // 3. Read face groups (triangle strips or flat triangle lists)
                var faceLists = new List<List<(int A, int B, int C)>>(faceGroupCount);
                int fgBase = Ptr(faceGroupOff);
                for (int i = 0; i < faceGroupCount; i++)
                {
                    var list = new List<(int, int, int)>();
                    int entryOff = fgBase >= 0 ? fgBase + i * 8 : -1;
                    int fset = entryOff >= 0 ? Ptr(I32(entryOff + 4)) : -1;
                    if (fset >= 0 && ValidOff(fset, 0x14))
                    {
                        int idxCount = I32(fset + 0x04);
                        int stripCount = I32(fset + 0x08);
                        int lenOff = Ptr(I32(fset + 0x0C));
                        int idxOff = Ptr(I32(fset + 0x10));
                        if (idxOff >= 0 && idxCount >= 3 && idxCount <= 131072 && ValidOff(idxOff, idxCount * 2))
                        {
                            if (stripCount > 0 && stripCount <= 32768 && lenOff >= 0 && ValidOff(lenOff, stripCount * 2))
                            {
                                int cursor = 0;
                                for (int s = 0; s < stripCount; s++)
                                {
                                    int slen = U16(lenOff + s * 2);
                                    if (cursor + slen > idxCount) break;
                                    for (int k = 0; k + 2 < slen; k++)
                                    {
                                        int i0 = U16(idxOff + (cursor + k) * 2);
                                        int i1 = U16(idxOff + (cursor + k + 1) * 2);
                                        int i2 = U16(idxOff + (cursor + k + 2) * 2);
                                        if (i0 == i1 || i1 == i2 || i0 == i2) continue;
                                        if ((k & 1) == 0) list.Add((i0, i1, i2)); else list.Add((i0, i2, i1));
                                    }
                                    cursor += slen;
                                }
                            }
                            else
                            {
                                for (int k = 0; k + 2 < idxCount; k += 3)
                                {
                                    int i0 = U16(idxOff + k * 2), i1 = U16(idxOff + (k + 1) * 2), i2 = U16(idxOff + (k + 2) * 2);
                                    if (i0 != i1 && i1 != i2 && i0 != i2) list.Add((i0, i1, i2));
                                }
                            }
                        }
                    }
                    faceLists.Add(list);
                }
                // 4. Assemble triangles via SubObjects (Based on SegaNN = NNS_MeshSetInfo -> NNS_MeshSet), applying node transforms to rigid parts
                var rawTris = new List<(Vector3 A, Vector3 B, Vector3 C, float Shade, byte Part)>();
                void EmitPair(int vId, int fId, int baseNode, int matId)
                {
                    if (vId < 0 || vId >= vtxLists.Count || fId < 0 || fId >= faceLists.Count) return;
                    var vg = vtxLists[vId];
                    var fg = faceLists[fId];
                    if (vg.Verts.Length == 0 || fg.Count == 0) return;
                    bool useNode = !vg.Skinned && baseNode >= 0 && baseNode < nodeWorld.Length;
                    Mat4 xform = useNode ? nodeWorld[baseNode] : MatIdentity();
                    byte part = (byte)(matId % 2 == 0 ? 0 : 1);
                    foreach (var t in fg)
                    {
                        if (t.A >= vg.Verts.Length || t.B >= vg.Verts.Length || t.C >= vg.Verts.Length) continue;
                        Vector3 a = useNode ? MatPoint(xform, vg.Verts[t.A]) : vg.Verts[t.A];
                        Vector3 b = useNode ? MatPoint(xform, vg.Verts[t.B]) : vg.Verts[t.B];
                        Vector3 c = useNode ? MatPoint(xform, vg.Verts[t.C]) : vg.Verts[t.C];
                        if (float.IsNaN(a.X) || float.IsNaN(a.Y) || float.IsNaN(a.Z) || Math.Abs(a.X) > 2000f || Math.Abs(a.Y) > 2000f || Math.Abs(a.Z) > 2000f) continue;
                        if (float.IsNaN(b.X) || float.IsNaN(b.Y) || float.IsNaN(b.Z) || Math.Abs(b.X) > 2000f || Math.Abs(b.Y) > 2000f || Math.Abs(b.Z) > 2000f) continue;
                        if (float.IsNaN(c.X) || float.IsNaN(c.Y) || float.IsNaN(c.Z) || Math.Abs(c.X) > 2000f || Math.Abs(c.Y) > 2000f || Math.Abs(c.Z) > 2000f) continue;
                        rawTris.Add((a, b, c, TriShade(a, b, c), part));
                    }
                }
                int drawBase = Ptr(drawOff);
                if (drawCount > 0 && drawCount <= 64 && drawBase >= 0)
                {
                    for (int d = 0; d < drawCount; d++)
                    {
                        int infoOff = drawBase + d * 0x14;
                        if (!ValidOff(infoOff, 0x14)) break;
                        int directCount = I32(infoOff + 0x04), directOff = Ptr(I32(infoOff + 0x08));
                        if (directCount > 0 && directCount <= 256 && directOff >= 0)
                            for (int m = 0; m < directCount; m++)
                            {
                                int mo = directOff + m * 0x28;
                                if (!ValidOff(mo, 0x28)) break;
                                EmitPair(I32(mo + 0x1C), I32(mo + 0x20), I32(mo + 0x10), I32(mo + 0x18));
                            }
                    }
                }
                if (rawTris.Count == 0)
                {
                    int pairs = Math.Min(vtxLists.Count, faceLists.Count);
                    for (int i = 0; i < pairs; i++) EmitPair(i, i, -1, i);
                }
                if (rawTris.Count == 0) return null;
                var result = new DoorModelMesh { SourceName = sourceName, FromGameFile = true };
                int step = rawTris.Count > 2400 ? (rawTris.Count + 2399) / 2400 : 1;
                float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
                for (int i = 0; i < rawTris.Count; i += step)
                {
                    var t = rawTris[i];
                    result.Tris.Add(t);
                    foreach (var p in new[] { t.A, t.B, t.C })
                    {
                        if (p.X < minX) minX = p.X; if (p.X > maxX) maxX = p.X;
                        if (p.Y < minY) minY = p.Y; if (p.Y > maxY) maxY = p.Y;
                        if (p.Z < minZ) minZ = p.Z; if (p.Z > maxZ) maxZ = p.Z;
                    }
                }
                result.Width = Math.Max(8f, Math.Min(260f, maxX - minX));
                result.Height = Math.Max(8f, Math.Min(260f, maxY - minY));
                result.Depth = Math.Max(6f, Math.Min(120f, maxZ - minZ));
                return result;
            }
            catch { return null; }
        }
        /// <summary>Procedural PSU sliding bulkhead 3D door model used when a map archive carries no readable .ynj/.xnj door file.</summary>
        static DoorModelMesh BuildFallbackDoorMesh()
        {
            var mesh = new DoorModelMesh { SourceName = "psu-bulkhead-door (fallback)", FromGameFile = false, Width = 62f, Height = 46f, Depth = 12f };
            void AddBox(float x0, float y0, float z0, float x1, float y1, float z1, byte part)
            {
                void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float sh)
                {
                    mesh.Tris.Add((a, b, c, sh, part));
                    mesh.Tris.Add((a, c, d, sh, part));
                }
                Quad(new Vector3(x0, y0, z1), new Vector3(x1, y0, z1), new Vector3(x1, y1, z1), new Vector3(x0, y1, z1), 0.96f);
                Quad(new Vector3(x1, y0, z0), new Vector3(x0, y0, z0), new Vector3(x0, y1, z0), new Vector3(x1, y1, z0), 0.72f);
                Quad(new Vector3(x0, y0, z0), new Vector3(x0, y0, z1), new Vector3(x0, y1, z1), new Vector3(x0, y1, z0), 0.78f);
                Quad(new Vector3(x1, y0, z1), new Vector3(x1, y0, z0), new Vector3(x1, y1, z0), new Vector3(x1, y1, z1), 0.88f);
                Quad(new Vector3(x0, y1, z1), new Vector3(x1, y1, z1), new Vector3(x1, y1, z0), new Vector3(x0, y1, z0), 1.00f);
                Quad(new Vector3(x0, y0, z0), new Vector3(x1, y0, z0), new Vector3(x1, y0, z1), new Vector3(x0, y0, z1), 0.55f);
            }
            AddBox(-31, 0, -5.5f, -24, 45, 5.5f, 0);
            AddBox(24, 0, -5.5f, 31, 45, 5.5f, 0);
            AddBox(-28, 38, -5.5f, 28, 46, 5.5f, 0);
            AddBox(-26, 0, -5.0f, 26, 2, 5.0f, 0);
            AddBox(-24, 2, -2.6f, -0.8f, 38, 2.6f, 1);
            AddBox(0.8f, 2, -2.6f, 24, 38, 2.6f, 1);
            AddBox(-0.8f, 4, -3.1f, 0.8f, 36, 3.1f, 2);
            AddBox(-14, 40.5f, -6.0f, 14, 43.5f, 6.0f, 2);
            return mesh;
        }
        /// <summary>Procedural PSU 3D container/capsule/rubble/hay model used when a map archive carries no readable .ynj/.xnj box file.</summary>
        static DoorModelMesh BuildFallbackBoxMesh(int model)
        {
            string kindName = model == 0 ? "psu-rubble (fallback)"
                : (model == 20 || model == 40) ? "psu-capsule (fallback)"
                : (model == 4 || model == 5) ? "psu-hay-bale (fallback)"
                : "psu-container (fallback)";
            var mesh = new DoorModelMesh { SourceName = kindName, FromGameFile = false, Width = 20f, Height = 18f, Depth = 20f };
            void AddCuboid(float x0, float y0, float z0, float x1, float y1, float z1, byte part)
            {
                void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float sh)
                {
                    mesh.Tris.Add((a, b, c, sh, part));
                    mesh.Tris.Add((a, c, d, sh, part));
                }
                Quad(new Vector3(x0, y0, z1), new Vector3(x1, y0, z1), new Vector3(x1, y1, z1), new Vector3(x0, y1, z1), 0.96f);
                Quad(new Vector3(x1, y0, z0), new Vector3(x0, y0, z0), new Vector3(x0, y1, z0), new Vector3(x1, y1, z0), 0.72f);
                Quad(new Vector3(x0, y0, z0), new Vector3(x0, y0, z1), new Vector3(x0, y1, z1), new Vector3(x0, y1, z0), 0.78f);
                Quad(new Vector3(x1, y0, z1), new Vector3(x1, y0, z0), new Vector3(x1, y1, z0), new Vector3(x1, y1, z1), 0.88f);
                Quad(new Vector3(x0, y1, z1), new Vector3(x1, y1, z1), new Vector3(x1, y1, z0), new Vector3(x0, y1, z0), 1.00f);
                Quad(new Vector3(x0, y0, z0), new Vector3(x1, y0, z0), new Vector3(x1, y0, z1), new Vector3(x0, y0, z1), 0.55f);
            }
            if (model == 0)
            {
                // Rubble / debris pile
                mesh.Width = 24f; mesh.Height = 14f; mesh.Depth = 22f;
                AddCuboid(-11f, 0f, -9f, 5f, 7f, 8f, 0);
                AddCuboid(-3f, 0f, -4f, 11f, 9f, 10f, 1);
                AddCuboid(-6f, 6f, -6f, 4f, 13f, 4f, 0);
                AddCuboid(2f, 4f, 1f, 8f, 10f, 7f, 2);
                return mesh;
            }
            if (model == 20 || model == 40)
            {
                // PSU photon capsule / caprea pod
                mesh.Width = 18f; mesh.Height = 22f; mesh.Depth = 18f;
                AddCuboid(-8.5f, 0f, -8.5f, 8.5f, 4f, 8.5f, 0);
                AddCuboid(-7f, 4f, -7f, 7f, 16f, 7f, 1);
                AddCuboid(-7.6f, 9f, -7.6f, 7.6f, 12f, 7.6f, 2);
                AddCuboid(-5.5f, 16f, -5.5f, 5.5f, 21f, 5.5f, 0);
                return mesh;
            }
            if (model == 4 || model == 5)
            {
                // Hay bale / bundle
                float sc = model == 5 ? 0.78f : 1.0f;
                mesh.Width = 22f * sc; mesh.Height = 15f * sc; mesh.Depth = 18f * sc;
                AddCuboid(-11f * sc, 0f, -9f * sc, 11f * sc, 14f * sc, 9f * sc, 1);
                AddCuboid(-11.3f * sc, 4f * sc, -9.3f * sc, 11.3f * sc, 5.5f * sc, 9.3f * sc, 0);
                AddCuboid(-11.3f * sc, 9.5f * sc, -9.3f * sc, 11.3f * sc, 11f * sc, 9.3f * sc, 0);
                return mesh;
            }
            // Standard PSU beveled armored cargo container (model 10 / default)
            AddCuboid(-9.5f, 0f, -9.5f, 9.5f, 2.5f, 9.5f, 0);       // Base plinth
            AddCuboid(-8.5f, 2.5f, -8.5f, 8.5f, 15.5f, 8.5f, 1);    // Main container core
            AddCuboid(-9.5f, 15.5f, -9.5f, 9.5f, 18.0f, 9.5f, 0);   // Top lid frame
            // Corner reinforcement struts
            AddCuboid(-10f, 0f, -10f, -6.5f, 18f, -6.5f, 0);
            AddCuboid(6.5f, 0f, -10f, 10f, 18f, -6.5f, 0);
            AddCuboid(-10f, 0f, 6.5f, -6.5f, 18f, 10f, 0);
            AddCuboid(6.5f, 0f, 6.5f, 10f, 18f, 10f, 0);
            // Glowing front/side photon latch strips
            AddCuboid(-4.5f, 7.5f, -9.0f, 4.5f, 10.5f, 9.0f, 2);
            AddCuboid(-9.0f, 7.5f, -4.5f, 9.0f, 10.5f, 4.5f, 2);
            return mesh;
        }
    }
}
