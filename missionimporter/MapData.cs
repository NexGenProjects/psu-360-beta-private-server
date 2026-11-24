using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using NpcViewer;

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
        /// The objects this beta map carries ready to place (creator 2026-11-23: 'read the unique objects that can be placed for each different map file for just the
        /// beta files'): its obj_param.ynr rows with the model each shows (entry +0 -> +8 the model's name; a row with no model of its own, a laser wall, +0x10 -> +0xC),
        /// grouped by sheets/map_objects.json. Empty for a PSP map.
        /// </summary>
        public readonly List<(int Row, string Name)> Things = new List<(int, string)>();
        public bool Beta => Path != null && Path.IndexOf("DLC-PSP", StringComparison.OrdinalIgnoreCase) < 0 && !Path.EndsWith(".psp", StringComparison.OrdinalIgnoreCase);

        /// <summary>The map the property list's model choices come from (the block shown on the sky view).</summary>
        public static MapData Shown;

        public static PsuServer.Generated.Zones.MapObjectKind KindOf(int row) => PsuServer.Generated.Zones.MapObjectKinds.FirstOrDefault(k => row >= k.First && row <= k.Last);

        /// <summary>The model numbers this map has for a kind the editor places (map_objects.json model_base): its boxes, doors, terminals, fence posts or laser walls.</summary>
        public List<int> ModelsOf(string kind)
        {
            var k = PsuServer.Generated.Zones.MapObjectKinds.FirstOrDefault(x => x.Id == kind);
            if (k == null || k.ModelBase < 0) return new List<int>();
            return Things.Where(t => t.Row >= k.First && t.Row <= k.Last).Select(t => t.Row - k.ModelBase).Distinct().OrderBy(n => n).ToList();
        }

        /// <summary>The name of the model a kind's number shows on this map ("sk0_door01"), or null when the map has none.</summary>
        public string NameOf(string kind, int model)
        {
            var k = PsuServer.Generated.Zones.MapObjectKinds.FirstOrDefault(x => x.Id == kind);
            if (k == null || k.ModelBase < 0) return null;
            var t = Things.FirstOrDefault(x => x.Row == k.ModelBase + model && x.Row >= k.First && x.Row <= k.Last);
            return t.Name == null ? null : Short(t.Name);
        }

        public static string Short(string name) => name.StartsWith("ob_") && name.Length > 7 ? name.Substring(7) : name;
        /// <summary>The object rows its obj_param.ynr has (700 terminal, 800-849 fence posts, 850-899 laser walls...): what objects the game can show on it.</summary>
        public readonly HashSet<int> ObjRows = new HashSet<int>();
        public float MinX = float.MaxValue, MaxX = float.MinValue, MinZ = float.MaxValue, MaxZ = float.MinValue, MinY = float.MaxValue, MaxY = float.MinValue;
        public string Problem = "";

        public struct Vector3 { public float X, Y, Z; public Vector3(float x, float y, float z) { X = x; Y = y; Z = z; } }

        public static readonly Dictionary<string, MapData> Cache = new Dictionary<string, MapData>();

        public static MapData Load(string path)
        {
            string file = System.IO.Path.GetFileNameWithoutExtension(path);
            if (Cache.TryGetValue(file, out var have)) return have;
            var m = new MapData { File = file, Path = path };
            try
            {
                var nbl = Nbl.Read(System.IO.File.ReadAllBytes(path));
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
                if (l1 >= -1e-4 && l2 >= -1e-4 && l3 >= -1e-4) ys.Add(l1 * A.Y + l2 * B.Y + l3 * C.Y);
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

        Bitmap sky;
        float skyScale;

        /// <summary>The map seen from above: floors shaded by height (low dark, high light), walls in a darker tone. Drawn once per map.</summary>
        public Bitmap Sky(out float scale, out float originX, out float originZ)
        {
            originX = MinX; originZ = MinZ;
            if (sky != null) { scale = skyScale; return sky; }
            float w = Math.Max(1, MaxX - MinX), h = Math.Max(1, MaxZ - MinZ);
            scale = Math.Min(2048f / w, 2048f / h);
            skyScale = scale;
            int bw = Math.Max(16, (int)(w * scale) + 2), bh = Math.Max(16, (int)(h * scale) + 2);
            var bmp = new Bitmap(bw, bh, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(18, 20, 26));
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float ylo = MinY == float.MaxValue ? 0 : MinY, yhi = MaxY == float.MinValue ? 1 : Math.Max(MaxY, MinY + 1);
                float s = scale, ox = MinX, oz = MinZ;
                PointF P(Vector3 v) => new PointF((v.X - ox) * s, (v.Z - oz) * s);
                using (var wall = new SolidBrush(Color.FromArgb(60, 64, 76)))
                    foreach (var t in Tris.Where(t => !t.Floor)) g.FillPolygon(wall, new[] { P(t.A), P(t.B), P(t.C) });
                foreach (var t in Tris.Where(t => t.Floor).OrderBy(t => t.A.Y + t.B.Y + t.C.Y))
                {
                    float k = ((t.A.Y + t.B.Y + t.C.Y) / 3 - ylo) / (yhi - ylo);
                    k = Math.Max(0, Math.Min(1, k));
                    var col = Color.FromArgb(255, (int)(70 + 110 * k), (int)(96 + 120 * k), (int)(90 + 70 * k));
                    using (var b = new SolidBrush(col)) g.FillPolygon(b, new[] { P(t.A), P(t.B), P(t.C) });
                }
            }
            sky = bmp;
            return sky;
        }
    }
}
