using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace NpcViewer
{
    /// <summary>
    /// Phantasy Star Portable 2 Infinity's roll into the game (added 2026-12-19, request: 'import the rolling mechanic into our player animations to be
    /// used as a button that we can add as a keybind to our controller'): "DLC Importer.exe pspi &lt;game folder&gt; --roll", and at the end of a full pspi
    /// import. PSPI's pm00M_pl_nm_00_mv_roll_f.nom / pm00W_... (in DLC-PSPI, from its MEDIA.FPB common motion packs) become .ynm (NomConvert, the Item
    /// Manager's move converter) and go into DATA/ga_PlyCommon.nbl and ga_tbl.nbl, the packs the game's common motion loader (82257EA8) and the motion
    /// tables come from; MotTbl_00_COMMON_M/W.ynr slot 18 (a "dummy" row in the beta, PSPI's roll row) names them {hash, start -1, end -1, speed 1,
    /// blend 2, 0x01FF play once, 0, name}. Each pack is read whole (its NMLB part and its TMLB pictures, Blowfish and PRS undone), the two files added,
    /// and written back plain (no key, no compression; the game reads those, as it reads the server's own), every other file and picture byte for byte
    /// as before (checked by reading it back). The first run keeps the game's own packs in DLC-PSPI/backup. Then it writes the PSPI roll's patch file
    /// beside the main one (RollPatch.Block, from sheets/roll.json by tools/gen.py): the loader's longer name list and use_pspi = 1, so the roll
    /// button (main patch, tools/roll_patch.py) plays PSPI's roll instead of the beta's forward step.
    /// </summary>
    static partial class Roll
    {
        static readonly string[] Packs = { "ga_PlyCommon.nbl", "ga_tbl.nbl" };
        const string NameM = "pm00M_pl_nm_00_mv_roll_f", NameW = "pm00W_pl_nm_00_mv_roll_f";
        const float Blend = 2.0f;

        sealed class Entry { public byte[] Lead, Name, Sub; public uint[] Nums; public string Text => Encoding.ASCII.GetString(Name).TrimEnd('\0'); }
        sealed class Part { public bool Tex; public byte[] Head; public List<Entry> Entries = new List<Entry>(); public byte[] Body; public List<uint> Ptrs = new List<uint>(); public int End; }

        static uint Be(byte[] d, int o) => (uint)(d[o] << 24 | d[o + 1] << 16 | d[o + 2] << 8 | d[o + 3]);
        static void Be(byte[] d, int o, uint v) { d[o] = (byte)(v >> 24); d[o + 1] = (byte)(v >> 16); d[o + 2] = (byte)(v >> 8); d[o + 3] = (byte)v; }
        static int Up(int v, int a) => (v + a - 1) & ~(a - 1);

        public static Dictionary<string, object> Install(string game, bool dry)
        {
            string data = Path.Combine(game, "DATA"), dlc = Path.Combine(data, "DLC-PSPI");
            var done = new Dictionary<string, object>();
            if (!RollPatch.On)
            {
                // the roll off (roll.json enabled 0, 2026-12-19: 0.6.322 hung on entering a lobby): every pack this step changed back as the game
                // had it, and no PSPI roll patch file
                foreach (var pack in Packs.Concat(new[] { "ga_window.nbl", "ga_window_w.nbl" }))
                {
                    string path = Path.Combine(data, pack), keep = Path.Combine(dlc, "backup", pack);
                    bool same = File.Exists(keep) && File.ReadAllBytes(path).SequenceEqual(File.ReadAllBytes(keep));
                    if (File.Exists(keep) && !same) { if (!dry) File.Copy(keep, path, true); done[pack] = "the game's own put back"; }
                    else done[pack] = File.Exists(keep) ? "the game's own" : "never changed by this step";
                }
                string pf = PatchFolder(game);
                if (pf != null && File.Exists(Path.Combine(pf, RollPatch.File))) { if (!dry) File.Delete(Path.Combine(pf, RollPatch.File)); done["patch"] = "removed " + RollPatch.File; }
                return done;
            }
            if (RollPatch.MotionMode == 2 || RollPatch.MotionMode == 3)
            {
                // PSPI's roll in place of the common forward step (roll.json pspi_roll_motion 2): always from the game's own pack (DLC-PSPI/backup)
                var sources = (RollPatch.MotionMode == 3 ? OwnMoves : StepMoves).Select(m => m.Source).Distinct().ToDictionary(n => n, n => FindNom(dlc, n) ?? throw new Exception("no " + n + " in DLC-PSPI: import pspi first"));
                foreach (var pack in Packs)
                {
                    string path = Path.Combine(data, pack), keep = Path.Combine(dlc, "backup", pack);
                    if (!File.Exists(keep)) { if (!dry) { Directory.CreateDirectory(Path.GetDirectoryName(keep)); File.Copy(path, keep); } }
                    var src = File.Exists(keep) ? File.ReadAllBytes(keep) : File.ReadAllBytes(path);
                    var after = ReplaceSteps(src, sources, RollPatch.MotionMode == 3, out string said);      // the rolls: own slots (3) or the steps (2)
                    done[pack] = said;
                    if (!dry) File.WriteAllBytes(path, after);
                }
            }
            else if (!RollPatch.Motion)
            {
                // PSPI's roll animation off (roll.json pspi_roll_motion 0): the game's own common packs back where an earlier run added the roll
                // (2026-12-19; the 0.6.321 note blamed 21 vs 27 nodes: wrong, that was the track count, the skeletons are the same)
                foreach (var pack in Packs)
                {
                    string path = Path.Combine(data, pack), keep = Path.Combine(dlc, "backup", pack);
                    bool has = Nbl.Read(File.ReadAllBytes(path)).Files.Any(f => f.Name == NameM + ".ynm");
                    if (has && File.Exists(keep)) { if (!dry) File.Copy(keep, path, true); done[pack] = "PSPI's roll animation taken out: the game's own pack put back"; }
                    else done[pack] = has ? "has PSPI's roll animation and no backup to put back" : "the game's own (no PSPI roll animation)";
                }
            }
            var nomM = !RollPatch.Motion ? null : FindNom(dlc, NameM + ".nom") ?? throw new Exception("no " + NameM + ".nom in DLC-PSPI: import pspi first");
            var nomW = !RollPatch.Motion ? null : FindNom(dlc, NameW + ".nom") ?? nomM;            // PSPI's M and W rolls are the same bytes
            var adds = !RollPatch.Motion ? null : new[] { (NameM + ".ynm", NomConvert.Convert(nomM)), (NameW + ".ynm", NomConvert.Convert(nomW)) };
            foreach (var pack in RollPatch.Motion ? Packs : new string[0])
            {
                string path = Path.Combine(data, pack);
                var before = File.ReadAllBytes(path);
                var after = Add(before, adds, out string said);
                done[pack] = said;
                if (dry || after == null) continue;
                string keep = Path.Combine(dlc, "backup", pack);
                if (!File.Exists(keep)) { Directory.CreateDirectory(Path.GetDirectoryName(keep)); File.Copy(path, keep); }
                File.WriteAllBytes(path, after);
            }
            if (RollPatch.Bar)
                try { foreach (var kv in StaminaBar.Install(game, dry)) done["stamina bar: " + kv.Key] = kv.Value; }      // PSPI's PP bar into the HUD picture
                catch (Exception x) { done["stamina bar"] = "not put in: " + x.Message; }
            else
                foreach (var pack in new[] { "ga_window.nbl", "ga_window_w.nbl" })       // the bar off (roll.json with_pspi_bar 0): the game's own HUD picture
                {
                    string path = Path.Combine(data, pack), keep = Path.Combine(dlc, "backup", pack);
                    if (File.Exists(keep) && !File.ReadAllBytes(path).SequenceEqual(File.ReadAllBytes(keep))) { if (!dry) File.Copy(keep, path, true); done[pack] = "the game's own put back (no PSPI bar)"; }
                }
            string patches = PatchFolder(game);
            if (patches == null) done["patch"] = "no patches folder with the main patch found above " + game;
            else if (RollPatch.Writes == 0)         // nothing PSPI's in the roll as it is switched on: no PSPI roll patch file
            {
                if (File.Exists(Path.Combine(patches, RollPatch.File)) && !dry) File.Delete(Path.Combine(patches, RollPatch.File));
                done["patch"] = "none (nothing PSPI's switched on)";
            }
            else
            {
                string main = File.ReadAllText(Path.Combine(patches, "534507E9 - PSU Private Server.patch.toml"));
                string head = string.Join("\n", main.Split('\n').TakeWhile(l => !l.StartsWith("[[patch]]")).Where(l => !l.StartsWith("#")).Select(l => l.TrimEnd('\r')));
                string text = "# Phantasy Star Portable 2 Infinity's roll: written by the DLC Importer (--roll) from sheets/roll.json; the roll button itself is in the main patch\n" + head.TrimEnd() + "\n\n" + RollPatch.Block;
                if (!dry) File.WriteAllText(Path.Combine(patches, RollPatch.File), text.Replace("\r\n", "\n"), new UTF8Encoding(false));
                done["patch"] = Path.Combine(patches, RollPatch.File);
            }
            return done;
        }

        /// <summary>A .nom from the DLC-PSPI package its catalog lists it in.</summary>
        static byte[] FindNom(string dlc, string name)
        {
            var cat = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(File.ReadAllText(Path.Combine(dlc, "catalog.json")));
            foreach (Dictionary<string, object> f in (object[])cat["files"])
            {
                if (!(f.TryGetValue("inside", out var ins) && ins is object[] inside && inside.Any(x => Convert.ToString(x) == name))) continue;
                var bytes = File.ReadAllBytes(Path.Combine(dlc, Convert.ToString(f["path"]).Replace('/', Path.DirectorySeparatorChar)));
                var nbl = Nbl.Read(bytes);
                var e = nbl.Files.FirstOrDefault(x => x.Name == name);
                if (e == null) continue;
                var b = new byte[e.Size];
                Array.Copy(nbl.Body, e.Pos, b, 0, e.Size);
                return b;
            }
            return null;
        }

        static string PatchFolder(string game)
        {
            for (var d = new DirectoryInfo(game); d != null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "patches", "534507E9 - PSU Private Server.patch.toml"))) return Path.Combine(d.FullName, "patches");
            return null;
        }

        /// <summary>A 360 NMLB/TMLB part at d[at] (big-endian; Blowfish on big-endian words; PRS), plain.</summary>
        static Part Read(byte[] d, int at, uint entryKey)
        {
            var p = new Part { Tex = d[at] == (byte)'T' };
            int head = p.Tex ? 0x20 : 0x30;
            p.Head = new byte[head]; Array.Copy(d, at, p.Head, 0, head);
            uint hdr = Be(d, at + 8), n = Be(d, at + 12), unc = Be(d, at + 16), comp = Be(d, at + 20), ptrlen = p.Tex ? 0 : Be(d, at + 0x18);
            uint key = p.Tex ? entryKey : Be(d, at + 0x1C);
            var bf = key != 0 ? new Blowfish(key, false) : null;
            for (int i = 0; i < n; i++)
            {
                int e = at + head + 0x60 * i;
                var mid = new byte[0x30]; Array.Copy(d, e + 16, mid, 0, 0x30);
                bf?.Decrypt(mid, 0x30);
                var en = new Entry { Lead = d.Skip(e).Take(16).ToArray(), Name = mid.Take(0x20).ToArray(), Sub = d.Skip(e + 0x40).Take(0x20).ToArray(), Nums = new uint[4] };
                for (int k = 0; k < 4; k++) en.Nums[k] = Be(mid, 0x20 + 4 * k);
                p.Entries.Add(en);
            }
            int dataAt = at + Up((int)hdr, 0x800), size = (int)(comp != 0 ? comp : unc);
            var raw = new byte[size]; Array.Copy(d, dataAt, raw, 0, size);
            if (bf != null && !p.Tex) bf.Decrypt(raw, raw.Length & ~7);
            p.Body = comp != 0 ? Prs.Unpack(raw, (int)unc) : raw;
            p.End = at + Up(dataAt - at + size, 0x800);
            for (int i = 0; i < ptrlen / 4; i++) p.Ptrs.Add(Be(d, p.End + 4 * i));
            if (ptrlen != 0) p.End = at + Up(p.End - at + (int)ptrlen, 0x800);
            return p;
        }

        /// <summary>+6 of an NMLB's header: the bytes its file names take together, which the game sets aside as it loads the pack. The source's own number stays unless
        /// files were added past it (the map merge left xf_sn_cg8116_00.nbl with a PSP map's 0x117 for 0x48B; added 2026-12-22).</summary>
        static void NameRoom(byte[] o, Part p)
        {
            if (p.Tex) return;
            int need = p.Entries.Sum(e => e.Text.Length + 1);
            if (((o[6] << 8) | o[7]) < need) { o[6] = (byte)(need >> 8); o[7] = (byte)need; }
        }

        /// <summary>A part plain: no key, no compression (texNumbers: an NMLB's TMLB header size, body size, 0, count; null for a TMLB).</summary>
        static byte[] Write(Part p, uint[] texNumbers)
        {
            int head = p.Tex ? 0x20 : 0x30, n = p.Entries.Count, hdr = head + 0x60 * n;
            var o = new byte[Up(hdr, 0x800)];
            Array.Copy(p.Head, o, head); NameRoom(o, p);
            Be(o, 8, (uint)hdr); Be(o, 12, (uint)n); Be(o, 16, (uint)p.Body.Length); Be(o, 20, 0);
            if (!p.Tex) { Be(o, 0x18, (uint)(p.Ptrs.Count * 4)); Be(o, 0x1C, 0); for (int i = 0; i < 4; i++) Be(o, 0x20 + 4 * i, texNumbers[i]); }
            for (int i = 0; i < n; i++)
            {
                var e = p.Entries[i];
                int at = head + 0x60 * i;
                Array.Copy(e.Lead, 0, o, at, 16);
                Array.Copy(e.Name, 0, o, at + 16, 0x20);
                for (int k = 0; k < 4; k++) Be(o, at + 0x30 + 4 * k, e.Nums[k]);
                Array.Copy(e.Sub, 0, o, at + 0x40, 0x20);
            }
            var ms = new MemoryStream();
            ms.Write(o, 0, o.Length);
            ms.Write(p.Body, 0, p.Body.Length);
            ms.Write(new byte[Up(p.Body.Length, 0x800) - p.Body.Length], 0, Up(p.Body.Length, 0x800) - p.Body.Length);
            if (p.Ptrs.Count > 0)
            {
                var t = new byte[Up(p.Ptrs.Count * 4, 0x800)];
                for (int i = 0; i < p.Ptrs.Count; i++) Be(t, 4 * i, p.Ptrs[i]);
                ms.Write(t, 0, t.Length);
            }
            return ms.ToArray();
        }

        /// <summary>A part as the game's own are written: its entries' names and numbers in Blowfish with the pack's key, its body PRS-compressed
        /// (PrsPack) and, for an NMLB, Blowfish over the compressed bytes; a TMLB's body is compressed only (added 2026-12-19: the plain repack
        /// doubled ga_PlyCommon.nbl and was a suspect in the 0.6.321 hang). texNumbers: an NMLB's TMLB header length, body, compressed body, count.</summary>
        static byte[] WriteKeyed(Part p, uint[] texNumbers, uint key)
        {
            int head = p.Tex ? 0x20 : 0x30, n = p.Entries.Count, hdr = head + 0x60 * n;
            var bf = key != 0 ? new Blowfish(key, false) : null;
            var comp = PrsPack.Pack(p.Body);
            var o = new byte[Up(hdr, 0x800)];
            Array.Copy(p.Head, o, head); NameRoom(o, p);
            Be(o, 8, (uint)hdr); Be(o, 12, (uint)n); Be(o, 16, (uint)p.Body.Length); Be(o, 20, (uint)comp.Length);
            if (!p.Tex) { Be(o, 0x18, (uint)(p.Ptrs.Count * 4)); Be(o, 0x1C, key); for (int i = 0; i < 4; i++) Be(o, 0x20 + 4 * i, texNumbers[i]); }
            for (int i = 0; i < n; i++)
            {
                var e = p.Entries[i];
                int at = head + 0x60 * i;
                var mid = new byte[0x30];
                Array.Copy(e.Name, 0, mid, 0, 0x20);
                for (int k = 0; k < 4; k++) Be(mid, 0x20 + 4 * k, e.Nums[k]);
                bf?.Encrypt(mid, 0x30);
                Array.Copy(e.Lead, 0, o, at, 16); Array.Copy(mid, 0, o, at + 16, 0x30); Array.Copy(e.Sub, 0, o, at + 0x40, 0x20);
            }
            if (!p.Tex) bf?.Encrypt(comp, comp.Length & ~7);
            var ms = new MemoryStream();
            ms.Write(o, 0, o.Length);
            ms.Write(comp, 0, comp.Length);
            ms.Write(new byte[Up(comp.Length, 0x800) - comp.Length], 0, Up(comp.Length, 0x800) - comp.Length);
            if (p.Ptrs.Count > 0)
            {
                var t = new byte[Up(p.Ptrs.Count * 4, 0x800)];
                for (int i = 0; i < p.Ptrs.Count; i++) Be(t, 4 * i, p.Ptrs[i]);
                ms.Write(t, 0, t.Length);
            }
            return ms.ToArray();
        }

        /// <summary>The common steps and what goes in their place (added 2026-12-19). Forward: PSPI's player roll (.nom, Retarget.Convert). Left and
        /// right: PSPI's generic gun-NPC side rolls (en_nm_hg_mv_roll_l/r.ynm; the same tracks as en2_nm_hg, en_nm_2hg, en_nm_rf and en_nm_sg, so no
        /// weapon pose; DLC-PSPI media/_unlisted/0bb86800_nbl_nodemot_filelist.nbl, already 360 .ynm; the player's 28 nodes, the same 25 animated as
        /// the beta's steps; 33 frames at 30 fps), laid out by Retarget.FromYnm: their root travel (40.8 left, 44.1 right over 32 frames) dropped
        /// for the code push, the Navel raised 0.63 so the ankles stand where the beta's own step_f has them at frame 0.</summary>
        static readonly (string[] Steps, string Source, string Template, float Height)[] StepMoves =
        {
            (new[] { "pm00M_pl_nm_00_mv_step_f.ynm", "pm00W_pl_nw_00_mv_step_f.ynm" }, NameM + ".nom", "pm00M_pl_nm_00_mv_step_f.ynm", 0f),
            (new[] { "pm00M_pl_nm_00_mv_step_l.ynm", "pm00W_pl_nw_00_mv_step_l.ynm" }, "en_nm_hg_mv_roll_l.ynm", "pm00M_pl_nm_00_mv_step_l.ynm", 0.63f),
            (new[] { "pm00M_pl_nm_00_mv_step_r.ynm", "pm00W_pl_nw_00_mv_step_r.ynm" }, "en_nm_hg_mv_roll_r.ynm", "pm00M_pl_nm_00_mv_step_r.ynm", 0.63f),
        };

        /// <summary>
        /// The game's own pack (from DLC-PSPI/backup) with every StepMoves source in place of its steps (added 2026-12-19, ReplaceStep for a list):
        /// each move built against the pack's own template step (file-relative), its bytes at the end of the body (the old bytes and pointers stay,
        /// unused), the pack written back keyed and compressed (WriteKeyed), every other file and picture checked byte for byte.
        /// </summary>
        /// <summary>The rolls in slots of their own (roll.json pspi_roll_motion 3, added 2026-12-19: with the rolls in the common steps, holding the
        /// lock-on and moving strafed with rolls, since the beta's lock-on strafe plays the steps). Three files the game never plays become the rolls:
        /// the male dummy (forward), the male guard (left), the female guard (right; the beta has no guard, nothing plays slot 15); the rolls are the
        /// same for both genders. The female dummy stays the dummy.</summary>
        static readonly (string[] Steps, string Source, string Template, float Height)[] OwnMoves =
        {
            (new[] { "pm00M_pl_nm_dummy.ynm" }, NameM + ".nom", "pm00M_pl_nm_00_mv_step_f.ynm", 0f),
            (new[] { "pm00M_pl_nm_00_guard.ynm" }, "en_nm_hg_mv_roll_l.ynm", "pm00M_pl_nm_00_mv_step_l.ynm", 0.63f),
            (new[] { "pm00W_pl_nm_00_guard.ynm" }, "en_nm_hg_mv_roll_r.ynm", "pm00M_pl_nm_00_mv_step_r.ynm", 0.63f),
            // added 2026-12-24: the same people's back roll (the Rogues' own; byte for byte su_en_handgun_share.nbl's) and forward roll, in the two far-away walk files no
            // table names and no code asks for (827463D0's list only loads them)
            (new[] { "pl_lod_walk.ynm" }, "en_nm_hg_mv_roll_b.ynm", "pm00M_pl_nm_00_mv_step_b.ynm", 0.63f),
            (new[] { "pl_lod_wait.ynm" }, "en_nm_hg_mv_roll_f.ynm", "pm00M_pl_nm_00_mv_step_f.ynm", 0.63f),
        };

        /// <summary>Slot -> the motion it names, in both common tables (M and W) for OwnMoves: 18 forward, 19 left, 15 right (the roll check's
        /// motion choice, roll_side.sel_words), and every dummy slot the game may play (10, 14, 34, 35) on the female dummy, which stays a dummy.</summary>
        static readonly (int Slot, string Motion, float Blend)[] OwnSlots =
        {
            (18, "pm00M_pl_nm_dummy", 2f), (19, "pm00M_pl_nm_00_guard", 2f), (15, "pm00W_pl_nm_00_guard", 2f),
            (39, "pl_lod_walk", 2f), (38, "pl_lod_wait", 2f),      // back, the Rogues' forward (added 2026-12-24); 36-39 are dummies nothing plays
            (10, "pm00W_pl_nm_dummy", 6f), (14, "pm00W_pl_nm_dummy", 6f), (34, "pm00W_pl_nm_dummy", 6f), (35, "pm00W_pl_nm_dummy", 6f),
        };

        static void SetSlots(Part m, List<string> tables)
        {
            foreach (var tbl in new[] { "MotTbl_00_COMMON_M.ynr", "MotTbl_00_COMMON_W.ynr" })
            {
                var e = m.Entries.FirstOrDefault(x => x.Text == tbl);
                if (e == null) continue;
                int f = (int)e.Nums[0], root = (int)Be(m.Body, f + 8), n = m.Body[f + root + 4], first = f + root - n * 0x40;
                foreach (var (slot, motion, blend) in OwnSlots)
                {
                    int o = first + 0x40 * slot;
                    string was = Encoding.ASCII.GetString(m.Body, o + 24, 0x28).Split('\0')[0];
                    if (!was.EndsWith("dummy") && !was.EndsWith("_guard") && !was.StartsWith("pl_lod_")) throw new Exception(tbl + " slot " + slot + " holds " + was + ", not a dummy or guard row: left alone");
                    Be(m.Body, o, Hash(motion));
                    foreach (var (k, v) in new[] { (4, -1f), (8, -1f), (12, 1f), (16, blend) }) Be(m.Body, o + k, BitConverter.ToUInt32(BitConverter.GetBytes(v), 0));
                    m.Body[o + 20] = 0x01; m.Body[o + 21] = 0xFF; m.Body[o + 22] = 0; m.Body[o + 23] = 0;
                    var nm = new byte[0x28]; Encoding.ASCII.GetBytes(motion).CopyTo(nm, 0); Array.Copy(nm, 0, m.Body, o + 24, 0x28);
                }
                tables.Add(tbl);
            }
        }

        static byte[] ReplaceSteps(byte[] d, IDictionary<string, byte[]> sources, out string said) => ReplaceSteps(d, sources, false, out said);

        static byte[] ReplaceSteps(byte[] d, IDictionary<string, byte[]> sources, bool own, out string said)
        {
            var m = Read(d, 0, 0);
            uint key = Be(d, 0x1C);
            Part t = m.End + 4 <= d.Length && Encoding.ASCII.GetString(d, m.End, 4) == "TMLB" ? Read(d, m.End, key) : null;
            byte[] FileRelative(Entry e)
            {
                var b = Slice(m.Body, e);
                for (int k = 0; k < e.Nums[3] / 4; k++) { int at = (int)m.Ptrs[(int)(e.Nums[2] / 4) + k] - (int)e.Nums[0]; Be(b, at, Be(b, at) - e.Nums[0]); }
                return b;
            }
            // every move first, from the pack as the game has it (templates before anything is moved)
            var moves = new List<(string[] Steps, (byte[] Data, List<int> Pointers) Ynm)>();
            foreach (var s in own ? OwnMoves : StepMoves)
            {
                var te = m.Entries.FirstOrDefault(e => e.Text == s.Template) ?? throw new Exception("no " + s.Template);
                var tpl = FileRelative(te);
                var src = sources[s.Source];
                var ynm = s.Source.EndsWith(".nom") ? Retarget.Convert(src, Retarget.Identity(), tpl)
                                                    : Retarget.FromYnm(src, Retarget.Identity(), tpl, true, s.Height);
                moves.Add((s.Steps, ynm));
            }
            var oldFiles = m.Entries.Select(e => (e.Text, Slice(m.Body, e))).ToList();
            var body = new MemoryStream(); body.Write(m.Body, 0, m.Body.Length);
            var placed = new Dictionary<string, (int Pos, byte[] Bytes)>();
            foreach (var (steps, ynm) in moves)
                foreach (var name in steps)
                {
                    var e = m.Entries.FirstOrDefault(x => x.Text == name);
                    if (e == null) continue;
                    while (body.Length % 0x20 != 0) body.WriteByte(0);
                    int pos = (int)body.Length, ptrStart = m.Ptrs.Count * 4;
                    var bytes = (byte[])ynm.Data.Clone();
                    foreach (int at in ynm.Pointers) { Be(bytes, at, Be(bytes, at) + (uint)pos); m.Ptrs.Add((uint)(pos + at)); }
                    body.Write(bytes, 0, bytes.Length);
                    e.Nums = new[] { (uint)pos, (uint)bytes.Length, (uint)ptrStart, (uint)(ynm.Pointers.Count * 4) };
                    if (Encoding.ASCII.GetString(e.Sub, 0, 4) == "NYIF")
                    { Be(e.Sub, 16, (uint)bytes.Length); Be(e.Sub, 20, (uint)bytes.Length + 0x20); Be(e.Sub, 24, (uint)Up(ynm.Pointers.Count * 4 + 0x10, 0x10)); }
                    placed[name] = (pos, bytes);
                }
            while (body.Length % 0x20 != 0) body.WriteByte(0);
            m.Body = body.ToArray();
            var tables = new List<string>();
            if (own) SetSlots(m, tables);
            byte[] ot = new byte[0]; uint tComp = 0;
            if (t != null) { ot = WriteKeyed(t, null, key); tComp = Be(ot, 20); }
            var nums = t != null ? new[] { (uint)(0x20 + 0x60 * t.Entries.Count), (uint)t.Body.Length, tComp, (uint)t.Entries.Count } : new uint[4];
            var om = WriteKeyed(m, nums, key);
            var all = new byte[om.Length + ot.Length]; om.CopyTo(all, 0); ot.CopyTo(all, om.Length);
            var back = Nbl.Read(all);
            foreach (var (name, bytes) in oldFiles)
            {
                var e = back.Files.FirstOrDefault(x => x.Name == name) ?? throw new Exception("read back: " + name + " missing");
                var got = new byte[e.Size]; Array.Copy(back.Body, e.Pos, got, 0, e.Size);
                if (tables.Contains(name)) continue;            // the common tables: their slots changed (SetSlots)
                var want = placed.TryGetValue(name, out var pl) ? pl.Bytes : bytes;
                if (!got.SequenceEqual(want)) throw new Exception("read back: " + name + " differs");
            }
            if (t != null)
            {
                var tb = Nbl.Read(all, om.Length, key, false); var ta = Nbl.Read(d, m.End, key, false);
                if (!tb.Files.Select(x => x.Name).SequenceEqual(ta.Files.Select(x => x.Name)) || !tb.Body.SequenceEqual(ta.Body)) throw new Exception("read back: the pictures differ");
            }
            said = "PSPI's rolls in place of " + string.Join(", ", placed.Keys) + (tables.Count > 0 ? "; slots 18, 19, 15, 39, 38 of " + string.Join(", ", tables) : "") + " (" + d.Length + " -> " + all.Length + " bytes, keyed and compressed)";
            return all;
        }

        static readonly string[] StepNames = { "pm00M_pl_nm_00_mv_step_f.ynm", "pm00W_pl_nw_00_mv_step_f.ynm" };

        /// <summary>
        /// The game's own pack (from DLC-PSPI/backup, so every run starts from the original) with PSPI's roll in place of the common forward step
        /// (roll.json pspi_roll_motion 2, added 2026-12-19): the roll button plays slot 3 of the common set, the step, so no name list, loader or
        /// table changes. The roll: Retarget.Convert of PSPI's .nom (the two player skeletons are the same 28 nodes), the pack's own male step as the
        /// template for the nodes the roll leaves still. The new bytes go at the end of the body (the step's old bytes and pointers stay, unused);
        /// the pack is written back keyed and compressed as the game's (WriteKeyed); every other file and picture is checked byte for byte.
        /// </summary>
        static byte[] ReplaceStep(byte[] d, byte[] nom, out string said)
        {
            var m = Read(d, 0, 0);
            uint key = Be(d, 0x1C);
            Part t = m.End + 4 <= d.Length && Encoding.ASCII.GetString(d, m.End, 4) == "TMLB" ? Read(d, m.End, key) : null;
            var male = m.Entries.FirstOrDefault(e => e.Text == StepNames[0]) ?? throw new Exception("no " + StepNames[0]);
            // the template, file-relative: its pointer fields less its place in the body
            var tpl = Slice(m.Body, male);
            for (int k = 0; k < male.Nums[3] / 4; k++) { int at = (int)m.Ptrs[(int)(male.Nums[2] / 4) + k] - (int)male.Nums[0]; Be(tpl, at, Be(tpl, at) - male.Nums[0]); }
            var roll = Retarget.Convert(nom, Retarget.Identity(), tpl);
            var oldFiles = m.Entries.Select(e => (e.Text, Slice(m.Body, e))).ToList();
            var body = new MemoryStream(); body.Write(m.Body, 0, m.Body.Length);
            var placed = new Dictionary<string, (int Pos, byte[] Bytes)>();
            foreach (var name in StepNames)
            {
                var e = m.Entries.FirstOrDefault(x => x.Text == name);
                if (e == null) continue;
                while (body.Length % 0x20 != 0) body.WriteByte(0);
                int pos = (int)body.Length, ptrStart = m.Ptrs.Count * 4;
                var bytes = (byte[])roll.Data.Clone();
                foreach (int at in roll.Pointers) { Be(bytes, at, Be(bytes, at) + (uint)pos); m.Ptrs.Add((uint)(pos + at)); }
                body.Write(bytes, 0, bytes.Length);
                e.Nums = new[] { (uint)pos, (uint)bytes.Length, (uint)ptrStart, (uint)(roll.Pointers.Count * 4) };
                if (Encoding.ASCII.GetString(e.Sub, 0, 4) == "NYIF")
                { Be(e.Sub, 16, (uint)bytes.Length); Be(e.Sub, 20, (uint)bytes.Length + 0x20); Be(e.Sub, 24, (uint)Up(roll.Pointers.Count * 4 + 0x10, 0x10)); }
                placed[name] = (pos, bytes);
            }
            while (body.Length % 0x20 != 0) body.WriteByte(0);
            m.Body = body.ToArray();
            byte[] ot = new byte[0]; uint tComp = 0;
            if (t != null) { ot = WriteKeyed(t, null, key); tComp = Be(ot, 20); }
            var nums = t != null ? new[] { (uint)(0x20 + 0x60 * t.Entries.Count), (uint)t.Body.Length, tComp, (uint)t.Entries.Count } : new uint[4];
            var om = WriteKeyed(m, nums, key);
            var all = new byte[om.Length + ot.Length]; om.CopyTo(all, 0); ot.CopyTo(all, om.Length);
            // read back with the viewers' reader (Blowfish and PRS undone): the steps are the roll, everything else as it was
            var back = Nbl.Read(all);
            foreach (var (name, bytes) in oldFiles)
            {
                var e = back.Files.FirstOrDefault(x => x.Name == name) ?? throw new Exception("read back: " + name + " missing");
                var got = new byte[e.Size]; Array.Copy(back.Body, e.Pos, got, 0, e.Size);
                var want = placed.TryGetValue(name, out var pl) ? pl.Bytes : bytes;
                if (!got.SequenceEqual(want)) throw new Exception("read back: " + name + " differs");
            }
            if (t != null)
            {
                var tb = Nbl.Read(all, om.Length, key, false); var ta = Nbl.Read(d, m.End, key, false);
                if (!tb.Files.Select(x => x.Name).SequenceEqual(ta.Files.Select(x => x.Name)) || !tb.Body.SequenceEqual(ta.Body)) throw new Exception("read back: the pictures differ");
            }
            said = "PSPI's roll in place of " + string.Join(", ", placed.Keys) + " (" + roll.Data.Length + " bytes, " + d.Length + " -> " + all.Length + " bytes, keyed and compressed)";
            return all;
        }

        /// <summary>The pack with the rolls added and slot 18 of its common motion tables naming them; null when it already has them.</summary>
        static byte[] Add(byte[] d, IList<(string Name, (byte[] Data, List<int> Pointers) Ynm)> adds, out string said)
        {
            var m = Read(d, 0, 0);
            uint key = Be(d, 0x1C);
            Part t = m.End + 4 <= d.Length && Encoding.ASCII.GetString(d, m.End, 4) == "TMLB" ? Read(d, m.End, key) : null;
            var names = m.Entries.Select(e => e.Text).ToList();
            if (adds.All(a => names.Contains(a.Name))) { said = "has the roll already"; return null; }
            var oldFiles = m.Entries.Select(e => (e.Text, Slice(m.Body, e))).ToList();
            var tmpl = m.Entries.FirstOrDefault(e => e.Text.EndsWith(".ynm")) ?? m.Entries[0];
            var body = new MemoryStream(); body.Write(m.Body, 0, m.Body.Length);
            foreach (var (name, ynm) in adds.Where(a => !names.Contains(a.Name)))
            {
                while (body.Length % 0x20 != 0) body.WriteByte(0);
                int pos = (int)body.Length;
                var bytes = (byte[])ynm.Data.Clone();
                int ptrStart = m.Ptrs.Count * 4;
                foreach (int at in ynm.Pointers) { Be(bytes, at, Be(bytes, at) + (uint)pos); m.Ptrs.Add((uint)(pos + at)); }
                body.Write(bytes, 0, bytes.Length);
                var e = new Entry { Lead = (byte[])tmpl.Lead.Clone(), Name = new byte[0x20], Sub = (byte[])tmpl.Sub.Clone(), Nums = new[] { (uint)pos, (uint)bytes.Length, (uint)ptrStart, (uint)(ynm.Pointers.Count * 4) } };
                Encoding.ASCII.GetBytes(name).CopyTo(e.Name, 0);
                if (Encoding.ASCII.GetString(e.Sub, 0, 4) == "NYIF")
                { Be(e.Sub, 16, (uint)bytes.Length); Be(e.Sub, 20, (uint)bytes.Length + 0x20); Be(e.Sub, 24, (uint)Up(ynm.Pointers.Count * 4 + 0x10, 0x10)); }
                m.Entries.Add(e);
            }
            while (body.Length % 0x20 != 0) body.WriteByte(0);
            m.Body = body.ToArray();
            for (int i = 0; i < m.Entries.Count; i++) m.Entries[i].Lead[4] = (byte)(i + 1 < m.Entries.Count ? 0x60 : 0);     // the next entry's size; the last 0
            // slot 18 of the common motion tables
            var tables = new List<string>();
            foreach (var (tbl, roll) in new[] { ("MotTbl_00_COMMON_M.ynr", NameM), ("MotTbl_00_COMMON_W.ynr", NameW) })
            {
                var e = m.Entries.FirstOrDefault(x => x.Text == tbl);
                if (e == null) continue;
                int f = (int)e.Nums[0], root = (int)Be(m.Body, f + 8), n = m.Body[f + root + 4], o = f + root - n * 0x40 + 0x40 * RollPatch.Slot;
                string was = Encoding.ASCII.GetString(m.Body, o + 24, 0x28).Split('\0')[0];
                if (!was.EndsWith("dummy") && was != roll) throw new Exception(tbl + " slot " + RollPatch.Slot + " holds " + was + ", not the beta's dummy row: left alone");
                Be(m.Body, o, Hash(roll));
                foreach (var (k, v) in new[] { (4, -1f), (8, -1f), (12, 1f), (16, Blend) }) Be(m.Body, o + k, BitConverter.ToUInt32(BitConverter.GetBytes(v), 0));
                m.Body[o + 20] = 0x01; m.Body[o + 21] = 0xFF; m.Body[o + 22] = 0; m.Body[o + 23] = 0;
                var nm = new byte[0x28]; Encoding.ASCII.GetBytes(roll).CopyTo(nm, 0); Array.Copy(nm, 0, m.Body, o + 24, 0x28);
                tables.Add(tbl);
            }
            byte[] ot = t != null ? Write(t, null) : new byte[0];
            var nums = t != null ? new[] { (uint)Up(0x20 + 0x60 * t.Entries.Count, 0x800), (uint)t.Body.Length, 0u, (uint)t.Entries.Count } : new uint[4];
            var om = Write(m, nums);
            var all = new byte[om.Length + ot.Length]; om.CopyTo(all, 0); ot.CopyTo(all, om.Length);
            // read back as the viewers read it: every file as before (the tables but for slot 18), the rolls, the pictures byte for byte
            var back = Nbl.Read(all);
            foreach (var (name, bytes) in oldFiles)
            {
                var e = back.Files.FirstOrDefault(x => x.Name == name) ?? throw new Exception("read back: " + name + " missing");
                var got = new byte[e.Size]; Array.Copy(back.Body, e.Pos, got, 0, e.Size);
                if (!tables.Contains(name) && !got.SequenceEqual(bytes)) throw new Exception("read back: " + name + " differs");
            }
            if (t != null)
            {
                var tb = Nbl.Read(all, om.Length, 0, false); var ta = Nbl.Read(d, m.End, key, false);
                if (!tb.Files.Select(x => x.Name).SequenceEqual(ta.Files.Select(x => x.Name)) || !tb.Body.SequenceEqual(ta.Body)) throw new Exception("read back: the pictures differ");
            }
            said = "added " + string.Join(", ", adds.Select(a => a.Name)) + (tables.Count > 0 ? "; slot " + RollPatch.Slot + " of " + string.Join(", ", tables) : "") + " (" + d.Length + " -> " + all.Length + " bytes)";
            return all;
        }

        static byte[] Slice(byte[] body, Entry e) { var b = new byte[e.Nums[1]]; Array.Copy(body, e.Nums[0], b, 0, b.Length); return b; }

        /// <summary>The beta's motion name hash (821F7958): CRC over the name, polynomial 0xDB710641 with an arithmetic right shift, complemented.</summary>
        static uint Hash(string name)
        {
            uint x = 0xFFFFFFFF;
            foreach (byte c in Encoding.ASCII.GetBytes(name))
            {
                x ^= c;
                for (int i = 0; i < 8; i++) { bool lo = (x & 1) != 0; if (lo) x ^= 0xDB710641; x = (x >> 1) | (x & 0x80000000); }
            }
            return ~x;
        }
    

        /// <summary>
        /// PSPI's PP bar into the beta's HUD picture (request 2026-12-19: 'you are just inserting the pp bar from pspi into the hud next to the current pp
        /// bar but calling it stamina'). PSPI's window package (DLC-PSPI, the catalog file holding ad_icon_all.unr) has the player gauge as one picture
        /// (ad_icon_all.xvr 512x256 ARGB8888, record 315 at 186,86 144x28) with the HP bar slot above the PP bar slot; the PP bar is 268..325 x 104..109
        /// (58x6: a dark 1 px border, inside rows grey 91 / grey 150). Its even middle is widened to the beta's HP bar width (95x6, inside 93x4) and drawn
        /// at (403,134) of the beta's ad_icon_all.xvr (512x512 ARGB4444, Z order) in ga_window.nbl and ga_window_w.nbl, with a 4x4 white block at
        /// (403,142) for the fill. That corner (401..500 x 132..148) is clear in the picture and no ad_icon_all.ynr record covers it (all 371 checked;
        /// the Item Manager's mag icons go into records 3 and 4 at 54..90 x 0..18). ad_icon_all.ynr gets records 371 (the bar) and 372 (2x2 white) and
        /// moves to the end of the pack's body (it has no pointers; its old bytes stay, unused). Every other file and every other picture byte stays as
        /// it was (checked by reading back). A second run finds records 371/372 already there and changes nothing.
        /// </summary>
        static class StaminaBar
        {
            static readonly string[] Packs = { "ga_window.nbl", "ga_window_w.nbl" };
            const int SrcL = 268, SrcR = 325, SrcT = 104, SrcB = 109;          // PSPI's PP bar in its ad_icon_all.xvr
            const int BarX = 403, BarY = 134, BarW = 95, BarH = 6;             // where it goes in the beta's, widened
            const int WhiteX = 403, WhiteY = 142;                              // 4x4 white; record 372 = its middle 2x2
            const int FreeX = 401, FreeY = 132, FreeW = 99, FreeH = 16;        // must be clear and unclaimed before the first run
            const int Records = 371;

            static int Morton(int x, int y) { int r = 0; for (int i = 0; i < 11; i++) r |= ((x >> i) & 1) << (2 * i) | ((y >> i) & 1) << (2 * i + 1); return r; }
            static float F(byte[] d, int o) => BitConverter.ToSingle(new[] { d[o + 3], d[o + 2], d[o + 1], d[o] }, 0);
            static void F(byte[] d, int o, float v) { var b = BitConverter.GetBytes(v); d[o] = b[3]; d[o + 1] = b[2]; d[o + 2] = b[1]; d[o + 3] = b[0]; }
            static byte[] Rec(int x0, int y0, int x1, int y1) { var r = new byte[16]; F(r, 0, x0 / 512f); F(r, 4, y0 / 512f); F(r, 8, x1 / 512f); F(r, 12, y1 / 512f); return r; }

            /// <summary>A picture's pixels as ARGB ints (360 XVR: 0x20-byte head, Z order in squares of the shorter side).</summary>
            static int[] Pixels(byte[] body, Entry e, out int w, out int h, out int fmt)
            {
                int g = Encoding.ASCII.GetString(e.Sub).IndexOf("PVRT", StringComparison.Ordinal);
                fmt = e.Sub[g + 8]; w = BitConverter.ToUInt16(e.Sub, g + 12); h = BitConverter.ToUInt16(e.Sub, g + 14);
                int bpp = fmt == 6 ? 4 : 2, side = Math.Min(w, h), start = (int)e.Nums[0] + 0x20;
                var px = new int[w * h];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int blk = w >= h ? x / side : y / side, k = start + (blk * side * side + Morton(x % side, y % side)) * bpp;
                        if (bpp == 4) px[y * w + x] = body[k + 3] << 24 | body[k + 2] << 16 | body[k + 1] << 8 | body[k];
                        else
                        {
                            int v = body[k] | body[k + 1] << 8;
                            if (fmt != 4) throw new Exception("picture format " + fmt + " not handled");
                            px[y * w + x] = ((v >> 12) & 15) * 17 << 24 | ((v >> 8) & 15) * 17 << 16 | ((v >> 4) & 15) * 17 << 8 | (v & 15) * 17;
                        }
                    }
                return px;
            }

            /// <summary>PSPI's PP bar, widened to BarW (its middle columns are all the same, checked).</summary>
            static int[] PspiBar(string dlc)
            {
                var cat = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(File.ReadAllText(Path.Combine(dlc, "catalog.json")));
                string rel = ((object[])cat["files"]).Cast<Dictionary<string, object>>()
                    .Where(f => f.TryGetValue("inside", out var ins) && ins is object[] a && a.Any(x => Convert.ToString(x) == "ad_icon_all.unr")).Select(f => Convert.ToString(f["path"])).FirstOrDefault()
                    ?? throw new Exception("no window package (ad_icon_all.unr) in DLC-PSPI: import pspi first");
                var d = File.ReadAllBytes(Path.Combine(dlc, rel.Replace('/', Path.DirectorySeparatorChar)));
                var m = Read(d, 0, 0);
                var t = Read(d, m.End, Be(d, 0x1C));
                var e = t.Entries.FirstOrDefault(x => x.Text == "ad_icon_all.xvr") ?? throw new Exception(rel + ": no ad_icon_all.xvr");
                var px = Pixels(t.Body, e, out int w, out int h, out int fmt);
                if (w != 512 || h != 256) throw new Exception(rel + ": ad_icon_all.xvr is " + w + "x" + h + ", not PSPI's 512x256");
                int Px(int x, int y) => px[y * w + x];
                bool Dark(int c) => (uint)c >> 24 > 200 && (c & 0xFFFFFF) < 0x101010;
                for (int y = SrcT; y <= SrcB; y++)
                    if (!Dark(Px(SrcL, y)) || !Dark(Px(SrcR, y))) throw new Exception("PSPI's PP bar is not at " + SrcL + ".." + SrcR + " x " + SrcT + ".." + SrcB);
                for (int x = SrcL + 2; x < SrcR; x++)
                    for (int y = SrcT; y <= SrcB; y++)
                        if (Px(x, y) != Px(SrcL + 1, y)) throw new Exception("PSPI's PP bar middle is not even at " + x + "," + y);
                var bar = new int[BarW * BarH];
                for (int y = 0; y < BarH; y++)
                {
                    bar[y * BarW] = Px(SrcL, SrcT + y);
                    bar[y * BarW + BarW - 1] = Px(SrcR, SrcT + y);
                    for (int x = 1; x < BarW - 1; x++) bar[y * BarW + x] = Px(SrcL + 1, SrcT + y);
                }
                return bar;
            }

            public static Dictionary<string, object> Install(string game, bool dry)
            {
                string data = Path.Combine(game, "DATA"), dlc = Path.Combine(data, "DLC-PSPI");
                var bar = PspiBar(dlc);
                var done = new Dictionary<string, object>();
                foreach (var pack in Packs)
                {
                    string path = Path.Combine(data, pack);
                    if (!File.Exists(path)) { done[pack] = "missing"; continue; }
                    var before = File.ReadAllBytes(path);
                    var after = Add(before, bar, out string said);
                    done[pack] = said;
                    if (dry || after == null) continue;
                    string keep = Path.Combine(dlc, "backup", pack);
                    if (!File.Exists(keep)) { Directory.CreateDirectory(Path.GetDirectoryName(keep)); File.Copy(path, keep); }
                    File.WriteAllBytes(path, after);
                }
                return done;
            }

            /// <summary>The pack with PSPI's PP bar in its HUD picture and records 371/372; null when it has them already.</summary>
            static byte[] Add(byte[] d, int[] bar, out string said)
            {
                var m = Read(d, 0, 0);
                uint key = Be(d, 0x1C);
                if (!(m.End + 4 <= d.Length && Encoding.ASCII.GetString(d, m.End, 4) == "TMLB")) throw new Exception("no picture part");
                var t = Read(d, m.End, key);
                var ye = m.Entries.FirstOrDefault(x => x.Text == "ad_icon_all.ynr") ?? throw new Exception("no ad_icon_all.ynr");
                var xe = t.Entries.FirstOrDefault(x => x.Text == "ad_icon_all.xvr") ?? throw new Exception("no ad_icon_all.xvr");
                var ynr = Slice(m.Body, ye);
                byte[] recBar = Rec(BarX, BarY, BarX + BarW, BarY + BarH), recWhite = Rec(WhiteX + 1, WhiteY + 1, WhiteX + 3, WhiteY + 3);
                int count = (ynr.Length - 0x10) / 16;
                if (count == Records + 2 && ynr.Skip(0x10 + 16 * Records).Take(16).SequenceEqual(recBar) && ynr.Skip(0x10 + 16 * (Records + 1)).Take(16).SequenceEqual(recWhite))
                { said = "has the stamina bar already"; return null; }
                if (count != Records) throw new Exception("ad_icon_all.ynr has " + count + " records, not the beta's " + Records + ": left alone");
                for (int i = 0; i < count; i++)
                {
                    int o = 0x10 + 16 * i;
                    float x0 = F(ynr, o) * 512, y0 = F(ynr, o + 4) * 512, x1 = F(ynr, o + 8) * 512, y1 = F(ynr, o + 12) * 512;
                    if (x0 < FreeX + FreeW && x1 > FreeX && y0 < FreeY + FreeH && y1 > FreeY) throw new Exception("record " + i + " covers the bar's corner: left alone");
                }
                var px = Pixels(t.Body, xe, out int w, out int h, out int fmt);
                if (w != 512 || h != 512 || fmt != 4) throw new Exception("ad_icon_all.xvr is " + w + "x" + h + " format " + fmt + ", not 512x512 ARGB4444");
                for (int y = FreeY; y < FreeY + FreeH; y++)
                    for (int x = FreeX; x < FreeX + FreeW; x++)
                        if ((uint)px[y * w + x] >> 24 != 0) throw new Exception("the bar's corner is not clear at " + x + "," + y + ": left alone");
                // the pictures: the bar and the white block, ARGB4444 little-endian in Z order (the picture's own format)
                var oldTex = (byte[])t.Body.Clone();
                int pix = (int)xe.Nums[0] + 0x20;
                void Put(int x, int y, int c)
                {
                    int v = ((c >> 28) & 15) << 12 | ((c >> 20) & 15) << 8 | ((c >> 12) & 15) << 4 | ((c >> 4) & 15), k = pix + Morton(x, y) * 2;
                    t.Body[k] = (byte)v; t.Body[k + 1] = (byte)(v >> 8);
                }
                for (int y = 0; y < BarH; y++) for (int x = 0; x < BarW; x++) Put(BarX + x, BarY + y, bar[y * BarW + x]);
                for (int y = 0; y < 4; y++) for (int x = 0; x < 4; x++) Put(WhiteX + x, WhiteY + y, unchecked((int)0xFFFFFFFF));
                // ad_icon_all.ynr with two records more, moved to the end of the body (no pointers in it)
                var grown = new byte[ynr.Length + 32];
                ynr.CopyTo(grown, 0); recBar.CopyTo(grown, ynr.Length); recWhite.CopyTo(grown, ynr.Length + 16);
                BitConverter.GetBytes(BitConverter.ToUInt32(grown, 4) + 32).CopyTo(grown, 4);       // NYR size (little-endian, after its 8 bytes)
                var oldFiles = m.Entries.Select(e => (e.Text, Slice(m.Body, e))).ToList();
                var body = new MemoryStream(); body.Write(m.Body, 0, m.Body.Length);
                while (body.Length % 0x20 != 0) body.WriteByte(0);
                ye.Nums[0] = (uint)body.Length; ye.Nums[1] = (uint)grown.Length;
                body.Write(grown, 0, grown.Length);
                while (body.Length % 0x20 != 0) body.WriteByte(0);
                m.Body = body.ToArray();
                if (Encoding.ASCII.GetString(ye.Sub, 0, 4) == "NYIF") { Be(ye.Sub, 16, (uint)grown.Length); Be(ye.Sub, 20, (uint)grown.Length + 0x20); }
                var ot = Write(t, null);
                var om = Write(m, new[] { (uint)Up(0x20 + 0x60 * t.Entries.Count, 0x800), (uint)t.Body.Length, 0u, (uint)t.Entries.Count });
                var all = new byte[om.Length + ot.Length]; om.CopyTo(all, 0); ot.CopyTo(all, om.Length);
                // read back: every file as before but ad_icon_all.ynr (= the old one + the two records), the pictures as before but the corner
                var back = Nbl.Read(all);
                foreach (var (name, bytes) in oldFiles)
                {
                    var e = back.Files.FirstOrDefault(x => x.Name == name) ?? throw new Exception("read back: " + name + " missing");
                    var got = new byte[e.Size]; Array.Copy(back.Body, e.Pos, got, 0, e.Size);
                    if (!got.SequenceEqual(name == "ad_icon_all.ynr" ? grown : bytes)) throw new Exception("read back: " + name + " differs");
                }
                var tb = Nbl.Read(all, om.Length, 0, false);
                if (!tb.Files.Select(x => x.Name).SequenceEqual(t.Entries.Select(x => x.Text)) || tb.Body.Length != oldTex.Length) throw new Exception("read back: the picture list differs");
                var changed = new HashSet<int>();
                for (int y = 0; y < BarH; y++) for (int x = 0; x < BarW; x++) { int k = pix + Morton(BarX + x, BarY + y) * 2; changed.Add(k); changed.Add(k + 1); }
                for (int y = 0; y < 4; y++) for (int x = 0; x < 4; x++) { int k = pix + Morton(WhiteX + x, WhiteY + y) * 2; changed.Add(k); changed.Add(k + 1); }
                for (int i = 0; i < oldTex.Length; i++)
                    if (tb.Body[i] != (changed.Contains(i) ? t.Body[i] : oldTex[i])) throw new Exception("read back: picture byte " + i + " differs");
                said = "PSPI's PP bar at " + BarX + "," + BarY + " (" + BarW + "x" + BarH + "), records 371/372 (" + d.Length + " -> " + all.Length + " bytes)";
                return all;
            }
        }
    }
}
