using System;
using System.Collections.Generic;
using System.Linq;
using PsuServer.Generated;
using PsuServer.Net;

namespace PsuServer.Data
{
    /// <summary>The tail of 0A0A: what a character carries, and the numbers that let them use it. Fields are little-endian on the wire, as the swap at 82212840 shows.</summary>
    public static class BagFile
    {
        const int ItemsAt = 0x144, ItemSize = 0x24, ItemIdAt = 4, ItemCodeAt = 8, ItemCountAt = 0xC;
        /// <summary>Where a bag's item rows start in Data, how many and how long (0A04 carries the same rows).</summary>
        public const int BagItemsAt = ItemsAt, BagRows = 60, BagRowBytes = ItemSize;
        const int DetailsAt = 0x9B4, DetailSize = 0x48, DetailNameBytes = 0x2E, DetailTypeAt = 0x2F;
        const int RaceAt = 0x40, SexAt = 0x41, MaxStack = 99;
        public const int JobAt = 0x42;
        const int HpNowAt = 0x20, HpMaxAt = 0x24, StatsAt = 0x10, TableLevelAt = 0xC, TableWholeLevelAt = 0xE, TableLevelTop = 200;
        const int LevelAt = 0xA4, ExpAt = 0xB0, MesetaAt = 0xB8;      // in the character block
        public const int ProgressAt = LevelAt;
        const int NextExpAt = -0x1C, LevelExpAt = -0x18, BaseHpAt = -0x14, BaseStatsAt = -0x10;     // the same numbers again before the table: 823D8968 and the status screen read these
        const int TailAt = 0xC, SlotItemAt = 4, DetailDataAt = 0x30;
        const uint VariantMask = 0xFFFFFF00;
        const int CommonValueAt = 0x239A;        // 82213168 sets the item master's +0x140 from this; left 0 it wipes the 1000 from itemCommonParam.ynr +4
        const ushort CommonValue = 1000;
        const int RanksAt = 0x22CC, WeaponFamilies = 0x19;      // what each class may wield, 82213168
        const int ArtCountAt = 1, ArtsAt = 0x24, ArtSize = 8, ArtCodeAt = 4, ArtRowsAt = 0x1A94, ArtRowSize = 0x30;  // what a player owns, 82213168
        public const int ArtEntryBytes = ArtSize + ArtRowSize;     // one art in 0A0B: the list entry, then its row
        const int MaxArts = 36, LevelsATier = 10, ArtHeadBytes = 0xC, ArtHeadPpAt = 4, RowExpAt = 4, RowHeadAt = 8, RowPairsAt = 0x14;
        const uint ArtCodeMask = 0xFFFFFF00;
        const int SkillDisk = DiskItem, BulletDisk = 5, TechnicDisk = 6;     // a disk's type byte: what it teaches (technics: no class here casts, so none yet)
        const int TechKind = 3, TechButtons = 4, TechKinds = 10, TechPairsBytes = 0x1C, TechPpAt = 0x1A, TechTakenElsewhere = 0x40, TechTakenHereKind = 5;     // 823D9638, 823DA838, 823E1310
        const int WeaponArtAt = 0xC, FamilyShift = 16;      // a weapon's tail: family, kind, level of the art set on it (item +0x1C, 821E2520)
        const int BulletsAt = 0x2154, BulletSize = 0x1C, FirstGunFamily = 14, GunFamilies = 10;   // a gun's plain shot: blank, the bullet has no speed (821CCF50)
        const int PaletteMarkAt = 1, ItemPaletteAt = 0xC, PaletteRows = 6, PaletteListBytes = PaletteRows * 4;  // 8222CC38, 823DD158
        const int PpNowAt = 0, PpFullAt = 2, ShotKindAt = 0xA, MeleeKind = 0, GunKind = 1, HandGunKind = 2;   // a weapon's tail
        const int PlainAttack = 2, ArtAttack = 3, LeftHand = 2, ArtStepShift = 4, FirstArtStep = 2, ArtPpAt = 0xC, ShotPpAt = 8;     // 823D9638, 823DA698, 823DA768
        const uint ArtHit = 0x20000000;     // a hit by an art names the weapon with this bit set
        const int HandAt = 0xB, BothHands = 0;   // a weapon's tail: 0 both hands, 1 right, 2 left (item +0x1B, 823D8A38)
        public const int WeaponType = 1, LineType = 2, ConsumableType = 3, UnitType = 8, DiskItem = 4;
        public const int WeaponItem = WeaponType;
        public const int MaxItems = 60, ItemBytes = 0x20, MesetaCategory = 0x12;
        public const long MaxMeseta = 99999999;
        const int ClassLevelsAt = 0xD4, ClassLevelSize = 4, ClassPointsAt = 2;   // in the character block: each class {level, u16 points}

        /// <summary>A class's progress: its level, its total mission points, and the points that reach the next level (0 at the top).</summary>
        public sealed class ClassProgress { public int Job, Level, Points, Next; public Numbers Numbers; }

        public static int JobOf(Character c) { return ClassOf(c).Job; }

        /// <summary>The type byte of a character's block as it is, whatever rows its race and type have (added 2026-12-26).</summary>
        public static int JobIn(Character c) { var b = System.Convert.FromBase64String(c.Block); return b.Length > JobAt ? b[JobAt] : 0; }

        public static int ClassPointsOf(Character c, int job) { return job < c.ClassPoints.Count ? c.ClassPoints[job] : 0; }

        /// <summary>The class_levels row a class has reached with its points.</summary>
        public static Zones.ClassLevel ClassLevelOf(Character c, int job)
        {
            int points = ClassPointsOf(c, job);
            return Zones.ClassLevels.Where(r => r.Job == job && r.Points <= points).OrderBy(r => r.Level).LastOrDefault()
                ?? Zones.ClassLevels.FirstOrDefault(r => r.Job == job);
        }

        public static ClassProgress ProgressOf(Character c)
        {
            int job = JobOf(c);
            var row = ClassLevelOf(c, job);
            var next = Zones.ClassLevels.FirstOrDefault(r => r.Job == job && r.Level == (row?.Level ?? 1) + 1);
            return new ClassProgress { Job = job, Level = row?.Level ?? 1, Points = ClassPointsOf(c, job), Next = next?.Points ?? 0, Numbers = NumbersOf(c) };
        }

        /// <summary>Mission points for the character's current class. Returns true when its class level rose.</summary>
        public static bool GiveClassPoints(Character c, int points)
        {
            int job = JobOf(c);
            while (c.ClassPoints.Count <= job) c.ClassPoints.Add(0);
            int before = ClassLevelOf(c, job)?.Level ?? 1;
            c.ClassPoints[job] = Math.Min(c.ClassPoints[job] + points, ushort.MaxValue);     // the block holds a u16
            return (ClassLevelOf(c, job)?.Level ?? 1) > before;
        }

        /// <summary>The level 1 row for this character's race, sex and class, a Human male Hunter's if it has none.</summary>
        public static Zones.ClassRow ClassOf(Character c)
        {
            var block = System.Convert.FromBase64String(c.Block);
            return Zones.Classes.FirstOrDefault(r => r.Race == block[RaceAt] && r.Sex == block[SexAt] && r.Job == block[JobAt]) ?? Zones.Classes[0];
        }

        public static void WriteStats(byte[] block, int table, Character c)
        {
            var row = NumbersOf(c);
            // the byte stays at most 200, as the game's own 823A9C20 keeps it; the whole level is beside it, 16 bits, big-endian: the game's byte
            // swap of the table (82170A90) leaves +0xC to +0xF as they come (added 2026-12-26, tools/level_patch.py)
            block[table + TableLevelAt] = (byte)Math.Min(ShownLevel(c), TableLevelTop);
            W.U16Be(block, table + TableWholeLevelAt, (ushort)ShownLevel(c));
            W.U32(block, table + HpNowAt, (uint)row.Hp);
            W.U32(block, table + HpMaxAt, (uint)row.Hp);
            W.U32(block, table + BaseHpAt, (uint)row.Hp);
            W.U32(block, table + LevelExpAt, (uint)row.LevelExp);
            W.U32(block, table + NextExpAt, (uint)row.NextExp);
            for (int i = 0; i < row.Stats.Length; i++)
            {
                W.U16(block, table + StatsAt + i * 2, (ushort)row.Stats[i]);
                W.U16(block, table + BaseStatsAt + i * 2, (ushort)row.Stats[i]);
            }
        }

        public static int LevelLimitNow { get { return Zones.Levels[0].Length; } }

        /// <summary>
        /// The level the game is shown and plays at (added 2026-12-22): the saved level, at most the top of the level table in use (Zones.LevelCap;
        /// sheets/levels.json level_rules). A character saved past it (an AOTI level under the beta's set) keeps its level and XP saved and gets
        /// them back under a higher cap; the game never sees a level its PlyLevelParamData.ynr has no row for (rows past 100 are zero in the beta's).
        /// </summary>
        public static int ShownLevel(Character c) { return Math.Max(1, Math.Min(c.Level, Zones.Levels[0].Length)); }

        /// <summary>The XP the game is shown (added 2026-12-22): the saved XP, at most the top level's (as ShownLevel).</summary>
        public static long ShownExp(Character c) { var top = Zones.Levels[0]; return Math.Min(c.Exp, (long)top[top.Length - 1][0]); }

        public sealed class Numbers { public int Hp, LevelExp, NextExp; public int[] Stats; }

        /// <summary>HP and stats at a character's level: level row x class rate x race rate / 10000 (823DE670).</summary>
        public static Numbers NumbersOf(Character c) { return NumbersOf(c, ClassOf(c)); }

        /// <summary>The numbers this character would have as another type (the type change window's comparison), or null when that type has no class_stats row for its race and sex.</summary>
        public static Numbers NumbersAs(Character c, int job)
        {
            var block = System.Convert.FromBase64String(c.Block);
            var row = Zones.Classes.FirstOrDefault(r => r.Race == block[RaceAt] && r.Sex == block[SexAt] && r.Job == job);
            return row == null ? null : NumbersOf(c, row);
        }

        static Numbers NumbersOf(Character c, Zones.ClassRow row)
        {
            const int HpAt = 1, FirstStatAt = 2, RateScale = 10000;
            var levels = Zones.Levels[row.Race * 2 + row.Sex];
            var level = levels[Math.Max(1, Math.Min(c.Level, levels.Length)) - 1];      // ShownLevel (added 2026-12-22)
            var classLevel = ClassLevelOf(c, row.Job);         // the class level's rates take the place of class level 1's
            int hpRate = classLevel?.HpRate ?? row.HpRate, raceRate = classLevel?.RaceRates[row.Race] ?? row.RaceRate;
            var statRates = classLevel?.StatRates ?? row.StatRates;
            return new Numbers { Hp = level[HpAt] * hpRate * raceRate / RateScale, LevelExp = level[0], NextExp = levels[Math.Min(c.Level, levels.Length - 1)][0],
                Stats = statRates.Select((rate, i) => level[FirstStatAt + i] * rate * raceRate / RateScale).ToArray() };
        }

        /// <summary>The character block as the game should see it: its level, XP and meseta are the server's.</summary>
        public static byte[] CharBlock(Character c)
        {
            var b = System.Convert.FromBase64String(c.Block);
            W.U16(b, LevelAt, (ushort)ShownLevel(c));      // added 2026-12-22: past the cap in use, the cap (the saved numbers stay)
            W.U32(b, ExpAt, (uint)ShownExp(c));
            W.U32(b, MesetaAt, (uint)c.Meseta);
            for (int job = 0; job < c.ClassPoints.Count && ClassLevelsAt + (job + 1) * ClassLevelSize <= b.Length; job++)
            {
                W.U16(b, ClassLevelsAt + job * ClassLevelSize, (ushort)(ClassLevelOf(c, job)?.Level ?? 1));
                W.U16(b, ClassLevelsAt + job * ClassLevelSize + ClassPointsAt, (ushort)c.ClassPoints[job]);
            }
            return b;
        }

        /// <summary>Adds XP, and returns true when it reached a new level.</summary>
        public static bool GiveExp(Character c, int exp)
        {
            var row = ClassOf(c);
            var levels = Zones.Levels[row.Race * 2 + row.Sex];
            if (c.Exp < levels[levels.Length - 1][0])      // added 2026-12-22: XP saved past the top (a higher cap's) is kept, never cut down
                c.Exp = Math.Min(c.Exp + exp, levels[levels.Length - 1][0]);
            int before = c.Level;
            while (c.Level < levels.Length && c.Exp >= levels[c.Level][0]) c.Level++;
            return c.Level > before;
        }

        /// <summary>
        /// Item ids are small, as the game's own: it names a weapon in its hits (0E00 +0x14) only when the weapon's id is small, like the
        /// starter items' 0x1000-0x1005. Shop, loot and reward weapons had the server's run ids (0x4xxxxxxx-0x6xxxxxxx) and every hit with them
        /// came as FFFFFFFF, so their arts never gained experience (2026-11-11 log: MATTHEW's ten arts all at 0) and the 0x20000000 bit, the
        /// game's mark of an art hit, was set in some ids. A character's own ids run 0x1000-0x1FFF; ids only have to differ within one bag
        /// (Twinkie's and Kuro-Yukkl's Twin Handguns were both 0x1004 in one party and both hit). Dropped items have 0x2000-0x7FFF (Lobby).
        /// </summary>
        public const long FirstItemId = 0x1000, LastItemId = 0x1FFF;

        /// <summary>
        /// The ids every other character online holds (set by the game server). Ids have to differ between players who meet, not only within one bag:
        /// 2026-11-28 22:21:20 Yukki's Line Shield 0x1002 was put on in EMMY's game (relayed 0105 action 1) and EMMY's own Line Shield, also 0x1002
        /// (both starter items), came apart in her game 0.2 s later (palette recorder: state 0, then changing junk); TIC's 0x1002 did the same on
        /// 2026-11-25 and 2026-11-27 (0.6.218). The game finds a player's item by its id alone.
        /// </summary>
        public static Func<Character, HashSet<long>> TakenElsewhere = c => new HashSet<long>();

        /// <summary>How many places of the game's bag a lent tool takes (0 or 1; Lobby.LentPlaces, set by the game server). The tool is never one of the character's items. Added 2026-12-25.</summary>
        public static Func<Character, int> Lent = c => 0;

        /// <summary>The next id no item in this character's bag has, nor any other character online.</summary>
        public static long NewId(Character c)
        {
            long id = c.NextItem < FirstItemId || c.NextItem > LastItemId ? FirstItemId : c.NextItem;
            var taken = TakenElsewhere(c);
            for (int tries = 0; tries <= LastItemId - FirstItemId && (c.Items.Any(i => i.Id == id) || taken.Contains(id)); tries++)
                id = id >= LastItemId ? FirstItemId : id + 1;
            c.NextItem = id >= LastItemId ? FirstItemId : id + 1;
            return id;
        }

        /// <summary>
        /// At character select: every item whose id another character online already holds gets a new one, and the palette follows it (its right and
        /// left lists name weapons by id). Returns what moved, as 'name old -> new'.
        /// </summary>
        public static List<string> Untangle(Character c)
        {
            var moved = new List<string>();
            var taken = TakenElsewhere(c);
            foreach (var item in c.Items.Where(i => taken.Contains(i.Id)).ToList())
            {
                long old = item.Id;
                item.Id = NewId(c);
                RenumberPalette(c, old, item.Id);
                moved.Add(item.Name + " " + old.ToString("X") + " -> " + item.Id.ToString("X"));
            }
            return moved;
        }

        static void RenumberPalette(Character c, long old, long now)
        {
            if (c.Palette.Length == 0) return;
            var palette = System.Convert.FromBase64String(c.Palette);
            for (int list = 0; list < 2; list++)
                for (int row = 0; row < PaletteRows; row++)
                {
                    int at = list * PaletteListBytes + row * 4;
                    if (at + 4 <= palette.Length && R.U32(palette, at) == (uint)old) W.U32(palette, at, (uint)now);
                }
            c.Palette = System.Convert.ToBase64String(palette);
        }

        static void FillIfNew(Character c)
        {
            FillArts(c);
            if (c.Items.Count > 0) return;
            int variant = ClassOf(c).Variant;
            foreach (var item in Zones.Starter)
                c.Items.Add(new BagItem { Id = NewId(c), Code = item.Type <= LineType ? item.Code | (uint)variant : item.Code, Count = item.Count, Type = item.Type, Name = item.Name });
        }

        /// <summary>
        /// The Type Counter: a new character becomes the class (block +0x42), its starter pack's weapons give way to the class's items (with the race's
        /// variant byte where the item has one) and it learns the class's arts. Returns what went in the bag.
        /// </summary>
        public static List<string> PickClass(Character c, Zones.ClassPick pick)
        {
            var block = System.Convert.FromBase64String(c.Block);
            block[JobAt] = (byte)pick.Job;
            c.Block = System.Convert.ToBase64String(block);
            FillIfNew(c);
            var packWeapons = new HashSet<uint>(Zones.Starter.Where(i => i.Type == WeaponType).Select(i => i.Code & VariantMask));
            int first = c.Items.FindIndex(i => i.Type == WeaponType && packWeapons.Contains((uint)i.Code & VariantMask));
            c.Items.RemoveAll(i => i.Type == WeaponType && packWeapons.Contains((uint)i.Code & VariantMask));
            int variant = ClassOf(c).Variant;
            var given = new List<string>();
            for (int i = 0; i < pick.Items.Length; i++)
            {
                uint code = pick.Items[i];
                if (code >> 24 <= LineType && DetailOf(code | (uint)variant) != null) code |= (uint)variant;
                if (!Add(c, (uint)NewId(c), code, pick.ItemNames[i], pick.Counts[i], out var into)) continue;
                if (into.Type == WeaponType && !c.Items.Any(x => x.Equipped != 0 && x.Type == WeaponType && Replaces(into, x))) into.Equipped = 1;      // in hand, as the pack's weapons were
                if (into.Type == WeaponType && first >= 0 && c.Items[c.Items.Count - 1] == into)       // and where they were: first in the bag
                {
                    c.Items.RemoveAt(c.Items.Count - 1);
                    c.Items.Insert(first++, into);
                }
                given.Add(pick.ItemNames[i] + (pick.Counts[i] > 1 ? " x" + pick.Counts[i] : ""));
            }
            foreach (var code in pick.Arts)
            {
                var art = ArtOf(code);
                if (art == null || Known(c).Any(k => ArtOf(k.Code) == art)) continue;
                c.Arts.Add(new KnownArt { Code = art.Code, Name = art.Name, Level = 1 });
                given.Add(art.Name + " (learned)");
            }
            c.ClassPending = false;
            return given;
        }

        /// <summary>
        /// The type clerk (added 2026-11-22): an existing character becomes another type (block +0x42). Items, arts, level, and each type's
        /// type level (ClassPoints, by job) stay; the new type's numbers come from class_stats when the block is next written (CharBlock).
        /// Weapons in hand the new type can't wield (the item's class bits and weapon_ranks, as Describe's usableBy) are taken out of its
        /// hands and stay in the bag. Returns their names.
        /// </summary>
        public static List<BagItem> ChangeType(Character c, int job)
        {
            var block = System.Convert.FromBase64String(c.Block);
            block[JobAt] = (byte)job;
            c.Block = System.Convert.ToBase64String(block);
            c.TypeBefore = -1;                  // Clad 6's own type sets it again (NewClass.Become, added 2026-12-26)
            c.HeldBefore = null;
            c.ClassPending = false;             // creator 2026-11-22: 'it just changes your class it does not give items' (no starter fill here either)
            var off = c.Items.Where(i => i.Type == WeaponType && i.Equipped != 0 && !CanWield((uint)i.Code, job)).ToList();
            foreach (var w in off) w.Equipped = 0;
            return off;
        }

        /// <summary>
        /// What a character still lacks for a type (added 2026-12-22): class_picks needs, the other types' levels it must have first (AOTI's
        /// five new types: re-psupedia's requirements), as "Hunter Lv3 (you: 1)" parts (type levels); empty when every need is met.
        /// </summary>
        public static List<string> MissingNeeds(Character c, Zones.ClassPick pick)
        {
            var missing = new List<string>();
            for (int i = 0; pick.NeedJobs != null && i < pick.NeedJobs.Length; i++)
            {
                int job = pick.NeedJobs[i], have = ClassLevelOf(c, job)?.Level ?? 1;
                if (have < pick.NeedLevels[i])
                    missing.Add((job < JobNames.Length ? JobNames[job] : "job " + job) + " Lv" + pick.NeedLevels[i] + " (you: " + have + ")");      // short: a chat line holds 80
            }
            return missing;
        }

        /// <summary>
        /// One row of the type change window's table (0113, 0x30 bytes, little-endian as the game swaps it in 82217798): +0 1 = may be picked,
        /// +0x14 the type's numbers {u32 0, u16 HP, u16 0, 8 x u16 in the stat table's order}, +0x2C the type level, +0x2E its points.
        /// </summary>
        public static byte[] TypeWindowRow(Character c, int job, bool pickable)
        {
            const int Size = 0x30, PickableAt = 0, NumbersAt = 0x14, HpAt = NumbersAt + 4, StatsAt = NumbersAt + 8, LevelAt = 0x2C, PointsAt = 0x2E;
            var b = new byte[Size];
            var n = NumbersAs(c, job);
            if (n == null) return b;
            W.U32(b, PickableAt, pickable ? 1u : 0u);
            W.U16(b, HpAt, (ushort)Math.Min(n.Hp, ushort.MaxValue));
            for (int i = 0; i < n.Stats.Length && i < 8; i++) W.U16(b, StatsAt + i * 2, (ushort)Math.Min(n.Stats[i], ushort.MaxValue));
            W.U16(b, LevelAt, (ushort)(ClassLevelOf(c, job)?.Level ?? 1));
            W.U16(b, PointsAt, (ushort)ClassPointsOf(c, job));
            return b;
        }

        /// <summary>Whether a type may wield a weapon: its class bits (item detail +0xC) and the type's rank for the weapon's family (weapon_ranks).</summary>
        public static bool CanWield(uint code, int job)
        {
            if (DetailOf(code) == null) return !NewClass.NoWeapons(job);            // nothing known about it: left as the game decides; a type without weapons holds none (added 2026-12-26)
            var d = DetailData(code);
            int family = (int)(code >> 16 & 0xFF), rank = d[DRank];
            return family >= 1 && family <= WeaponFamilies && job < Zones.WeaponRanks.Length && (U16(d, DClasses) >> job & 1) != 0 && Zones.WeaponRanks[job][family - 1] >= Math.Max(rank, 1);
        }

        /// <summary>
        /// Weapons in hand the character's type may not wield under the class rules in use (weapon_ranks.json class_rules), added 2026-12-22 for
        /// the change to AOTI's rules. They are left in hand: the game checks a weapon only when it is put on (823E24E0 from 823D8968), not when
        /// the bag arrives (82213168), so the player keeps using it until it comes off, and then the game refuses it (Cannot equip: Type).
        /// </summary>
        public static List<BagItem> HeldButRefused(Character c)
        {
            int job = JobOf(c);
            return c.Items.Where(i => i.Type == WeaponType && i.Equipped != 0 && !CanWield((uint)i.Code, job)).ToList();
        }

        static readonly string[] RankLetters = { "-", "C", "B", "A", "S" };
        static readonly string[] FamilyNames = { "Sword", "Knuckles", "Spear", "Double Saber", "Axe", "Twin Sabers", "Twin Daggers", "Twin Claws", "Saber", "Dagger", "Claw", "Whip",
            "Slicer", "Rifle", "Shotgun", "Longbow", "Grenade Launcher", "Laser Cannon", "Twin Handguns", "Handgun", "Crossbow", "Card", "Machinegun", "Rod", "Wand" };

        /// <summary>
        /// dev/Class Rules.json (added 2026-12-22): each class's highest rank of each weapon type and its art level caps, under the rules in use
        /// (weapon_ranks.json class_rules) and under the other set, for the host to look up. A reference only, written at each start.
        /// </summary>
        public static void WriteClassRules(string devDir)
        {
            string Name(int job) => job < JobNames.Length ? JobNames[job] : Zones.ArtCaps.FirstOrDefault(r => r.Job == job)?.Class ?? "job " + job;
            string Letter(int r) => r < RankLetters.Length ? RankLetters[r] : r.ToString();
            Dictionary<string, object> Caps(Zones.ArtCap a) => a == null ? null : new Dictionary<string, object> {
                { "skill", a.SkillCap }, { "bullet", a.BulletCap }, { "attackTechnic", a.TechnicCap }, { "supportTechnic", a.SupportCap } };
            Dictionary<string, object> Weapons(int[][] t, int job) => job >= t.Length ? new Dictionary<string, object>()
                : Enumerable.Range(0, WeaponFamilies).Where(f => t[job][f] > 0).ToDictionary(f => FamilyNames[f], f => (object)Letter(t[job][f]));
            bool aoti = Zones.ClassRules == "aoti";
            var other = aoti ? Zones.BetaWeaponRanks : Zones.AotiWeaponRanks;
            var otherCaps = aoti ? Zones.BetaArtCaps : Zones.AotiArtCaps;
            var rows = new List<object>();
            for (int job = 0; job < Math.Max(Zones.WeaponRanks.Length, other.Length); job++)
                rows.Add(new Dictionary<string, object> {
                    { "job", job }, { "class", Name(job) }, { "weapons", Weapons(Zones.WeaponRanks, job) }, { "artCaps", Caps(Zones.ArtCaps.FirstOrDefault(r => r.Job == job)) },
                    { aoti ? "betaWeapons" : "aotiWeapons", Weapons(other, job) }, { aoti ? "betaArtCaps" : "aotiArtCaps", Caps(otherCaps.FirstOrDefault(r => r.Job == job)) } });
            var js = new System.Web.Script.Serialization.JavaScriptSerializer();
            string how = "weapons: the highest rank (C, B, A, S) of each weapon type the class may hold, as the server sends it in 0A0A and checks it (with each item's own class bits). "
                + "artCaps: the highest level an art works at (0 = none; past an art's own last level it works at that level). Set in sheets/weapon_ranks.json class_rules (aoti or beta), then gen.";
            string text = "{\n  \"classRules\": " + js.Serialize(Zones.ClassRules) + ",\n  \"howItWorks\": " + js.Serialize(how) + ",\n  \"classes\": [\n"
                + string.Join(",\n", rows.Select(r => "    " + js.Serialize(r))) + "\n  ]\n}\n";
            System.IO.Directory.CreateDirectory(devDir);
            System.IO.File.WriteAllText(System.IO.Path.Combine(devDir, "Class Rules.json"), text);
        }

        static readonly HashSet<uint> sold = new HashSet<uint>(Shops.Items.Select(i => i.Code & VariantMask));

        /// <summary>Items a shop sells may be held too, including ones a host added to the database.</summary>
        public static void Sells(IEnumerable<Shops.Item> items)
        {
            lock (sold) foreach (var i in items) sold.Add(i.Code & VariantMask);
        }

        /// <summary>Items a class starts with may be held too, including ones a host put in the database.</summary>
        public static void Starts(IEnumerable<uint> items)
        {
            lock (sold) foreach (var code in items) sold.Add(code & VariantMask);
        }

        /// <summary>Everything a character may hold has to come from the starter gear, a loot table, a reward or a shop. Returns what it took away.</summary>
        public static List<string> Check(Character c)
        {
            FillIfNew(c);
            var seen = new HashSet<long>();
            foreach (var i in c.Items)
            {
                if (i.Id == 0 || !seen.Add(i.Id)) i.Id = NewId(c);
                if (i.Code >> 24 == ConsumableType) i.Type = ConsumableType;
            }
            Merge(c);
            var legal = new HashSet<uint>(Zones.Starter.Select(i => i.Code & VariantMask).Concat(Zones.ClassPicks.SelectMany(p => p.Items).Select(i => i & VariantMask))
                .Concat(Loot.Rows(Loot.EnemySheet).Concat(Loot.Rows(Loot.BoxSheet)).Select(d => d.Code & VariantMask))
                .Concat(Loot.RewardRows().Select(r => r.Code & VariantMask)));
            lock (sold) legal.UnionWith(sold);
            lock (imported) legal.UnionWith(imported.Keys.Select(k => k & VariantMask));      // the Item Manager's imported weapons (dev/Imported Items.json)
            legal.UnionWith(Generated.Shops.Catalog.Select(i => i.Code & VariantMask));      // every item of the game's own lists: a mission made with the Mission Importer drops any of them (2026-11-17 09:44: EMMY's 13 [B] Ore C. from Fight For Food were taken away)
            if (Generated.Systems.FixedOn) legal.Add(Generated.Systems.FixedItem & VariantMask);      // the goggles everyone holds (added 2026-12-23)
            legal.Add(InfinityDiscRows.Item & VariantMask);      // a Mission Disc stays while the discs are switched off (added 2026-12-25)
            var bad = c.Items.Where(i => !legal.Contains((uint)i.Code & VariantMask) || i.Count < 1 || i.Count > MaxStack).ToList();
            foreach (var i in bad) c.Items.Remove(i);
            if (c.Items.Count > MaxItems) c.Items.RemoveRange(MaxItems, c.Items.Count - MaxItems);
            return bad.Select(i => i.Name + " x" + i.Count).ToList();
        }

        /// <summary>
        /// Stacks of one item are joined at login, up to its stack limit, the earliest slot first: bags filled before stacking (0.6.43) held a slot
        /// for every Gamotite picked up. Worn items are left alone. A material keeps what doesn't fit in the next stack; an item that never starts
        /// a second stack (every medicine) keeps one stack at its limit and loses the rest, as two stacks of one medicine bug the bag.
        /// </summary>
        public static int Merge(Character c)
        {
            int before = c.Items.Count;
            foreach (var group in c.Items.Where(i => i.Equipped == 0 && i.Count > 0 && StackMax((uint)i.Code) > 1).GroupBy(i => i.Code).ToList())
            {
                int limit = StackMax((uint)group.Key);
                var stacks = group.ToList();
                if (!NewStack((uint)group.Key))
                {
                    stacks[0].Count = Math.Min(limit, stacks.Sum(i => i.Count));
                    foreach (var extra in stacks.Skip(1)) c.Items.Remove(extra);
                    continue;
                }
                for (int to = 0, from = 1; from < stacks.Count; from++)
                {
                    while (to < from && stacks[from].Count > 0)
                    {
                        int room = limit - stacks[to].Count;
                        if (room <= 0) { to++; continue; }
                        int moved = Math.Min(room, stacks[from].Count);
                        stacks[to].Count += moved;
                        stacks[from].Count -= moved;
                    }
                }
                c.Items.RemoveAll(i => i.Count == 0 && stacks.Contains(i));
            }
            return before - c.Items.Count;
        }

        public static byte[] Data(Character c)
        {
            FillIfNew(c);
            FillPalette(c);                                  // every bag carries a palette with the bag's weapons on it (creator 2026-11-19)
            c.LevelNews.AddRange(CatchUpLevels(c));         // the bag carries arts and the weapons' art levels together (GainArtExp)
            var b = new byte[Bag.DataSize];
            b[0] = (byte)c.Items.Count;
            W.U16(b, CommonValueAt, CommonValue);
            for (int job = 0; job < Zones.WeaponRanks.Length; job++)
                for (int weapon = 0; weapon < WeaponFamilies; weapon++)
                    b[RanksAt + job / 2 * WeaponFamilies + weapon] |= (byte)(Zones.WeaponRanks[job][weapon] << (job % 2 * 4));
            var arts = Known(c);
            b[ArtCountAt] = (byte)arts.Count;
            for (int i = 0; i < arts.Count; i++)
            {
                var entry = ArtEntry(c, arts[i]);
                W.Bytes(b, ArtsAt + i * ArtSize, entry, ArtSize);
                W.Bytes(b, ArtRowsAt + i * ArtRowSize, entry.Skip(ArtSize).ToArray(), ArtRowSize);
            }
            foreach (var shot in Zones.Bullets)
                W.Bytes(b, BulletsAt + (shot.Family - FirstGunFamily) * BulletSize, Hex(shot.Row, BulletSize), BulletSize);
            var palette = c.Palette.Length > 0 ? System.Convert.FromBase64String(c.Palette) : new byte[PaletteListBytes * 3];
            for (int row = 0; row < PaletteRows; row++)
            {
                var code = palette.Skip(PaletteListBytes * 2 + row * 4).Take(4).Aggregate(0u, (v, x) => v << 8 | x);
                if (c.Items.Any(i => (uint)i.Code == code)) W.U32Be(b, ItemPaletteAt + row * 4, code);
            }
            for (int i = 0; i < c.Items.Count; i++)
            {
                var item = c.Items[i];
                int at = ItemsAt + i * ItemSize, detail = DetailsAt + i * DetailSize;
                b[at] = (byte)item.Equipped;
                b[at + PaletteMarkAt] = PaletteMark(palette, (uint)item.Id);
                W.U32(b, at + ItemIdAt, (uint)item.Id);
                W.U32Be(b, at + ItemCodeAt, (uint)item.Code);       // the game keeps these four bytes as they are (822057E0)
                W.U32(b, at + ItemCountAt, (uint)item.Count);
                W.Utf16(b, detail, item.Name, DetailNameBytes);
                b[detail + DetailTypeAt] = (byte)item.Type;
                W.Bytes(b, detail + DetailDataAt, DetailData((uint)item.Code), DetailBytes);
                if (item.GrindLimit > 0 && item.Code >> 24 == WeaponType) b[detail + DetailDataAt + DMaxGrind] = (byte)MaxGrind(item);     // a critical success's limit (823E2DD8 reads it here)
                if (item.Element > 0) { b[detail + DetailDataAt + DElementAt] = (byte)item.Element; b[detail + DetailDataAt + DElementPercentAt] = (byte)Math.Min(MaxElementPercent, item.ElementPercent); }      // its own (synthesis)
                if (item.CritElement > 0 && b[detail + DetailDataAt + DElementAt] != 0) b[detail + DetailDataAt + DElementPercentAt] = (byte)Math.Min(MaxElementPercent, b[detail + DetailDataAt + DElementPercentAt] + item.CritElement);
                W.Bytes(b, at + SlotItemAt + TailAt, Tail((uint)item.Code, item.PpUsed, c, item), TailBytes);
            }
            return b;
        }

        /// <summary>
        /// An item that just came out of the mag or a shop stays off the palette (added 2026-11-27: 'weapons, armor and medicine should not be auto
        /// equiped'; sheets/bag_palette.json): its id leaves the saved weapon rows (0xFFFFFFFF, an empty row), and when it is the bag's only one of its
        /// kind its code leaves the saved medicine rows, so the next bag doesn't put it on the palette (the game patch keeps it off until then).
        /// The item is never worn either. Returns true when the saved palette changed.
        /// </summary>
        public static bool KeepOffPalette(Character c, BagItem item)
        {
            item.Equipped = 0;
            item.OffPalette = 1;      // FillPalette passes it over until the player puts it on (ClearOffPalette)
            if (c.Palette.Length == 0) return false;
            var palette = System.Convert.FromBase64String(c.Palette);
            if (palette.Length < PaletteListBytes * 3) return false;
            bool changed = false;
            for (int row = 0; row < PaletteRows; row++)
            {
                for (int list = 0; list < 2; list++)
                    if (R.U32(palette, list * PaletteListBytes + row * 4) == (uint)item.Id) { W.U32(palette, list * PaletteListBytes + row * 4, 0xFFFFFFFF); changed = true; }
                int at = PaletteListBytes * 2 + row * 4;
                uint code = (uint)(palette[at] << 24 | palette[at + 1] << 16 | palette[at + 2] << 8 | palette[at + 3]);
                if (code != 0 && code == (uint)item.Code && !c.Items.Any(i => i != item && i.Code == item.Code)) { W.U32(palette, at, 0); changed = true; }
            }
            if (changed) c.Palette = System.Convert.ToBase64String(palette);
            return changed;
        }

        /// <summary>One bit per palette row this item sits on.</summary>
        static byte PaletteMark(byte[] palette, uint id)
        {
            int mark = 0;
            for (int row = 0; row < PaletteRows; row++)
                if (R.U32(palette, row * 4) == id || R.U32(palette, PaletteListBytes + row * 4) == id) mark |= 1 << row;
            return (byte)mark;
        }

        /// <summary>
        /// 0105 action 4 (822373A8: the item's vtable +0x128 with +0x37): the game moved a weapon on the palette, and +0x37 is the rows it now
        /// sits on, one bit a row (as the bag's palette mark). Taken off every row (0) it leaves the saved palette, which the next bag sends
        /// back; until 0.6.128 the server ignored it, so the next area put it back (added 2026-11-13: the Repeater, after taking it off).
        /// A weapon goes in its hand's list (left-hand guns the left). Returns the rows it is on now, or null for anything but a weapon.
        /// </summary>
        public static string SetPaletteRows(Character c, BagItem item, int mark)
        {
            if (item.Type != WeaponType) return null;
            byte[] palette;
            if (c.Palette.Length > 0) palette = System.Convert.FromBase64String(c.Palette);
            else
            {
                palette = new byte[PaletteListBytes * 3];
                for (int i = 0; i < PaletteListBytes * 2; i++) palette[i] = 0xFF;
            }
            uint id = (uint)item.Id;
            int list = Hand((uint)item.Code) == LeftHand ? 1 : 0;
            var rows = new List<int>();
            for (int row = 0; row < PaletteRows; row++)
            {
                bool on = (mark >> row & 1) != 0;
                for (int l = 0; l < 2; l++)
                    if (R.U32(palette, l * PaletteListBytes + row * 4) == id && (!on || l != list)) W.U32(palette, l * PaletteListBytes + row * 4, 0xFFFFFFFF);
                if (!on) continue;
                W.U32(palette, list * PaletteListBytes + row * 4, id);
                rows.Add(row + 1);
            }
            c.Palette = System.Convert.ToBase64String(palette);
            if (rows.Count > 0) item.OffPalette = 0;      // the player put it on: FillPalette may keep it there
            return rows.Count == 0 ? "on no row" : "on row " + string.Join(", ", rows) + (list == 1 ? " (left hand)" : "");
        }

        public static void SetPalette(Character c, byte[] right, byte[] left, byte[] items)
        {
            c.Palette = System.Convert.ToBase64String(right.Concat(left).Concat(items).ToArray());
            ClearOffPalette(c);
            PutFixed(c);      // a palette saved without the goggles gets them back (added 2026-12-23)
        }

        /// <summary>An item the player put on the palette themselves is theirs to keep there: its OffPalette mark goes (KeepOffPalette).</summary>
        public static void ClearOffPalette(Character c)
        {
            if (c.Palette.Length == 0) return;
            var palette = System.Convert.FromBase64String(c.Palette);
            if (palette.Length < PaletteListBytes * 3) return;
            foreach (var item in c.Items.Where(i => i.OffPalette != 0))
                for (int row = 0; row < PaletteRows; row++)
                {
                    bool weapon = R.U32(palette, row * 4) == (uint)item.Id || R.U32(palette, PaletteListBytes + row * 4) == (uint)item.Id;
                    bool healer = item.Type != WeaponType && R.U32Be(palette, PaletteListBytes * 2 + row * 4) == (uint)item.Code;
                    if (weapon || healer) { item.OffPalette = 0; break; }
                }
        }

        /// <summary>
        /// The weapons in hand after a palette change: the game, in a room or lobby, takes off a weapon that left the palette (0105 action 2)
        /// but never puts on the one that took its place, so the next 0A0A said "nothing in hand" and the game started the mission empty-handed
        /// (TTT, 2026-11-10 18:28: Saber on row 0, Rayharod off, no hit in two blocks). The row in hand stays; with none, the first filled row.
        /// Returns the row now held, or -1 when the palette has no weapon of this bag.
        /// </summary>
        public static int HoldPaletteRow(Character c)
        {
            if (c.Palette.Length == 0) return -1;
            var palette = System.Convert.FromBase64String(c.Palette);
            var weapons = c.Items.Where(i => i.Type == WeaponType).ToList();
            uint Id(int list, int row) => R.U32(palette, list * PaletteListBytes + row * 4);
            bool Mine(uint id) => weapons.Any(w => (uint)w.Id == id);
            bool Worn(uint id) => weapons.Any(w => (uint)w.Id == id && w.Equipped != 0);
            int held = -1;
            for (int row = 0; row < PaletteRows && held < 0; row++)
                if (Worn(Id(0, row)) || Worn(Id(1, row))) held = row;
            if (!Generated.Systems.PwServerHolds || NewClass.NoWeapons(JobOf(c))) return held;      // what is in hand is the player's choice (palette_watch.json server-holds, creator 2026-11-27)
            for (int row = 0; row < PaletteRows && held < 0; row++)
                if (Mine(Id(0, row)) || Mine(Id(1, row))) held = row;
            if (held < 0) return -1;
            uint right = Id(0, held), left = Id(1, held);
            foreach (var w in weapons) w.Equipped = (uint)w.Id == right || (uint)w.Id == left ? 1 : 0;
            return held;
        }

        /// <summary>
        /// Every player's palette, every time a bag goes to the game (added 2026-11-19: 'This fix needs to always be appied ... for other players too
        /// ... there palettes are supposed to work and weapon swapping works as well'). Rows the player filled stay as they are. A palette with no weapon
        /// of this bag on it (every new character, 2026-11-19 TIC) gets the weapons in hand on row 1; then each empty row (no weapon of this bag in
        /// either hand) gets a weapon not yet on the palette, one a row in bag order, one of each kind (a left-hand one in that row's left list), so a
        /// swap goes from weapon to weapon instead of onto an empty row, where the game takes the weapon off. An empty healer list gets the bag's
        /// healers (sheets/palette_watch.json starter-healers, in bag order). Weapons that left the bag leave the palette. Returns what was put on, or null.
        /// </summary>
        public static string FillPalette(Character c)
        {
            bool given = GiveFixed(c);
            string put = FillRows(c);
            bool row = PutFixed(c);
            return !given && !row ? put : (put == null ? "" : put + "; ") + Generated.Systems.FixedName + (given ? " put in the bag and" : "") + " on palette row " + Generated.Systems.FixedRow;
        }

        /// <summary>The goggles (sheets/bag_palette.json fixed_ rows, added 2026-12-23): never sold, dropped, stored, fed or used up, and never off the palette.</summary>
        public static bool IsFixed(uint code) => Generated.Systems.FixedOn && code == Generated.Systems.FixedItem;
        public static bool IsFixed(BagItem item) => item != null && IsFixed((uint)item.Code);

        /// <summary>One pair of goggles in every bag, never two. A full bag gets them as soon as a place is free (the next time the bag goes out). True when they were put in.</summary>
        static bool GiveFixed(Character c)
        {
            if (!Generated.Systems.FixedOn) return false;
            var have = c.Items.Where(IsFixed).ToList();
            foreach (var extra in have.Skip(1)) c.Items.Remove(extra);
            if (have.Count > 0) { have[0].Count = 1; have[0].Equipped = 0; have[0].OffPalette = 0; return false; }
            if (c.Items.Count >= MaxItems) return false;
            uint code = Generated.Systems.FixedItem;
            c.Items.Add(new BagItem { Id = NewId(c), Code = code, Count = 1, Type = (int)(code >> 24), Name = Generated.Systems.FixedName });
            return true;
        }

        /// <summary>
        /// The goggles onto their row of the saved item palette. What stood there moves to an empty row; when all the others are taken it only leaves
        /// the palette (it stays in the bag). True when the saved palette changed.
        /// </summary>
        public static bool PutFixed(Character c)
        {
            if (!c.Items.Any(IsFixed)) return false;
            var palette = c.Palette.Length > 0 ? System.Convert.FromBase64String(c.Palette) : null;
            if (palette == null || palette.Length < PaletteListBytes * 3)
            {
                palette = new byte[PaletteListBytes * 3];
                for (int i = 0; i < PaletteListBytes * 2; i++) palette[i] = 0xFF;
            }
            int Row(int row) => PaletteListBytes * 2 + row * 4;
            bool Free(uint code) => code == 0 || code == 0xFFFFFFFF;
            uint item = Generated.Systems.FixedItem;
            int home = Generated.Systems.FixedRow - 1;
            uint there = R.U32Be(palette, Row(home));
            bool changed = there != item;
            for (int row = 0; row < PaletteRows; row++)
                if (row != home && R.U32Be(palette, Row(row)) == item) { W.U32(palette, Row(row), 0); changed = true; }
            if (!changed) return false;
            W.U32Be(palette, Row(home), item);
            var rows = Enumerable.Range(0, PaletteRows).Where(r => r != home).ToList();
            if (!Free(there) && there != item && !rows.Any(r => R.U32Be(palette, Row(r)) == there))
            {
                int to = rows.FindIndex(r => Free(R.U32Be(palette, Row(r))));
                if (to >= 0) W.U32Be(palette, Row(rows[to]), there);
            }
            c.Palette = System.Convert.ToBase64String(palette);
            return true;
        }

        static string FillRows(Character c)
        {
            bool neverSet = c.Palette.Length == 0;      // no palette saved yet: a new character (palette_watch.json starter-palette)
            var palette = c.Palette.Length > 0 ? System.Convert.FromBase64String(c.Palette) : null;
            if (palette == null || palette.Length < PaletteListBytes * 3)
            {
                palette = new byte[PaletteListBytes * 3];
                for (int i = 0; i < PaletteListBytes * 2; i++) palette[i] = 0xFF;
            }
            string before = System.Convert.ToBase64String(palette);
            var weapons = c.Items.Where(i => i.Type == WeaponType).ToList();
            bool Mine(uint id) => weapons.Any(w => (uint)w.Id == id);
            uint At(int list, int row) => R.U32(palette, list * PaletteListBytes + row * 4);
            for (int list = 0; list < 2; list++)
                for (int row = 0; row < PaletteRows; row++)
                    if (At(list, row) != 0xFFFFFFFF && !Mine(At(list, row))) W.U32(palette, list * PaletteListBytes + row * 4, 0xFFFFFFFF);     // sold, dropped, used as grinder material
            var put = new List<string>();
            if (!Generated.Systems.PwServerFills)      // only players put things on the palette (palette_watch.json server-fills, creator 2026-11-27)
            {
                if (neverSet && Generated.Systems.PwStarterPalette)
                {
                    // once, for a character with no palette yet: row 1 = the weapons in hand, else the bag's first right-hand and left-hand ones
                    var worn = weapons.Where(w => w.Equipped != 0).ToList();
                    var pick = worn.Count > 0 ? worn : new[] { weapons.FirstOrDefault(w => Hand((uint)w.Code) != LeftHand), weapons.FirstOrDefault(w => Hand((uint)w.Code) == LeftHand) }.Where(w => w != null).ToList();
                    if (pick.Any(w => Hand((uint)w.Code) == BothHands)) pick = pick.Where(w => Hand((uint)w.Code) == BothHands).Take(1).ToList();
                    foreach (var w in pick)
                    {
                        int list = Hand((uint)w.Code) == LeftHand ? 1 : 0;
                        if (At(list, 0) != 0xFFFFFFFF) continue;
                        W.U32(palette, list * PaletteListBytes, (uint)w.Id);
                        put.Add(w.Name);
                    }
                    int at = 0;
                    foreach (var item in c.Items)
                    {
                        if (at >= PaletteRows) break;
                        string hex = ((uint)item.Code).ToString("x8");
                        if (!Generated.Systems.PwStarterHealers.Any(p => hex.StartsWith(p))) continue;
                        if (Enumerable.Range(0, at).Any(r => R.U32Be(palette, PaletteListBytes * 2 + r * 4) == (uint)item.Code)) continue;
                        W.U32Be(palette, PaletteListBytes * 2 + at * 4, (uint)item.Code);
                        at++;
                        put.Add(item.Name);
                    }
                    for (int r = at; r < PaletteRows; r++) W.U32(palette, PaletteListBytes * 2 + r * 4, 0);
                    c.Palette = System.Convert.ToBase64String(palette);
                    return put.Count > 0 ? "a first palette: " + string.Join(", ", put) : null;
                }
                string kept = System.Convert.ToBase64String(palette);
                if (kept == before) return null;
                c.Palette = kept;
                return "nothing new (weapons no longer in the bag taken off)";
            }
            bool any = Enumerable.Range(0, PaletteRows).Any(r => Mine(At(0, r)) || Mine(At(1, r)));
            if (!any)
                foreach (var w in weapons.Where(w => w.Equipped != 0 && w.OffPalette == 0))
                {
                    int list = Hand((uint)w.Code) == LeftHand ? 1 : 0;
                    if (Mine(At(list, 0))) continue;
                    W.U32(palette, list * PaletteListBytes, (uint)w.Id);
                    put.Add(w.Name);
                }
            var onPalette = new HashSet<long>(weapons.Where(w => Enumerable.Range(0, PaletteRows).Any(r => At(0, r) == (uint)w.Id || At(1, r) == (uint)w.Id)).Select(w => w.Code));
            var waiting = weapons.Where(w => w.OffPalette == 0 && !onPalette.Contains(w.Code) && !IsRMag((uint)w.Code))      // an R-Mag never gets a row of its own (added 2026-12-10).GroupBy(w => w.Code).Select(g => g.OrderByDescending(w => w.Equipped).First())
                                 .OrderBy(w => weapons.IndexOf(w)).ToList();
            for (int row = 0; row < PaletteRows && waiting.Count > 0; row++)
            {
                if (Mine(At(0, row)) || Mine(At(1, row))) continue;
                var w = waiting[0];
                waiting.RemoveAt(0);
                W.U32(palette, (Hand((uint)w.Code) == LeftHand ? 1 : 0) * PaletteListBytes + row * 4, (uint)w.Id);
                put.Add(w.Name);
            }
            bool noHealers = Enumerable.Range(0, PaletteRows).All(r => R.U32(palette, PaletteListBytes * 2 + r * 4) == 0 || R.U32(palette, PaletteListBytes * 2 + r * 4) == 0xFFFFFFFF);
            if (noHealers)
            {
                int at = 0;
                foreach (var item in c.Items)
                {
                    if (at >= PaletteRows) break;
                    if (item.OffPalette != 0) continue;      // bought or taken out of the mag: the player puts it on
                    string hex = ((uint)item.Code).ToString("x8");
                    if (!Generated.Systems.PwStarterHealers.Any(p => hex.StartsWith(p))) continue;
                    if (Enumerable.Range(0, at).Any(r => R.U32Be(palette, PaletteListBytes * 2 + r * 4) == (uint)item.Code)) continue;
                    W.U32Be(palette, PaletteListBytes * 2 + at * 4, (uint)item.Code);
                    at++;
                    put.Add(item.Name);
                }
                for (int r = at; r < PaletteRows; r++) W.U32(palette, PaletteListBytes * 2 + r * 4, 0);
            }
            string after = System.Convert.ToBase64String(palette);
            if (after == before) return null;
            c.Palette = after;
            return put.Count > 0 ? string.Join(", ", put) : "nothing new (weapons no longer in the bag taken off)";
        }

        /// <summary>Does putting on item take off worn? Weapons go by hand, so a Saber and a Handgun stay out together; anything else one of a kind.</summary>
        public static bool Replaces(BagItem item, BagItem worn)
        {
            if (worn.Type != item.Type) return false;
            if (item.Type != WeaponType) return true;
            int hand = Hand((uint)item.Code), other = Hand((uint)worn.Code);
            return hand == BothHands || other == BothHands || hand == other;
        }

        const int StackAt = 0;      // tail +0 of a consumable or material: how many one slot holds

        /// <summary>How many of an item one bag slot holds: the stack_limits row with the longest matching start, else the game's own limit for consumables, else one.</summary>
        public static int StackMax(uint code)
        {
            string hex = code.ToString("x8");
            var row = Zones.StackLimits.Where(r => hex.StartsWith(r.Prefix)).OrderByDescending(r => r.Prefix.Length).FirstOrDefault();
            if (row != null) return row.Max;
            return code >> 24 == ConsumableType ? Math.Max(1, (int)R.U16(Hex(DetailOf(code)?.Tail, TailBytes), StackAt)) : 1;
        }

        /// <summary>Whether a full stack may be followed by a new one: only where stack_limits says so (materials).</summary>
        public static bool NewStack(uint code)
        {
            string hex = code.ToString("x8");
            return Zones.StackLimits.Where(r => hex.StartsWith(r.Prefix)).OrderByDescending(r => r.Prefix.Length).FirstOrDefault()?.NewStack ?? false;
        }

        /// <summary>The item's own bytes, with the art a player owns for that family of weapon set on it, and its stack limit when stack_limits sets one.</summary>
        static byte[] Tail(uint code, int ppUsed = 0, Character c = null, BagItem item = null)
        {
            var tail = Hex(DetailOf(code)?.Tail, TailBytes);
            if (code >> 24 != WeaponType && code >> 24 != LineType && StackMax(code) > 1) W.U16(tail, StackAt, (ushort)StackMax(code));
            if (item != null && item.Grind > 0 && code >> 24 == WeaponType)
            {
                tail[GrindAt] = (byte)(tail[GrindAt] & 0x0F | Math.Min(item.Grind, GrindNibble) << 4);
                W.U16(tail, PpFullAt, (ushort)Math.Min(MaxStat, R.U16(tail, PpFullAt) + GrindPp(item)));       // what each grind added (823D9FA8): full PP (item +0xE)
                W.U16(tail, PpNowAt, R.U16(tail, PpFullAt));
                W.U16(tail, GrindAtpAt, (ushort)Math.Min(MaxStat, GrindAtp(item)));                               // and attack (item +0x10, added to the weapon's attack by 823E1928)
                if (item.CritElement > 0 && tail[ElementAt] != 0) tail[ElementPercentAt] = (byte)Math.Min(MaxElementPercent, tail[ElementPercentAt] + item.CritElement);     // a critical's element % (item +0x15)
            }
            if (item != null && item.Element > 0 && (code >> 24 == WeaponType || code >> 24 == LineType))      // a synthesized one's own element (823DF3C8 / 823DF480: item +0x14 / +0x15)
            {
                tail[ElementAt] = (byte)item.Element;
                tail[ElementPercentAt] = (byte)Math.Min(MaxElementPercent, item.ElementPercent + (item.CritElement > 0 && code >> 24 == WeaponType && item.Grind > 0 ? item.CritElement : 0));
            }
            if (ppUsed > 0) W.U16(tail, PpNowAt, (ushort)Math.Max(0, R.U16(tail, PpFullAt) - ppUsed));
            var known = c != null && code >> 24 == WeaponType ? SetOn(c, code, item) : null;
            var art = known == null ? null : ArtOf(known.Code);
            if (art != null)
            {
                tail[WeaponArtAt] = (byte)art.Family;
                tail[WeaponArtAt + 1] = (byte)art.Kind;
                tail[WeaponArtAt + 2] = (byte)(UsableLevel(c, known) - 1);
            }
            else if (IsGun(code)) tail[WeaponArtAt] = (byte)(code >> FamilyShift);     // a gun with no bullet still names its family, kind 0 = plain shot (821E3428 takes nothing outside 14-23)
            else if (item != null && tail[ShotKindAt] == TechKind)
                for (int button = 0; button < item.Technics.Count && button < TechButtons; button++)       // the technics set on it, so they stay set after a trip
                {
                    var technic = TechnicOf(c, item.Technics[button]);
                    if (technic == null) continue;
                    tail[WeaponArtAt + button * 2] = (byte)TechnicNumber(technic);      // the game's number for it, not its art-list place (added 2026-12-22, TechnicNumber)
                    tail[WeaponArtAt + button * 2 + 1] = (byte)(TechnicLevel(c, technic) - 1);
                }
            return tail;
        }

        static bool IsGun(uint code) { uint family = code >> FamilyShift & 0xFF; return code >> 24 == WeaponType && family >= FirstGunFamily && family < FirstGunFamily + GunFamilies; }

        // A weapon's grind: the high half of item data +0x12 = tail +6 (823DF580; the low half is its rank, 823DF250). How far it can go is detail +0x15 (823E2DD8).
        const int ElementAt = 8, ElementPercentAt = 9, DElementAt = 0xF, DElementPercentAt = 0x10, MaxElementPercent = 100;     // a weapon's element and its % (tail, and the detail the menu shows)
        const int GrindAt = 6, GrindAtpAt = 4, DMaxGrind = 0x15, MaterialAt = 8, MaxGrinds = 10, GrindNibble = 15, MaxStat = 9999;
        public const int GrinderType = 0x0F;        // grinders (823E10A0: itemRefineParam row code[2]: rank in the low 3 bits, strength above)

        /// <summary>What a weapon's grinds added: the first Grind bytes of its row's +0x2C list (full PP) or +0x36 list (attack), item_details grind_pp / grind_atp.</summary>
        /// <summary>A grind step's value (0-based): the weapon row's list has 10; past +10 (a critical's limit) the last one again.</summary>
        static int GrindStepOf(string steps, int i) { var b = Hex(steps, MaxGrinds); return b[Math.Min(i, MaxGrinds - 1)]; }
        static int GrindSum(string steps, int grind) { int sum = 0; for (int i = 0; i < Math.Min(grind, GrindNibble); i++) sum += GrindStepOf(steps, i); return sum; }
        public static int GrindPp(BagItem item) { return item.Grind <= 0 ? 0 : GrindSum(DetailOf((uint)item.Code)?.GrindPp, item.Grind); }
        /// <summary>The attack a weapon's grinds add: its row's steps, and what its critical successes added on top (BagItem.CritAtp).</summary>
        public static int GrindAtp(BagItem item) { return item.Grind <= 0 ? 0 : GrindSum(DetailOf((uint)item.Code)?.GrindAtp, item.Grind) + item.CritAtp; }
        /// <summary>The attack step of the grind from +grind to +grind+1.</summary>
        public static int GrindAtpStep(BagItem item, int grind) { return GrindStepOf(DetailOf((uint)item.Code)?.GrindAtp, grind); }
        /// <summary>A melee weapon with an element (tail +0xA shot kind 0, +8 element): the ones a critical success raises the element % of.</summary>
        public static bool MeleeWithElement(BagItem item) { var t = Hex(DetailOf((uint)item.Code)?.Tail, TailBytes); return item.Code >> 24 == WeaponType && t[ShotKindAt] == MeleeKind && (t[ElementAt] != 0 || item.Element > 0); }
        public static int ElementPercent(BagItem item) { var t = Tail((uint)item.Code, 0, null, item); return t[ElementAt] == 0 ? 0 : t[ElementPercentAt]; }

        /// <summary>A weapon's stars less one, 0 to 11 (tail +7, the low six bits: 823DF1D0; added 2026-12-24).</summary>
        public static int Stars(uint code) { return Hex(DetailOf(code)?.Tail, TailBytes)[GrindAt + 1] & 0x3F; }
        public static int Rank(uint code) { return Hex(DetailOf(code)?.Tail, TailBytes)[GrindAt] & 0x0F; }
        /// <summary>One byte of an item's tail (item_details.json): the dressing room reads a clothes item's colour at 0x0A (added 2026-12-20).</summary>
        public static byte TailByte(uint code, int at) { return Hex(DetailOf(code)?.Tail, TailBytes)[at]; }
        public static int MaxGrind(uint code) { return Math.Min((int)DetailData(code)[DMaxGrind], MaxGrinds); }
        /// <summary>A weapon's own limit: its row's, or what a critical success lifted it to.</summary>
        public static int MaxGrind(BagItem item) { return Math.Min(GrindNibble, Math.Max(MaxGrind((uint)item.Code), item.GrindLimit)); }

        /// <summary>
        /// The chance a grind works, out of 10000, by the game's own formula (823D82B8): 10000 - (100 - the step's success %) x (100 - 5 x the
        /// material's tail +8 byte, which the game keeps below 21). The step's % is grind_rates.json's row for the weapon's grind now.
        /// </summary>
        public static int GrindChance(BagItem weapon, BagItem material)
        {
            // by the grinder's strength (grind_rates.json, creator 2026-11-14): high below its number, low for two grinds, then none
            int m = Hex(DetailOf((uint)material.Code)?.Tail, TailBytes)[MaterialAt];
            var rate = Zones.GrindRates.FirstOrDefault(r => r.Strength == m);
            if (rate == null || weapon.Grind >= rate.NoneFrom) return 0;
            int percent = weapon.Grind == 0 ? rate.FirstPercent : weapon.Grind < rate.HighBelow ? rate.HighPercent : rate.LowPercent;
            return Math.Max(0, Math.Min(10000, percent * 100));
        }

        /// <summary>
        /// An item's 0x20 bytes as a bag entry carries them (the network's byte order), for the grind result (S2C 0106 action 0xD): its unpacker
        /// 82217EA8 runs 822057E0 on +0x3C, which swaps the id, the count and the tail's first three u16s and leaves the code's bytes, as for 0A0A.
        /// 0.6.137-0.6.139 sent them in the game's own order (as if 0105's unpacker, which swaps only +0x38): the id came out 0x76100000, the game
        /// found no such weapon and played the failure (823594A0(0)), deleting its own copy (added 2026-11-14: "it shows the animation of the game
        /// failing for grinding even when the weapon succeeds").
        /// </summary>
        public static byte[] WireBlock(Character c, BagItem item)
        {
            var b = new byte[ItemBytes];
            W.U32(b, 0, (uint)item.Id);
            W.U32Be(b, 4, (uint)item.Code);
            W.U32(b, 8, (uint)item.Count);
            W.Bytes(b, TailAt, Tail((uint)item.Code, item.PpUsed, c, item), TailBytes);
            return b;
        }

        public static int PpFull(uint code) { return R.U16(Hex(DetailOf(code)?.Tail, TailBytes), PpFullAt); }
        public static int PpRecovered(uint code, int tickSeconds)
        {
            int seconds = DetailOf(code)?.PpSeconds ?? 0;
            return seconds <= 0 ? 0 : PpFull(code) * tickSeconds / seconds;
        }

        public static int PpLeft(BagItem item) { return Math.Max(0, PpFull(item) - item.PpUsed); }
        /// <summary>A weapon's full PP with what its grinds added.</summary>
        public static int PpFull(BagItem item) { return Math.Min(MaxStat, PpFull((uint)item.Code) + GrindPp(item)); }

        /// <summary>The weapon an attack takes PP from and how much, the way 823D9638 picks it: an art comes from the weapon in hand, a shot from the gun. A plain swing costs nothing.</summary>
        public static BagItem PpSpender(Character c, int kind, int step, bool gunDrawn, out int cost)
        {
            cost = 0;
            var worn = c.Items.Where(i => i.Equipped != 0 && i.Type == WeaponType).ToList();
            var right = worn.FirstOrDefault(i => Hand((uint)i.Code) != LeftHand);
            var left = worn.FirstOrDefault(i => Hand((uint)i.Code) == LeftHand);
            if (right != null)
            {
                int shot = Hex(DetailOf((uint)right.Code)?.Tail, TailBytes)[ShotKindAt];
                if (shot == TechKind && (kind == PlainAttack || kind == ArtAttack) && (Hand((uint)right.Code) == BothHands || !gunDrawn))
                    return TechnicCost(c, right, kind - PlainAttack, out cost);
                if (Hand((uint)right.Code) == BothHands)
                {
                    if (shot == GunKind && kind == PlainAttack) return ShotCost(c, right, out cost);
                    if (shot == MeleeKind && kind == ArtAttack) return ArtCost(c, right, step, out cost);
                    return null;
                }
                if (!gunDrawn) return shot == MeleeKind && kind == ArtAttack ? ArtCost(c, right, step, out cost) : null;
            }
            // Only an attack (kind 2, or 3 with the art button) fires the left hand's gun: the game also sends 1, 8 and 9 as the player moves,
            // and 0.6.107 took a shot's PP for each (2026-11-11 log: Kuro-Yukkl's Autogun lost PP on 111 moves, Heritic's Handgun too).
            if (left == null || !gunDrawn || (kind != PlainAttack && kind != ArtAttack)) return null;
            int kindOfLeft = Hex(DetailOf((uint)left.Code)?.Tail, TailBytes)[ShotKindAt];
            return kindOfLeft == GunKind || kindOfLeft == HandGunKind ? ShotCost(c, left, out cost) : null;
        }

        /// <summary>
        /// A rod or wand casts the technic set on the button pressed (823D9638: a weapon whose item +0x1A is 3 is a technic weapon, attack = button 0,
        /// art = button 1). 823DA838 takes the technic's PP: its tier row +0x16 (823E1310, the data's +0x26), unless the technic's first byte has
        /// 0x40 without kind 5 (those are taken elsewhere). Nothing set on that button, nothing taken.
        /// </summary>
        static BagItem TechnicCost(Character c, BagItem weapon, int button, out int cost)
        {
            cost = 0;
            var technic = button < weapon.Technics.Count ? TechnicOf(c, weapon.Technics[button]) : null;
            if (technic == null) return null;
            var tier = TierOf(technic, TechnicLevel(c, technic));
            byte flags = Hex(tier.Head, ArtHeadBytes)[0];
            if ((flags & TechTakenElsewhere) != 0 && (flags & 0xF) != TechTakenHereKind) return null;
            cost = R.U16(Hex(tier.Pairs, TechPairsBytes), TechPpAt);
            return weapon;
        }

        /// <summary>
        /// The art the game means by a number in 0105 action 3 (+0x36): its place in the character's art list, from 0, in the
        /// order the bag lists them (Known). Read off the 2026-11-11 session: Shira-Yukki (Rising Strike, Foie, Rabarta, Resta, Giresta, Diga, Megid)
        /// set 2-6 on her Staff, MATTHEW 9 on Mijin-Misaki (Bukuu Rensen-ga) and 1 on Ascalon (Tornado Break). 0.6.96-0.6.106 read it as
        /// (element - 1) x 10 + kind + 1, so Resta was taken for Damfoie, Megid for Shifta and Diga for nothing. A weapon's bag tail is not this place
        /// (TechnicNumber; added 2026-12-22).
        /// </summary>
        public static Zones.PhotonArt ArtAt(Character c, int index)
        {
            var known = c == null ? null : Known(c);
            return known != null && index >= 0 && index < known.Count ? ArtOf(known[index].Code) : null;
        }

        /// <summary>
        /// The technic a rod's or wand's button holds (BagItem.Technics): a technic the character knows, by its art code (from 2026-12-22), or by its
        /// place in the art list (ArtAt; saves before that, until LinksByCode turns them into codes). 0 = none.
        /// </summary>
        public static Zones.PhotonArt TechnicOf(Character c, int link)
        {
            if (link == 0) return null;
            if (link > 0xFFFF)      // added 2026-12-22
            {
                var known = c == null ? null : Known(c).FirstOrDefault(k => (uint)(k.Code & ArtCodeMask) == (uint)link);
                var byCode = known == null ? null : ArtOf(known.Code);
                return byCode != null && byCode.Technic ? byCode : null;
            }
            var art = ArtAt(c, link);
            return art != null && art.Technic ? art : null;
        }

        /// <summary>
        /// The game's own number for a technic (added 2026-12-22): (element - 1) x 10 + kind + 1, Foie 1, Resta 41. It is what a rod's or wand's item
        /// +0x1C (bag tail +0xC) holds per button, with the level - 1 after it: the game writes it so when it links one (823DD878 offline, 821E51A8 ->
        /// 821E4238 on the server's 0105 action 3 echo, both from the art list entry's element and kind) and reads it back as element and kind
        /// (821E4410 -> 823DE1F0 / 821CCD88 for the player's own, 823E1310, 8224C640, 823DA464). The art-list place went there before 2026-12-22, so after
        /// a trip or a login Resta in place 3 came back as Damfoie, which the player didn't know: the button cast nothing.
        /// </summary>
        public static int TechnicNumber(Zones.PhotonArt technic) { return (technic.Family - 1) * TechKinds + technic.Kind + 1; }

        /// <summary>
        /// A rod's or wand's links as the game keeps them (added 2026-12-22): 4 buttons of (TechnicNumber, level - 1), item +0x1C; what S2C 0A01 carries
        /// for another player's game. Zeros for a button with nothing on it.
        /// </summary>
        public static byte[] TechnicLinks(Character c, BagItem weapon) { return R.Bytes(Tail((uint)weapon.Code, weapon.PpUsed, c, weapon), WeaponArtAt, TechButtons * 2); }

        /// <summary>
        /// Saves from before 2026-12-22 kept a rod's or wand's technics by art-list place; this keeps them by art code instead, so a link stays the
        /// same technic whatever the list does (codes are above 0xFFFF, places at most 0x23, so the two never mix). Run as an account loads. True
        /// when anything changed.
        /// </summary>
        public static bool LinksByCode(Character c)
        {
            bool changed = false;
            foreach (var weapon in c.Items.Where(i => i.Type == WeaponType && i.Technics.Count > 0 && i.Technics.Any(v => v > 0 && v <= 0xFFFF) && Hex(DetailOf((uint)i.Code)?.Tail, TailBytes)[ShotKindAt] == TechKind))
                for (int button = 0; button < weapon.Technics.Count; button++)
                {
                    int v = weapon.Technics[button];
                    if (v <= 0 || v > 0xFFFF) continue;
                    var technic = TechnicOf(c, v);
                    weapon.Technics[button] = technic == null ? 0 : (int)(technic.Code & ArtCodeMask);
                    changed = true;
                }
            return changed;
        }

        static int TechnicLevel(Character c, Zones.PhotonArt technic)
        {
            var known = c == null ? null : Known(c).FirstOrDefault(k => ArtOf(k.Code) == technic);
            return known == null ? 1 : UsableLevel(c, known);
        }

        /// <summary>
        /// The game links an art to a weapon (0105 action 3: +0x34 the weapon's bag slot, +0x36 the art's place in the list (ArtAt), +0x37 the button).
        /// A rod or wand keeps a technic on each button, by the technic's art code (added 2026-12-22; its place before), and the bag tail carries it back
        /// as the game's number for it (TechnicNumber); any other weapon keeps one skill or bullet
        /// of its own family, by the art's code, which decides what its arts and shots are (SetOn). Returns the art, or null when nothing was kept
        /// (an art the weapon can't take clears the link: the weapon then has no art, and a gun fires plain shots).
        /// </summary>
        public static Zones.PhotonArt SetTechnic(Character c, BagItem weapon, int button, int index)
        {
            if (weapon == null || weapon.Type != WeaponType || button < 0 || button >= TechButtons) return null;
            var art = ArtAt(c, index);
            if (Hex(DetailOf((uint)weapon.Code)?.Tail, TailBytes)[ShotKindAt] == TechKind)
            {
                var technic = art != null && art.Technic ? art : null;
                while (weapon.Technics.Count <= button) weapon.Technics.Add(0);
                weapon.Technics[button] = technic == null ? 0 : (int)(technic.Code & ArtCodeMask);      // by code (added 2026-12-22)
                return technic;
            }
            bool fits = art != null && !art.Technic && art.Family == ((uint)weapon.Code >> FamilyShift & 0xFF);
            weapon.Technics.Clear();
            if (fits) weapon.Technics.Add((int)(art.Code & ArtCodeMask));
            return fits ? art : null;
        }

        /// <summary>The technic a cast is (the button of PpSpender's rule: attack = button 1, art = button 2), or null for anything else.</summary>
        public static Zones.PhotonArt Casting(Character c, int kind, bool gunDrawn)
        {
            var right = c.Items.FirstOrDefault(i => i.Equipped != 0 && i.Type == WeaponType && Hand((uint)i.Code) != LeftHand);
            if (right == null || Hex(DetailOf((uint)right.Code)?.Tail, TailBytes)[ShotKindAt] != TechKind) return null;
            if (kind != PlainAttack && kind != ArtAttack || Hand((uint)right.Code) != BothHands && gunDrawn) return null;
            int button = kind - PlainAttack;
            return button < right.Technics.Count ? TechnicOf(c, right.Technics[button]) : null;
        }

        /// <summary>
        /// What a healing technic restores on a player (added 2026-11-12: Resta and Giresta hurt the player they landed on): the caster's TP
        /// (their stats' seventh value, which grows fastest for a Force) and the casting weapon's, times the technic's power at its level (its tier
        /// row's first u16: 101% for Resta, 151% for Giresta at level 1). 0 for any other technic.
        /// </summary>
        public static int TechnicHeal(Character c, Zones.PhotonArt technic, int level = 0)      // level: a computer partner's, from their weapon; 0 = what the player knows (added 2026-12-24)
        {
            const int StatTp = 6, PowerAt = 6, Percent = 100;
            if (c == null || technic == null || !technic.Technic || technic.Family != HealFamily || (technic.Kind != RestaKind && technic.Kind != GirestaKind)) return 0;
            var weapon = c.Items.FirstOrDefault(i => i.Equipped != 0 && i.Type == WeaponType && Hand((uint)i.Code) != LeftHand);
            int tp = NumbersOf(c).Stats[StatTp] + R.U16(DetailData((uint)(weapon?.Code ?? 0)), PowerAt);
            return Math.Max(1, tp * R.U16(ArtRow(technic, level > 0 ? level : TechnicLevel(c, technic)), 0) / Percent);
        }

        const int HealFamily = 5, RestaKind = 0, GirestaKind = 1;

        static BagItem ArtCost(Character c, BagItem weapon, int step, out int cost)
        {
            cost = 0;
            var known = SetOn(c, (uint)weapon.Code, weapon);
            var art = known == null ? null : ArtOf(known.Code);
            int at = (step >> ArtStepShift) - FirstArtStep;
            if (art == null || at < 0 || at > 2) return null;
            cost = Hex(TierOf(art, UsableLevel(c, known)).Head, ArtHeadBytes)[ArtHeadPpAt + at];
            return weapon;
        }

        /// <summary>A shot costs its gun's plain shot (823DA768), or, with a bullet set on the gun, the bullet's (its row +4, as the plain shot's).</summary>
        static BagItem ShotCost(Character c, BagItem weapon, out int cost)
        {
            cost = 0;
            var known = SetOn(c, (uint)weapon.Code, weapon);
            var bullet = known == null ? null : ArtOf(known.Code);
            if (bullet != null && bullet.Bullet)
            {
                cost = Hex(TierOf(bullet, UsableLevel(c, known)).Head, ArtHeadBytes)[ArtHeadPpAt];
                return weapon;
            }
            var shot = Zones.Bullets.FirstOrDefault(b => b.Family == ((uint)weapon.Code >> FamilyShift & 0xFF));
            if (shot == null) return null;
            cost = Hex(shot.Row, BulletSize)[ShotPpAt];
            return weapon;
        }

        // ---- photon arts: what a character knows (Character.Arts), at what level, and the bag's bytes for it ----

        /// <summary>
        /// Arts marked starter in photon_arts.json, given to a character who knows none. None are marked since 0.6.239 (found in testing: a character gets arts only
        /// from disks they buy or their class kit, class_picks / PSU-Classes 'art' rows, BagFile.PickClass).
        /// </summary>
        static void FillArts(Character c)
        {
            if (c.Arts.Count > 0) return;
            foreach (var art in Zones.PhotonArts.Where(a => a.Starter))
                c.Arts.Add(new KnownArt { Code = art.Code, Name = art.Name, Level = 1 });
        }

        public static Zones.PhotonArt ArtOf(long code) { return Zones.PhotonArts.FirstOrDefault(a => a.Code == ((uint)code & ArtCodeMask)); }

        /// <summary>The arts the bag lists, in the order learned.</summary>
        public static List<KnownArt> Known(Character c) { FillArts(c); return c.Arts.Where(k => ArtOf(k.Code) != null).Take(MaxArts).ToList(); }

        /// <summary>The art the player linked to this weapon (0105 action 3), kept on that one item (BagItem.Technics), or null: a weapon never
        /// picks up an art by itself (added 2026-12-04: "it should not be auto equiping Photon arts for any weapon"). A gun with none fires plain shots.</summary>
        static KnownArt SetOn(Character c, uint weaponCode, BagItem weapon = null)
        {
            uint family = weaponCode >> FamilyShift & 0xFF;
            var known = Known(c);
            if (weapon != null && weapon.Technics.Count == 1 && weapon.Technics[0] > 0xFFFF && Hex(DetailOf(weaponCode)?.Tail, TailBytes)[ShotKindAt] != TechKind)
            {
                var linked = known.FirstOrDefault(k => (uint)(k.Code & ArtCodeMask) == (uint)weapon.Technics[0]);      // the art the game linked (0105 action 3)
                if (linked != null && ArtOf(linked.Code).Family == family) return linked;
            }
            return null;
        }

        /// <summary>The highest level an art works at for this character: the class's cap (art_caps), at most the tables' last level.</summary>
        static int TopLevel(Character c, Zones.PhotonArt art)
        {
            var caps = Zones.ArtCaps.FirstOrDefault(r => r.Job == JobOf(c));      // the set weapon_ranks.json class_rules picks (AOTI's or the beta rules', 2026-12-22)
            int cap = caps == null ? art.MaxLevel : art.Bullet ? caps.BulletCap : art.Technic ? (Zones.SupportTechnics.Contains(art.Code) ? caps.SupportCap : caps.TechnicCap) : caps.SkillCap;
            return Math.Max(1, Math.Min(cap, art.MaxLevel));
        }

        /// <summary>The level an art works at: its own, held to the top level. An art past the top keeps its own level for a class with a higher cap.</summary>
        public static int UsableLevel(Character c, KnownArt k) { return Math.Max(1, Math.Min(k.Level, TopLevel(c, ArtOf(k.Code)))); }

        static Zones.ArtTier TierOf(Zones.PhotonArt art, int level) { return art.Tiers[Math.Min((level - 1) / LevelsATier, art.Tiers.Length - 1)]; }

        /// <summary>The total experience that finishes a level (from 1), the way 823DFC28 adds it up: each level of a tier needs exp + exp_step x 10 x its place in the tier.</summary>
        public static long ExpToFinish(Zones.PhotonArt art, int level)
        {
            if (level < 1) return 0;
            int at = level - 1, tier = at / LevelsATier, step = at % LevelsATier;
            long total = 0;
            for (int t = 0; t < tier; t++)
            {
                var r = art.Tiers[Math.Min(t, art.Tiers.Length - 1)];
                total += ((long)r.ExpStep * 45 + r.Exp) * LevelsATier;
            }
            var row = art.Tiers[Math.Min(tier, art.Tiers.Length - 1)];
            for (int s = 0; s <= step; s++) total += row.Exp + (long)s * row.ExpStep * LevelsATier;
            return total;
        }

        /// <summary>How far through its level an art is, 0 to 100, as the database shows it.</summary>
        public static int ArtPercent(Character c, KnownArt k)
        {
            var art = ArtOf(k.Code);
            if (art == null) return 0;
            long from = ExpToFinish(art, k.Level - 1), to = ExpToFinish(art, k.Level);
            return to <= from ? 100 : (int)Math.Max(0, Math.Min(100, (k.Exp - from) * 100 / (to - from)));
        }

        /// <summary>The 0x30 bytes of an art at a level (823E1AA8): attack % and accuracy % from re-psupedia's bands (the game's base and growth where it has none), the experience that ends the level, the tier's head and pairs.</summary>
        internal static byte[] ArtRow(Zones.PhotonArt art, int level)
        {
            var b = new byte[ArtRowSize];
            var row = TierOf(art, level);
            int step = (level - 1) % LevelsATier;
            W.U16(b, 0, (ushort)Math.Max(0, Math.Min(0x7FFF, Grown(row.WikiAttack, step) ?? row.AttackGrowth * step + row.Attack)));
            W.U16(b, 2, (ushort)Math.Max(0, Math.Min(0x7FFF, Grown(row.WikiAccuracy, step) ?? row.AccuracyGrowth * step + row.Accuracy)));
            W.U32(b, RowExpAt, (uint)ExpToFinish(art, level));
            W.Bytes(b, RowHeadAt, Hex(row.Head, ArtHeadBytes), ArtHeadBytes);
            W.Bytes(b, RowPairsAt, Hex(row.Pairs, row.Pairs.Length / 2), row.Pairs.Length / 2);     // a technic's are 0x1C bytes, to the row's end (823E08A8)
            return b;
        }

        /// <summary>A number from re-psupedia's band for the tier: lowest at its first level, highest at its tenth, evenly between. Null where the wiki has none.</summary>
        static int? Grown(int[] band, int step)
        {
            if (band == null || band[0] <= 0) return null;
            return band[0] + (int)Math.Round((band[1] - band[0]) * step / (double)(LevelsATier - 1), MidpointRounding.AwayFromZero);
        }

        /// <summary>One art as the bag and 0A0B carry it: {u32 experience, code with the level byte} then its row, at the level it works at.</summary>
        public static byte[] ArtEntry(Character c, KnownArt k)
        {
            var art = ArtOf(k.Code);
            int level = UsableLevel(c, k);
            var b = new byte[ArtEntryBytes];
            W.U32(b, 0, (uint)Math.Min(k.Exp, ExpToFinish(art, level)));
            W.U32Be(b, ArtCodeAt, art.Code | (uint)(level - 1));
            W.Bytes(b, ArtSize, ArtRow(art, level), ArtRowSize);
            return b;
        }

        /// <summary>What the server owes this character (sheets/restores), given once: an art as if its disk was used, or an item in the bag. Returns what was given.</summary>
        public static List<string> Restore(Character c, string xuid, Func<uint> nextId)
        {
            var given = new List<string>();
            foreach (var r in Zones.Restores.Where(r => r.Xuid == xuid && r.Character == c.Name && !c.Restored.Contains(r.Id)))
            {
                bool done;
                if (r.Give == "art")
                    done = Learn(c, r.Item) != null || Known(c).Any(k => ArtOf(k.Code) == DiskArt(r.Item));
                else
                    done = Add(c, nextId(), r.Item, r.Name, r.Count, out _);
                if (!done) continue;        // a full bag: tried again at the next login
                c.Restored.Add(r.Id);
                given.Add(r.Give == "art" ? r.Name + " (learned)" : r.Name + " x" + r.Count);
            }
            return given;
        }

        /// <summary>Whether an item is a photon art disk of any kind: skill, bullet or technic.</summary>
        public static bool IsDisk(uint code) { uint type = code >> 24; return type == SkillDisk || type == BulletDisk || type == TechnicDisk; }

        /// <summary>The art a disk teaches (photon_arts' disk column), or null.</summary>
        public static Zones.PhotonArt DiskArt(uint diskCode) { return Zones.PhotonArts.FirstOrDefault(a => a.Disk == (diskCode & ArtCodeMask)); }

        /// <summary>A disk is used: its art is learned at the disk's level (code's last byte + 1), or raised to it. Returns the art, or null when the disk teaches nothing new.</summary>
        public static KnownArt Learn(Character c, uint diskCode)
        {
            var art = IsDisk(diskCode) ? DiskArt(diskCode) : null;
            if (art == null) return null;
            int level = Math.Min(art.MaxLevel, (int)(diskCode & 0xFF) + 1);
            var known = Known(c).FirstOrDefault(k => ArtOf(k.Code) == art);
            if (known != null && known.Level >= level) return null;
            if (known == null) c.Arts.Add(known = new KnownArt { Code = art.Code, Name = art.Name });
            known.Level = level;
            known.Exp = ExpToFinish(art, level - 1);
            return known;
        }

        /// <summary>
        /// A hit on an enemy: a skill set on the weapon gains experience when the hit was the skill's (the art bit), a bullet set on a gun with
        /// every damaging shot, as a bullet works on every shot. Levels up past each level's end, up to the class's top level. Returns the art, or null when none gained.
        /// </summary>
        /// <remarks>
        /// A rod's or wand's hit is its technic's: the one the player cast last (cast), which gains as a skill does (added 2026-11-12: technics
        /// level up too). canLevel false (the game holds its bag, in a mission): the experience still grows but the level waits, its bar full
        /// (ready), until the next bag (CatchUpLevels). The weapon in the game's hands carries its art's level (+0x1E) and only a bag changes it;
        /// 0A0B with a new level beside a weapon with the old one left the game a weapon whose art it can't find (found in testing: guns stop shooting,
        /// melee stops hitting, after a while in Mad Creatures; bullets gain on every shot, so guns went first).
        /// </remarks>
        public static KnownArt GainArtExp(Character c, uint weaponId, int amount, bool canLevel, Zones.PhotonArt cast, out bool leveled, out bool ready)
        {
            leveled = ready = false;
            var weapon = c.Items.FirstOrDefault(i => (uint)i.Id == (weaponId & ~ArtHit) && i.Type == WeaponType);
            if (weapon == null || amount <= 0) return null;
            KnownArt known;
            if (Hex(DetailOf((uint)weapon.Code)?.Tail, TailBytes)[ShotKindAt] == TechKind)
                known = cast == null ? null : Known(c).FirstOrDefault(k => ArtOf(k.Code) == cast);
            else
            {
                known = SetOn(c, (uint)weapon.Code, weapon);
                if (known != null && !ArtOf(known.Code).Bullet && (weaponId & ArtHit) == 0) return null;
            }
            if (known == null) return null;
            var art = ArtOf(known.Code);
            int top = TopLevel(c, art);
            long most = ExpToFinish(art, top);
            if (known.Level > top || known.Exp >= most) return null;
            bool wasReady = known.Level < top && known.Exp >= ExpToFinish(art, known.Level);
            known.Exp = Math.Min(known.Exp + amount, most);
            if (!canLevel)
            {
                ready = !wasReady && known.Level < top && known.Exp >= ExpToFinish(art, known.Level);
                return known;
            }
            while (known.Level < top && known.Exp >= ExpToFinish(art, known.Level))
            {
                known.Level++;
                leveled = true;
            }
            return known;
        }

        /// <summary>The levels that waited for a bag (GainArtExp, canLevel false): taken now, as the bag about to go carries them. Returns "Foie reached level 3" for each.</summary>
        public static List<string> CatchUpLevels(Character c)
        {
            var news = new List<string>();
            foreach (var known in Known(c))
            {
                var art = ArtOf(known.Code);
                int top = TopLevel(c, art), before = known.Level;
                while (known.Level < top && known.Exp >= ExpToFinish(art, known.Level)) known.Level++;
                if (known.Level > before) news.Add(art.Name + " reached level " + known.Level);
            }
            return news;
        }

        internal static byte ShotKind(uint code) { return Hex(DetailOf(code)?.Tail, TailBytes)[ShotKindAt]; }

        internal static int Hand(uint code) { return Hex(DetailOf(code)?.Tail, TailBytes)[HandAt]; }

        public const int DetailBytes = 0x18, TailBytes = 0x14, EquipBytes = 0x10, FullDetailBytes = 0x48;
        static readonly Dictionary<uint, Zones.ItemDetail> details = Zones.ItemDetails.ToDictionary(d => d.Code);

        /// <summary>The Item Manager's imported weapons by code (added 2026-12-06: 'import weapons from the Phantasy Star Portable into the games code
        /// and assign numbers that are free'): their name, and the game's numbers worked out from the row it wrote into the game's table.</summary>
        static readonly Dictionary<uint, string> imported = new Dictionary<uint, string>();

        /// <summary>An imported weapon (Storage.ReadImported at start): legal to hold, its details, equip bytes and sell price as the game's own.</summary>
        public static void AddImported(uint code, string name, string detail, string tail, string equip, string grindPp, string grindAtp, int price, int sell)
        {
            lock (imported) imported[code] = name;
            details[code] = new Zones.ItemDetail { Code = code, Detail = detail, Tail = tail, Equip = equip, GrindPp = grindPp, GrindAtp = grindAtp };
            worth[code & WorthMask] = new Shops.Value { Code = code & WorthMask, Price = price, Sell = sell };
        }

        /// <summary>A weapon whose stats the Item Manager changed (dev/Item Edits.json detail/tail/equip, worked out from its new row): the server's numbers for it.</summary>
        public static void SetDetail(uint code, string detail, string tail, string equip, string grindPp, string grindAtp)
        {
            details.TryGetValue(code, out var was);
            details[code] = new Zones.ItemDetail { Code = code, Detail = detail, Tail = tail, Equip = equip, GrindPp = grindPp ?? was?.GrindPp, GrindAtp = grindAtp ?? was?.GrindAtp, PpSeconds = was?.PpSeconds ?? 0 };
        }

        public static string ImportedName(uint code) { lock (imported) return imported.TryGetValue(code, out var n) ? n : null; }

        /// <summary>Imported R-Mags (Imported Items.json rows with magWait; added 2026-12-10): FillPalette never puts one alone in a row, as the
        /// game patch hides such a row (RB never switches to the mag alone; it only goes beside a right-hand weapon).</summary>
        static readonly HashSet<uint> rMags = new HashSet<uint>();
        public static void AddRMag(uint code) { lock (rMags) rMags.Add(code); }
        public static bool IsRMag(uint code) { lock (rMags) return rMags.Contains(code); }

        public static Zones.ItemDetail DetailOf(uint code)
        {
            details.TryGetValue(code, out var d);
            return d;
        }

        static byte[] Hex(string text, int size)
        {
            var b = new byte[size];
            for (int i = 0; text != null && i < size; i++) b[i] = System.Convert.ToByte(text.Substring(i * 2, 2), 16);
            return b;
        }

        const uint WorthMask = 0xFFFFFF3F;      // item00ValueData keys an item by its last byte without the top two bits
        static readonly Dictionary<uint, Shops.Value> worth = Shops.Values.ToDictionary(v => v.Code);

        /// <summary>What a shop pays for one: online the game reads it from the first word of the item's details (821D1750 -> 821C7DD0), and 0 means it can't be sold.</summary>
        public static int SellPrice(uint code) { return worth.TryGetValue(code & WorthMask, out var v) ? v.Sell : 0; }

        /// <summary>An item's 0x18 detail bytes, its sell price first.</summary>
        public static byte[] DetailData(uint code)
        {
            var b = Hex(DetailOf(code)?.Detail, DetailBytes);
            W.U32(b, 0, (uint)SellPrice(code));
            NewClass.Shields(code, b);      // added 2026-12-26
            return b;
        }
        public static byte[] EquipData(uint code) { return Hex(DetailOf(code)?.Equip, EquipBytes); }

        // What the game's item menu reads from an item's detail bytes (823E1E28, 823E24E0): +4 PP, +6 power, +8 accuracy, +0xA the stat needed,
        // +0xC class bits, +0x12 which stat is needed (0 ATP, 1-2 ATA, 3 TP: rods and wands), +0x13 rank.
        const int DPp = 4, DPower = 6, DAccuracy = 8, DNeed = 0xA, DClasses = 0xC, DNeedStat = 0x12, DRank = 0x13;
        static readonly string[] Ranks = { "", "C", "B", "A", "S" };
        static int U16(byte[] b, int at) { return R.U16(b, at); }       // MongoDB's writer takes int, not ushort
        static readonly string[] NeedStats = { "ATP", "ATA", "ATA", "TP" };
        static readonly string[] Hands = { "both hands", "right hand", "left hand" };

        /// <summary>The class names in job order, from the game's own text (PlayerText 37-46); jobs 10-14 are AOTI's (added 2026-12-22: AOTI 360's
        /// PlayerText names them, and tools/pc_items.py text_lines writes them over the beta's 'no data' lines 47-51); 15 is Clad 6's own (sheets/new_class.json, line 52, added 2026-12-26).</summary>
        public static readonly string[] JobNames = { "Hunter", "Ranger", "Force", "Fighgunner", "Guntecher", "Wartecher", "Fortefighter", "Fortegunner", "Fortetecher", "Protranser",
                                                     "Acrofighter", "Acrotecher", "Fighmaster", "Gunmaster", "Masterforce", NewClassRow.Name };

        /// <summary>
        /// Everything the game knows about one item in a bag, for the player's MongoDB document (added 2026-11-11: "all of the data of the weapons in
        /// a person's inventory needs to be in mongo"): name, category and type, rank, price; a weapon's PP now and full, power (ATP, or TP for rods
        /// and wands), accuracy, the stat it needs, its hand and which classes can wield it (weapon_ranks); a medicine's heal. The beta's text files
        /// hold no item descriptions, so "description" is written from those numbers. Written at every save, never read back.
        /// </summary>
        public static Dictionary<string, object> Describe(BagItem item, Character c = null)
        {
            uint code = (uint)item.Code;
            var d = DetailData(code);
            var cat = Shops.Catalog.FirstOrDefault(x => x.Code == code) ?? Shops.Catalog.FirstOrDefault(x => (x.Code & VariantMask) == (code & VariantMask));
            string folder = cat?.Folder ?? "";
            int dash = folder.IndexOf(" - ");
            string category = dash < 0 ? folder : folder.Substring(0, dash), type = dash < 0 ? folder : folder.Substring(dash + 3);
            int rank = d[DRank];
            var o = new Dictionary<string, object> { { "item", code.ToString("x8") }, { "name", item.Name }, { "category", category }, { "type", type },
                { "rank", rank < Ranks.Length ? Ranks[rank] : rank.ToString() }, { "price", cat?.Price ?? 0 }, { "sell", cat?.Sell ?? 0 } };
            var words = new List<string> { item.Name + (type.Length > 0 ? ": " + type.TrimEnd('s').ToLowerInvariant() : "") + (rank > 0 && rank < Ranks.Length ? ", rank " + Ranks[rank] : "") + "." };
            if (item.Type == WeaponType)
            {
                int family = (int)(code >> 16 & 0xFF), need = d[DNeedStat];
                string power = need == 3 ? "tp" : "atp", needs = need < NeedStats.Length ? NeedStats[need] : "stat " + need;
                int ppFull = PpFull(item);
                o["ppNow"] = Math.Max(0, ppFull - item.PpUsed);
                o["ppMax"] = ppFull;
                o["ppSecondsToFill"] = DetailOf(code)?.PpSeconds ?? 0;
                o["atp"] = power == "atp" ? U16(d, DPower) : 0;
                o["tp"] = power == "tp" ? U16(d, DPower) : 0;
                o["acc"] = U16(d, DAccuracy);
                o["requires"] = new Dictionary<string, object> { { "stat", needs }, { "amount", U16(d, DNeed) } };
                int hand = Hand(code);
                o["hand"] = hand < Hands.Length ? Hands[hand] : hand.ToString();
                var who = new List<object>();
                for (int job = 0; job < Zones.WeaponRanks.Length && job < JobNames.Length; job++)
                    if (DetailOf(code) != null && CanWield(code, job)) who.Add(JobNames[job]);      // the same check as the type clerk's and the login note's (added 2026-12-22)
                o["usableBy"] = who;
                var technics = item.Technics.Select(v => v > 0xFFFF ? ArtOf((uint)v) : TechnicOf(c, v)).ToList();
                if (technics.Any(x => x != null))
                {
                    o["technics"] = technics.Select(x => (object)(x?.Name ?? "")).ToList();
                    words.Add((technics.Any(x => x != null && !x.Technic) ? "Linked art: " : "Technics set: ") + string.Join(", ", technics.Select((x, b) => x == null ? null : x.Name + (x.Technic ? " (button " + (b + 1) + ")" : "")).Where(x => x != null)) + ".");
                }
                words.Add(ppFull + " PP, " + power.ToUpperInvariant() + " " + U16(d, DPower) + (U16(d, DAccuracy) > 0 ? ", ACC " + U16(d, DAccuracy) : "") + ". Needs " + U16(d, DNeed) + " " + needs + ".");
                words.Add(who.Count > 0 ? "Usable by " + string.Join(", ", who) + "." : "No class can wield it.");
            }
            else if (item.Type == ConsumableType)
            {
                var heal = Zones.Consumables.FirstOrDefault(x => x.Code == code);
                if (heal != null)
                {
                    if (heal.Heal > 0) o["heals"] = heal.Percent ? heal.Heal + "%" : heal.Heal + " HP";
                    o["revives"] = heal.Revive;
                    words.Add(UsedItems.Words(heal));      // what it does by its own row (2026-12-26)
                }
                o["stackMax"] = StackMax(code);
            }
            else if (item.Type == LineType || item.Type == UnitType)
            {
                o["classBits"] = U16(d, DClasses).ToString("x4");
                o["grind"] = item.Grind;
                o["grindAtp"] = GrindAtp(item);
                o["grindMax"] = MaxGrind(item);
            }
            if (cat != null && cat.Sell > 0) words.Add("Sells for " + cat.Sell + " Meseta.");
            o["description"] = string.Join(" ", words);
            return o;
        }

        /// <summary>The 0x48 bytes of 0106: the name, the class, and the details.</summary>
        public static byte[] FullDetail(uint code, string name, int element = 0, int elementPercent = 0)
        {
            var b = new byte[FullDetailBytes];
            W.Utf16(b, 0, name, DetailNameBytes);
            b[DetailTypeAt] = (byte)(code >> 24);
            W.Bytes(b, DetailDataAt, DetailData(code), DetailBytes);
            if (element > 0) { b[DetailDataAt + DElementAt] = (byte)element; b[DetailDataAt + DElementPercentAt] = (byte)Math.Min(MaxElementPercent, elementPercent); }      // a synthesized one's own
            return b;
        }

        /// <summary>The tail of 0A06: one id per item, in bag order.</summary>
        public static byte[] Ids(Character c)
        {
            FillIfNew(c);
            var b = new byte[BagIds.IdsSize];
            for (int i = 0; i < c.Items.Count; i++) W.U32(b, i * 4, (uint)c.Items[i].Id);
            return b;
        }

        /// <summary>The 0x20 bytes the game knows one item by.</summary>
        /// <summary>A whole item as the game holds it (its tail with PP, grind and art), for putting back one the game dropped (Lobby.PutBack).</summary>
        public static byte[] HeldBlock(Character c, BagItem item)
        {
            var b = ItemBlock((uint)item.Id, (uint)item.Code, item.Count, c);
            W.Bytes(b, TailAt, Tail((uint)item.Code, item.PpUsed, c, item), TailBytes);
            return b;
        }

        /// <summary>The palette rows an item sits on, one bit a row (the bag's palette mark).</summary>
        public static byte PaletteRowsOf(Character c, uint id) => c.Palette.Length > 0 ? PaletteMark(System.Convert.FromBase64String(c.Palette), id) : (byte)0;

        public static byte[] ItemBlock(uint id, uint code, int count, Character c = null)
        {
            var b = new byte[ItemBytes];
            W.U32(b, 0, id);
            W.U32Be(b, 4, code);
            W.U32(b, 8, (uint)count);
            W.Bytes(b, TailAt, Tail(code, 0, c), TailBytes);
            return b;
        }

        /// <summary>An item arrives: on an existing stack when it can, under its own id otherwise (for a medicine only when it has none yet). Returns false when there's no room.</summary>
        public static bool Add(Character c, uint id, uint code, string name, int count, out BagItem into)
        {
            int type = (int)(code >> 24);
            int limit = StackMax(code);
            if (count > limit) { into = null; return false; }
            into = limit > 1 ? c.Items.FirstOrDefault(i => i.Code == code && i.Count + count <= limit) : null;
            if (into == null && limit > 1 && !NewStack(code) && c.Items.Any(i => i.Code == code)) return false;    // a medicine stops at its limit: no second stack
            if (into != null)
            {
                into.Count += count;
                return true;
            }
            if (c.Items.Count >= MaxItems - Lent(c)) return false;
            into = new BagItem { Id = id, Code = code, Count = count, Type = type, Name = name };
            c.Items.Add(into);
            return true;
        }

        /// <summary>A character's fighting numbers with what they have on, as the status screen shows them. The game names the weapon each hit came from; otherwise it's what's in hand.</summary>
        public static Combat.Stats StatsOf(Character c, uint weaponId)
        {
            const int AttackAt = 6, AccuracyAt = 8, DefenceAt = 6, EvasionAt = 0xA;
            const int StatAtp = 0, StatDfp = 1, StatAta = 2, StatEvp = 3, StatSta = 4, StatLuck = 5, StatMst = 7, MentalAt = 8, Percent = 100;
            var row = NumbersOf(c);
            var artWeapon = c.Items.FirstOrDefault(i => (weaponId & ArtHit) != 0 && (uint)i.Id == (weaponId & ~ArtHit) && i.Type == WeaponType);
            var weapon = artWeapon ?? c.Items.FirstOrDefault(i => (uint)i.Id == weaponId && i.Type == WeaponType) ?? c.Items.FirstOrDefault(i => i.Equipped != 0 && i.Type == WeaponType);
            var line = c.Items.FirstOrDefault(i => i.Equipped != 0 && i.Type == LineType);
            var w = DetailData((uint)(weapon?.Code ?? 0));
            var l = DetailData((uint)(line?.Code ?? 0));
            var shot = Zones.Bullets.FirstOrDefault(x => x.Family == (int)((uint)(weapon?.Code ?? 0) >> 16 & 0xFF) && weapon.Type == WeaponType);
            var set = weapon == null ? null : SetOn(c, (uint)weapon.Code, weapon);
            var known = artWeapon != null || set != null && ArtOf(set.Code).Bullet ? set : null;      // a skill on an art hit; a bullet on every shot of its gun
            var artRow = known == null ? null : ArtRow(ArtOf(known.Code), UsableLevel(c, known));
            int? artAttack = artRow == null ? (int?)null : R.U16(artRow, 0), artAccuracy = artRow == null ? (int?)null : R.U16(artRow, 2);
            return new Combat.Stats { Atp = (row.Stats[StatAtp] + R.U16(w, AttackAt) + (weapon == null ? 0 : GrindAtp(weapon))) * (artAttack ?? shot?.AttackPercent ?? Percent) / Percent,
                Ata = (row.Stats[StatAta] + R.U16(w, AccuracyAt)) * (artAccuracy ?? shot?.AccuracyPercent ?? Percent) / Percent,
                Dfp = row.Stats[StatDfp] + R.U16(l, DefenceAt), Evp = row.Stats[StatEvp] + R.U16(l, EvasionAt), Luck = row.Stats[StatLuck],
                Mst = row.Stats[StatMst] + R.U16(l, MentalAt), Sta = row.Stats[StatSta],      // against a creature's technics and ailments (added 2026-12-26); Sega's leaves armour out of the STA (823D542C)
                // the weapon's element in a hit it makes (sheets/elements.json; its % with what critical grinds added): only when the hit names a weapon,
                // so a player being hit has none and enemy hits on players stay as they were
                Element = weaponId == 0 || weapon == null ? 0 : ElementByte(weapon), ElementPercent = weaponId == 0 || weapon == null ? 0 : ElementPercent(weapon) };
        }

        /// <summary>
        /// What the weapon a hit names may give a creature, and how far its art is learned (from 1); null: nothing. As the game sorts it (823D4EB0): a rod or wand by the technic just cast, a gun by its
        /// bullet, anything else by the weapon itself, a skill art too (added 2026-12-26).
        /// </summary>
        public static Zones.PlayerAilment AilmentOf(Character c, uint weaponId, Zones.PhotonArt cast, int castLevel, out int artLevel)
        {
            const uint Named = 0x1FFFFFFF;      // the bits above say which step of an art it was
            artLevel = 1;
            var weapon = weaponId == uint.MaxValue ? null : c.Items.FirstOrDefault(i => (uint)i.Id == (weaponId & Named) && i.Type == WeaponType);
            if (weapon == null) return null;
            uint code = (uint)weapon.Code;
            byte kind = ShotKind(code);
            if (kind == TechKind)
            {
                if (cast == null || !cast.Technic) return null;
                code = cast.Code;
                artLevel = castLevel > 0 ? castLevel : TechnicLevel(c, cast);
            }
            else if (kind != MeleeKind)
            {
                var set = SetOn(c, code, weapon);
                if (set == null || !ArtOf(set.Code).Bullet) return null;      // a plain shot gives nothing
                code = (uint)set.Code & ArtCodeMask;
                artLevel = UsableLevel(c, set);
            }
            Zones.PlayerAilment row;
            return Zones.PlayerAilments.TryGetValue(code, out row) ? row : null;
        }

        /// <summary>
        /// What a hit does to the creature it hurts, as an attack's flags have it (EnemyHits.Reaction), sorted as AilmentOf sorts it (added 2026-12-26: "Yes, like Sega"). A shot and a technic: their row's
        /// (player_reactions.json; beta: the beta's numbers instead of AOTI's). A blow, a skill art and a fist: sent, what the player's own game sent with the hit, read from the move's timing (823D5034).
        /// </summary>
        public static uint ReactionOf(Character c, uint weaponId, uint sent, Zones.PhotonArt cast, int castLevel, bool beta)
        {
            const uint Named = 0x1FFFFFFF, PlainShot = 0x01000000;
            const uint Sends = EnemyHits.ReactionMask | EnemyHits.StrengthMask;
            var weapon = weaponId == uint.MaxValue ? null : c.Items.FirstOrDefault(i => (uint)i.Id == (weaponId & Named) && i.Type == WeaponType);
            uint code = (uint)(weapon?.Code ?? 0);
            int kind = weapon == null ? MeleeKind : ShotKind(code);
            int artLevel = 1;
            if (kind == MeleeKind) return sent & Sends;
            if (kind == TechKind)
            {
                if (cast == null || !cast.Technic) return sent & Sends;      // struck with the rod itself
                code = cast.Code;
                artLevel = castLevel > 0 ? castLevel : TechnicLevel(c, cast);
            }
            else
            {
                var set = SetOn(c, code, weapon);
                bool shot = set != null && ArtOf(set.Code).Bullet;
                if (shot) artLevel = UsableLevel(c, set);
                code = shot ? (uint)set.Code & ArtCodeMask : PlainShot | code & 0xFF0000;
            }
            return ReactionRow(code, artLevel, beta);
        }

        /// <summary>The reaction of a bullet's, a technic's, a trap's or a plain shot's own row at an art level, as an attack's flags have it; 0: a flinch and no more.</summary>
        public static uint ReactionRow(uint code, int artLevel, bool beta)
        {
            const int Twitches = 1, Falls = 3, Launched = 4, Thrown = 5;      // 823ABAC8
            int[][] row;
            if (!Zones.PlayerReactions.TryGetValue(code, out row)) return 0;
            var does = row[beta ? 1 : 0];
            switch (does[Math.Max(0, Math.Min((artLevel - 1) / LevelsATier, does.Length - 1))])
            {
                case Twitches: return 0x10;
                case Falls: return 0x20;
                case Launched: return 0x30;
                case Thrown: return 0x40;
                default: return 0;
            }
        }

        /// <summary>A weapon's element as the game meets it in a hit: its tail +8 number (1-6) through sheets/elements.json; 0 for none.</summary>
        public static int ElementByte(BagItem item)
        {
            int number = item.Element > 0 ? item.Element : Hex(DetailOf((uint)item.Code)?.Tail, TailBytes)[ElementAt];      // its own (synthesis) else its table's
            return Zones.ElementBytes.TryGetValue(number, out int b) ? b : 0;
        }
    }
}
