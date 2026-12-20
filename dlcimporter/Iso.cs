using System;
using System.IO;
using System.Linq;
using System.Text;

namespace NpcViewer
{
    /// <summary>
    /// A file inside a disc image (ISO 9660), read in place (added 2026-12-19: Phantasy Star Portable 2 Infinity comes as one .iso; its file.fpb is
    /// 832 MB, so it is read straight from the image, not copied out). The primary volume descriptor at sector 16 holds the root directory record (+156);
    /// each directory is a run of records {u8 length, u32 LE extent sector at +2, u32 LE size at +10, u8 name length at +32, name at +33 (";1" cut)}.
    /// </summary>
    static class Iso
    {
        const int Sector = 2048;

        /// <summary>The first .iso in a folder, or null.</summary>
        public static string In(string folder) => Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.iso").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault() : null;

        /// <summary>Where a file sits in the image: its offset and size; (-1, 0) when the path isn't there.</summary>
        public static (long at, long size) Find(string iso, string path)
        {
            using (var f = File.OpenRead(iso))
            {
                var pvd = new byte[Sector];
                f.Seek(16L * Sector, SeekOrigin.Begin);
                if (f.Read(pvd, 0, Sector) != Sector || Encoding.ASCII.GetString(pvd, 1, 5) != "CD001") throw new Exception(Path.GetFileName(iso) + " is not an ISO 9660 disc image");
                long lba = BitConverter.ToUInt32(pvd, 156 + 2), size = BitConverter.ToUInt32(pvd, 156 + 10);
                foreach (var part in path.Replace(Path.DirectorySeparatorChar, '/').Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var dir = new byte[size];
                    f.Seek(lba * Sector, SeekOrigin.Begin);
                    f.Read(dir, 0, dir.Length);
                    long hitLba = -1, hitSize = 0;
                    for (int o = 0; o < dir.Length;)
                    {
                        int n = dir[o];
                        if (n == 0) { o = (o / Sector + 1) * Sector; continue; }
                        int nl = dir[o + 32];
                        string name = Encoding.ASCII.GetString(dir, o + 33, nl).Split(';')[0];
                        if (name.Equals(part, StringComparison.OrdinalIgnoreCase)) { hitLba = BitConverter.ToUInt32(dir, o + 2); hitSize = BitConverter.ToUInt32(dir, o + 10); break; }
                        o += n;
                    }
                    if (hitLba < 0) return (-1, 0);
                    lba = hitLba; size = hitSize;
                }
                return (lba * Sector, size);
            }
        }

        /// <summary>A file's bytes from the image, or null when it isn't there.</summary>
        public static byte[] Read(string iso, string path)
        {
            var (at, size) = Find(iso, path);
            if (at < 0) return null;
            if (size > int.MaxValue) throw new Exception(path + " is too big to read whole (" + size + " bytes)");
            var b = new byte[size];
            using (var f = File.OpenRead(iso))
            {
                f.Seek(at, SeekOrigin.Begin);
                int got = 0;
                while (got < b.Length) { int n = f.Read(b, got, b.Length - got); if (n <= 0) break; got += n; }
            }
            return b;
        }

        /// <summary>A source's file: from its folder when it is there, else from the folder's disc image.</summary>
        public static byte[] ReadInput(string folder, string rel)
        {
            string direct = Path.Combine(folder, rel.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(direct)) return File.ReadAllBytes(direct);
            string iso = In(folder);
            return iso != null ? Read(iso, rel) : null;
        }
    }
}
