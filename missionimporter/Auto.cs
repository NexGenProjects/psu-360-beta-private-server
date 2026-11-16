using System;
using System.Collections.Generic;
using System.Linq;

namespace MissionImporter
{
    /// <summary>
    /// The importer's helpers, from the map's own walking routes and floor: a player spawn where the map file has none (a route end), doors at the
    /// ends of the routes, enemy groups spread along them, and two boxes on open ground by each group (as the hay bales of Mad Creatures).
    /// Everything they place is a suggestion to move; they never move what is already placed.
    /// </summary>
    public static class Auto
    {
        static string NextId(string stem, IEnumerable<string> have)
        {
            var set = new HashSet<string>(have);
            for (int i = 1; ; i++) if (!set.Contains(stem + i)) return stem + i;
        }

        static float Dist(float ax, float az, float bx, float bz) => (float)Math.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));

        /// <summary>Route points that have floor under them, with that floor's height.</summary>
        static List<(float X, float Y, float Z)> Points(MapData md)
        {
            var pts = md.Route.Select(r => (r.X, md.FloorNear(r.X, r.Z, r.Y) ?? float.NaN, r.Z)).Where(p => !float.IsNaN(p.Item2)).ToList();
            return pts.Count >= 5 ? pts : FloorPoints(md);
        }

        static readonly Dictionary<MapData, List<(float X, float Y, float Z)>> floorPoints = new Dictionary<MapData, List<(float, float, float)>>();

        /// <summary>
        /// A map with no walking routes (most PSP maps): open floor on a grid (at most 48 x 48), the biggest stretch players can walk across (neighbours
        /// within a step, 15, of each other), so the helpers place things on the ground players reach from each other.
        /// </summary>
        static List<(float X, float Y, float Z)> FloorPoints(MapData md)
        {
            if (floorPoints.TryGetValue(md, out var have)) return have;
            var best = new List<(float, float, float)>();
            if (md.Tris.Count > 0 && md.MaxX > md.MinX && md.MaxZ > md.MinZ)
            {
                float step = Math.Max(30f, Math.Max(md.MaxX - md.MinX, md.MaxZ - md.MinZ) / 48f);
                int nx = (int)((md.MaxX - md.MinX) / step) + 1, nz = (int)((md.MaxZ - md.MinZ) / step) + 1;
                var y = new float?[nx, nz];
                for (int i = 0; i < nx; i++)
                    for (int j = 0; j < nz; j++)
                        if (md.Open(md.MinX + i * step, md.MinZ + j * step, 12, out float fy)) y[i, j] = fy;
                var seen = new bool[nx, nz];
                for (int i = 0; i < nx; i++)
                    for (int j = 0; j < nz; j++)
                    {
                        if (y[i, j] == null || seen[i, j]) continue;
                        var part = new List<(float, float, float)>();
                        var todo = new Stack<(int, int)>();
                        todo.Push((i, j)); seen[i, j] = true;
                        while (todo.Count > 0)
                        {
                            var (a, b) = todo.Pop();
                            part.Add((md.MinX + a * step, y[a, b].Value, md.MinZ + b * step));
                            foreach (var (da, db) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                            {
                                int c = a + da, d = b + db;
                                if (c < 0 || d < 0 || c >= nx || d >= nz || seen[c, d] || y[c, d] == null || Math.Abs(y[c, d].Value - y[a, b].Value) > 15) continue;
                                seen[c, d] = true; todo.Push((c, d));
                            }
                        }
                        if (part.Count > best.Count) best = part;
                    }
            }
            return floorPoints[md] = best;
        }

        /// <summary>A spawn for a block whose map has none: the route point farthest from the middle of the routes (an end of the map).</summary>
        public static bool Spawn(Block b, MapData md)
        {
            var pts = Points(md);
            if (pts.Count == 0) return false;
            float mx = pts.Average(p => p.X), mz = pts.Average(p => p.Z);
            var end = pts.OrderByDescending(p => Dist(p.X, p.Z, mx, mz)).First();
            var toward = pts.OrderBy(p => Dist(p.X, p.Z, mx, mz)).First();
            b.X = end.X; b.Y = end.Y; b.Z = end.Z;
            b.Facing = (float)(Math.Atan2(toward.X - end.X, toward.Z - end.Z) * 180 / Math.PI + 360) % 360;
            b.SpawnFrom = md.Route.Count >= 5 ? "suggested: an end of the map's walking routes (the map file has no spawn)" : "suggested: an edge of the map's biggest walkable floor (it has no walking routes)";
            return true;
        }

        public static List<DoorSpot> Doors(Mission m, int block, MapData md)
        {
            var b = m.Blocks[block - 1];
            var pts = Points(md);
            var added = new List<DoorSpot>();
            if (pts.Count == 0) return added;
            var far = pts.OrderByDescending(p => Dist(p.X, p.Z, b.X, b.Z)).First();
            var near = pts.Where(p => Dist(p.X, p.Z, b.X, b.Z) > 50).OrderBy(p => Dist(p.X, p.Z, b.X, b.Z)).DefaultIfEmpty(pts[0]).First();
            string on = block == m.Blocks.Count ? "end" : "next", back = block == 1 ? "start" : "back";
            if (!m.Doors.Any(d => d.Block == block && d.Kind == on)) added.Add(new DoorSpot { Kind = on, X = far.X, Y = far.Y, Z = far.Z });
            if (!m.Doors.Any(d => d.Block == block && d.Kind == back)) added.Add(new DoorSpot { Kind = back, X = near.X, Y = near.Y, Z = near.Z });
            foreach (var d in added)
            {
                d.Block = block;
                d.Id = NextId("b" + block + "-" + d.Kind + "-", m.Doors.Select(o => o.Id));
                m.Doors.Add(d);
            }
            return added;
        }

        /// <summary>Enemy groups along the way from the spawn to the far end, the kinds the server's mission in the same area uses.</summary>
        public static List<EnemyGroup> Enemies(Mission m, int block, MapData md, int groups, float wake, float walk, List<string> kinds)
        {
            var b = m.Blocks[block - 1];
            var pts = Points(md);
            var added = new List<EnemyGroup>();
            if (pts.Count == 0 || kinds.Count == 0 || m.Enemies.Any(e => e.Block == block)) return added;
            float far = pts.Max(p => Dist(p.X, p.Z, b.X, b.Z));
            for (int i = 1; i <= groups; i++)
            {
                float want = far * i / (groups + 1);
                var at = pts.OrderBy(p => Math.Abs(Dist(p.X, p.Z, b.X, b.Z) - want)).First();
                if (m.Enemies.Any(e => e.Block == block && Dist(e.X, e.Z, at.X, at.Z) < 150)) continue;
                var g = new EnemyGroup { Id = NextId("b" + block + "-fight-", m.Enemies.Select(e => e.Id)), Block = block, X = at.X, Y = at.Y, Z = at.Z, Wake = wake, Walk = walk,
                    Enemies = new List<EnemyKind> { new EnemyKind { Enemy = kinds[(block + i) % kinds.Count], Count = 3 } } };
                if (kinds.Count > 1) g.Enemies.Add(new EnemyKind { Enemy = kinds[(block + i + 1) % kinds.Count], Count = 2 });
                m.Enemies.Add(g);
                added.Add(g);
            }
            return added;
        }

        public static int NextSlot(Mission m, int block)
        {
            var used = new HashSet<int>(m.Boxes.Where(b => b.Block == block).Select(b => b.Slot));
            for (int s = 768; s <= 1023; s++) if (!used.Contains(s)) return s;
            return 1023;
        }

        public static List<BoxSpot> Boxes(Mission m, int block, MapData md)
        {
            var bk = m.Blocks[block - 1];
            var models = MissionData.BoxModels(bk.Map).Where(x => x != 0 && x < 30).DefaultIfEmpty(10).ToArray();
            var centres = m.Enemies.Where(g => g.Block == block).Select(g => (g.X, g.Y, g.Z)).ToList();
            if (centres.Count == 0) centres.Add((bk.X, bk.Y, bk.Z));
            var added = new List<BoxSpot>();
            foreach (var c in centres)
            {
                int here = 0;
                for (int ring = 110; ring <= 150 && here < 2; ring += 20)
                    for (int a = 0; a < 360 && here < 2; a += 30)
                    {
                        float x = c.X + ring * (float)Math.Sin(a * Math.PI / 180), z = c.Z + ring * (float)Math.Cos(a * Math.PI / 180);
                        if (!md.Open(x, z, 18, out float y, c.Y) || Math.Abs(y - c.Y) > 40) continue;

                        if (m.Boxes.Any(b => b.Block == block && Dist(b.X, b.Z, x, z) < 40)) continue;
                        if (m.Doors.Any(d => d.Block == block && Dist(d.X, d.Z, x, z) < 60)) continue;
                        int n = m.Boxes.Count(o => o.Block == block);
                        var box = new BoxSpot { Id = NextId("b" + block + "-box-", m.Boxes.Select(o => o.Id)), Block = block, X = x, Y = y, Z = z, Facing = a,
                            Model = models[n % models.Length], Slot = NextSlot(m, block), DropType = n % 2 };
                        m.Boxes.Add(box);
                        added.Add(box);
                        here++;
                    }
            }
            return added;
        }

        /// <summary>The enemies the server's own mission in the same kind of map uses (corridors: Unsafe Passage, fields: Mad Creatures).</summary>
        public static List<string> KindsFor(string map)
        {
            string code = map.Length > 8 ? map.Substring(6, 2) : "";
            var like = MissionData.BuiltIn.FirstOrDefault(b => b.Blocks.Any(x => x.Map.Length > 8 && x.Map.Substring(6, 2) == code)) ?? MissionData.BuiltIn.FirstOrDefault();
            var list = like?.Enemies.SelectMany(e => e.Enemies).Select(e => e.Enemy).Distinct().ToList() ?? new List<string>();
            return list.Count > 0 ? list : MissionData.Enemies.Select(e => e.Id).Take(3).ToList();
        }

        /// <summary>Everything a block lacks, in order: spawn, doors, enemies, boxes. Returns what it did, in words.</summary>
        public static string FillBlock(Mission m, int block, MapData md, float wake, float walk)
        {
            var b = m.Blocks[block - 1];
            var said = new List<string>();
            if (b.X == 0 && b.Y == 0 && b.Z == 0 && b.SpawnFrom.StartsWith("not found") && Spawn(b, md)) said.Add("a suggested player spawn");
            var d = Doors(m, block, md);
            if (d.Count > 0) said.Add(d.Count + " doors (" + string.Join(", ", d.Select(x => x.Kind)) + ")");
            var e = Enemies(m, block, md, 2, wake, walk, KindsFor(b.Map));
            if (e.Count > 0) said.Add(e.Count + " enemy groups");
            var x2 = Boxes(m, block, md);
            if (x2.Count > 0) said.Add(x2.Count + " boxes");
            return said.Count == 0 ? "block " + block + " already has everything" : "block " + block + ": " + string.Join(", ", said);
        }
    }
}
