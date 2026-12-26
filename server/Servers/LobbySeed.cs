using System;
using System.Collections.Generic;
using System.Linq;
using PsuServer.Data;
using PsuServer.Generated;
using PsuServer.Net;

namespace PsuServer.Servers
{
    /// <summary>
    /// A tool lent for one mission (added 2026-12-25). It is in the game's bag alone: the character's own items never hold it, so nothing that sells, stores, trades, drops, feeds, grinds or
    /// saves can find it, and a lost line or a stopped server leaves nothing behind.
    /// </summary>
    public sealed class LentTool
    {
        public uint Id, Code;
        public string Name = "";
        public bool InHand;
        public List<long> Worn = new List<long>();      // what was in the player's hands before the tool
    }

    /// <summary>
    /// SEED cores (0x36, TObjSeedCore) and SEED flowers (0x34, TObjSeedFlower), and the photon eraser that makes the cores pure. Added 2026-12-25, a trial in Burning Plains: a mission has them
    /// when its "Set" rows do (MissionSets), and the tool when they name one (loan).
    ///
    /// What the beta's own offline server does (823AED80, 823C9618, 823C9038, 823AF598); the games show everything else by themselves from the mark and the flags:
    ///   0F0A 27  a hidden core seen through goggles: mark 0x10000000, it shows for everybody.
    ///   0E00     a hit with the eraser (item 11 02 00; the game sends class 0, the server makes it 6 from the item: 823A8E10) adds 25 to a core, 10 go with every whole second, never under 0.
    ///            At 100: the core's flags (+0x4C) are raised, mark 0x40000000: pure. The answer carries class 6 at +0x67, which makes the core glow (82129218).
    ///            Pure, any other weapon breaks it: mark 0x80000000 and what +2, +3 name out of the box tables.
    ///            A flower takes hits once all of its +0x2C flags are on (its cores'): at the last (+6) its flags (+0x44) are raised, it drops +8, +9, mark 3.
    ///   The tool hurts nothing: no attack power (823A8E10, 823AB410), and a crate only gives way to classes 1 to 4 (823AE780).
    /// Ground that hurts goes out by a core's flag: LobbyTraps.cs.
    /// </summary>
    public sealed partial class Lobby
    {
        public const int SeedFlower = 52, SeedCore = 54;
        const uint Eraser = 0x11020000, Reflector = 0x11020100, CoreFound = 0x10000000, CorePure = 0x40000000, CoreBroken = 0x80000000, FlowerBroken = 3;
        const int SeenByGoggles = 27, SmallCore = 0, ClassAt = 0x67, SentClassAt = 0x4F, EraserClass = 6;
        const float PerHit = 25, PerSecond = 10, PureAt = 100, SeedReach = 900;

        sealed class SeedState { public float Sum; public DateTime At; public int Hits; public uint Mark; }
        readonly Dictionary<Zones.LobbyObject, SeedState> seeds = new Dictionary<Zones.LobbyObject, SeedState>();
        SeedState SeedOf(Zones.LobbyObject o) { if (!seeds.TryGetValue(o, out var st)) seeds[o] = st = new SeedState(); return st; }

        /// <summary>There by the flags it waits for (+0xC) and those it goes with (+0x1C), and not asleep (a core's +0x3C, all of them). Under gate.</summary>
        bool SeedShown(Zones.LobbyObject o)
        {
            if (!ListHolds(o.Params, 0xC, 0xA, true) || ListHolds(o.Params, 0x1C, 0xB, false)) return false;
            var sleeps = o.Type == SeedCore ? FlagList(o.Params, 0x3C, 8) : new List<int>();
            return sleeps.Count == 0 || !sleeps.All(f => flags.Contains(f));
        }

        /// <summary>More of an object's mark, for everyone here and whoever comes later (1213, 1212).</summary>
        void SeedMark(Zones.LobbyObject o, uint more)
        {
            List<Session> all;
            uint mark;
            int word;
            lock (gate)
            {
                SeedOf(o).Mark |= more;
                if (named == null || !named.Words.TryGetValue(o, out word) || word >= ZoneFiles.Marks) return;
                BitConverter.GetBytes(mark = BitConverter.ToUInt32(marks, word * 4) | more).CopyTo(marks, word * 4);
                all = players.ToList();
            }
            foreach (var x in all) x.Conn.Send(ObjectMark.Build(x.Lid, x.Gid, (ushort)word, mark));
        }

        /// <summary>A block left empty starts again with other words (RenamePlay): what was found, pure and broken stays so. Under gate.</summary>
        void SeedsReopened()
        {
            foreach (var kv in seeds)
                if (kv.Value.Mark != 0 && named != null && named.Words.TryGetValue(kv.Key, out int word) && word < ZoneFiles.Marks)
                    BitConverter.GetBytes(BitConverter.ToUInt32(marks, word * 4) | kv.Value.Mark).CopyTo(marks, word * 4);
        }

        /// <summary>0F0A from a core or flower: 27 = seen through goggles. Its 20 (a core turned pure) is what the server said already.</summary>
        public void SeedSays(Session s, int type, byte[] p)
        {
            if (type != SeedCore || ObjectEvent.Action(p) != SeenByGoggles) return;
            Zones.LobbyObject o;
            lock (gate)
            {
                o = named != null && named.Numbers.TryGetValue(R.U16(p, IdNumberAt), out var by) && by.Type == type ? by : null;
                if (o == null || !players.Contains(s) || s.Character == null || Far(s.Character, o) > SeedReach || !SeedShown(o) || (SeedOf(o).Mark & CoreFound) != 0) return;
            }
            Log.Info(s.Character.Name + " finds SEED core " + o.Id);
            SeedMark(o, CoreFound);
        }

        /// <summary>
        /// A hit that is none of the usual ones: with a lent tool, whatever it lands on, or on a SEED core or flower, whatever it was made with. It is answered here. False: any other hit, which goes on as before.
        /// </summary>
        bool SeedHit(Session s, byte[] p, int at, byte[] results, int to, List<Action> landed)
        {
            uint from = R.U32(p, at + 0xC), target = R.U32(p, at + 0x10), weapon = R.U32(p, at + HitWeaponAt), code = 0;
            Zones.LobbyObject o;
            lock (gate)
            {
                o = named != null && named.Handles.TryGetValue(target, out var by) && (by.Type == SeedCore || by.Type == SeedFlower) ? by : null;
                var lent = players.Select(x => x.Loan).FirstOrDefault(x => x != null && x.Id == weapon);
                if (lent != null) code = lent.Code;
            }
            bool tool = code != 0;
            if (!tool && o == null) return false;
            var a = FighterFor(from);
            results[to] = 1;
            W.U32(results, to + 0x14, from);
            W.U32(results, to + 0x18, target);
            W.U32(results, to + 0x2C, (uint)Math.Max(0, a?.Hp ?? 1));
            W.U32(results, to + 0x3C, o != null ? 1u : (uint)Math.Max(0, FighterFor(target)?.Hp ?? 1));      // as it was: the tool hurts and heals nobody
            Buffer.BlockCopy(p, at + 0x2C, results, to + 0x44, 0x10);
            Buffer.BlockCopy(p, at + 0x3C, results, to + HitFlagsAt, 0x14);
            if (o == null || s.Character == null || a != null && a.Enemy.Length > 0) return true;
            float far = Far(s.Character, o);
            if (far > SeedReach) { Log.Info("SEED " + o.Id + ": a hit from " + (int)far + " away, not counted"); return true; }
            int table = -1, kind = 0;
            uint mark = 0;
            var raise = new List<int>();
            string what = "";
            lock (gate)
            {
                var st = SeedOf(o);
                var b = o.Params;
                if (!SeedShown(o)) return true;
                if (o.Type == SeedCore && tool)
                {
                    if (code != Eraser || b[0] != SmallCore || (st.Mark & CorePure) != 0) return true;
                    results[to + ClassAt] = EraserClass;
                    var now = DateTime.UtcNow;
                    if (st.At == default(DateTime)) st.At = now;
                    int whole = (int)(now - st.At).TotalSeconds;
                    st.At = st.At.AddSeconds(whole);
                    st.Sum = Math.Max(0, st.Sum - whole * PerSecond) + PerHit;
                    if (st.Sum >= PureAt) { mark = CoreFound | CorePure; raise = FlagList(b, 0x4C, 8); what = "is pure"; }
                }
                else if (o.Type == SeedCore)
                {
                    if ((st.Mark & CorePure) != 0 && (st.Mark & CoreBroken) == 0) { mark = CoreBroken; table = b[2]; kind = b[3]; what = "is broken"; }
                }
                else if (!tool && st.Mark == 0 && FlagList(b, 0x2C, 12).All(f => flags.Contains(f)) && ++st.Hits >= Math.Max(1, Be16(b, 6)))
                {
                    mark = FlowerBroken; raise = FlagList(b, 0x44, 4); table = b[8]; kind = b[9]; what = "is broken";
                }
                st.Mark |= mark;
            }
            if (mark == 0) return true;
            Log.Info("SEED " + (o.Type == SeedCore ? "core " : "flower ") + o.Id + " " + what + " by " + s.Character.Name + (tool ? "" : " (class " + p[at + SentClassAt] + ")") + (raise.Count > 0 ? ": flags " + string.Join(", ", raise) : ""));
            Melty.Pass(o.Type == SeedFlower ? "seed-flower" : tool ? "seed-pure" : "seed-core-broken");
            landed.Add(() =>
            {
                SeedMark(o, mark);
                foreach (int f in raise) WorkFlag(f);
                if (table < 0 || table >= 0x80) return;
                foreach (var drop in Loot.RollBox(loot.Box, table, kind, dice))
                {
                    Log.Info("loot: " + o.Id + " dropped " + drop.Name + " x" + drop.Amount);
                    DropItem(drop.Code, drop.Name, drop.Amount, o.X, o.Y, o.Z);
                }
            });
            return true;
        }

        // ---- the lent tool ----

        static string ToolName(uint code) => code == Eraser ? "Photon Eraser" : code == Reflector ? "Photon Reflector" : "Tool";      // ItemGeneralText group 35
        public static int LentPlaces(Character c) => Online().Any(o => o.Character == c && o.Loan != null) ? 1 : 0;

        /// <summary>
        /// Once a player's game has loaded a place: in a mission that lends a tool they get it, anywhere else it goes back, however they left (the last door, the starting door, the menu, a party that
        /// broke up). It goes into the game's bag as a picked-up item does (0106 action 0xB) and out as an item put in the mag does (TakeOffBag); a bag sent anew never has it (SendBag).
        /// </summary>
        public void LoanCheck(Session s)
        {
            uint code = map.Kind == ZoneFiles.MissionKind ? MissionSets.LoanAt(MissionLayouts.Home(map).Id) : 0;
            if (s.Character == null || !s.BagHeld || (s.Loan?.Code ?? 0) == code) return;
            if (s.Loan != null) LoanBack(s);
            if (code == 0) return;
            var c = s.Character;
            string name = ToolName(code);
            if (c.Items.Count >= BagFile.MaxItems)
            {
                Say(s, "Your bag is full, so the " + name + " can't be lent to you.");
                Log.Info(c.Name + "'s bag is full: no " + name);
                return;
            }
            var taken = BagFile.TakenElsewhere(c);
            long id = BagFile.LastItemId;      // from the top down, so the character's own numbering stays as it is
            while (id > BagFile.FirstItemId && (taken.Contains(id) || c.Items.Any(i => i.Id == id))) id--;
            s.Loan = new LentTool { Id = (uint)id, Code = code, Name = name };
            int row = FreeRow(c);      // +0x37: the row of the item palette the game puts it on, one bit a row (82237888 -> 823DD168); none: nothing of the player's is pushed off theirs
            s.Conn.Send(ItemPickReply.Build(s.Lid, s.Gid, s.Gid, s.Lid, 0, ActToBag, PickOne, (byte)(row < 0 ? 0 : 1 << row), BagFile.ItemBlock((uint)id, code, 1), BagFile.FullDetail(code, name)));
            Say(s, "The " + name + " is lent to you for this mission.");
            Say(s, row < 0 ? "Put it on your item palette to take it in hand." : "It is on your item palette, row " + (row + 1) + ".");
            Log.Info(c.Name + " is lent the " + name + " (" + id.ToString("X") + (row < 0 ? ", no free palette row" : ", palette row " + (row + 1)) + ")");
            Melty.Pass("tool-lent");
        }

        /// <summary>The first row of the item palette with nothing of the bag on it, 0 to 5; -1: none.</summary>
        static int FreeRow(Character c)
        {
            var was = c.Palette.Length > 0 ? Convert.FromBase64String(c.Palette) : new byte[PaletteItemBytes];
            int at = was.Length - PaletteItemBytes;
            for (int row = 0; at >= 0 && row < PaletteItemBytes / 4; row++)
            {
                uint code = R.U32Be(was, at + row * 4);
                if (!c.Items.Any(i => (uint)i.Code == code)) return row;
            }
            return -1;
        }
        const int PaletteItemBytes = PaletteSet.ItemsSize;

        void LoanBack(Session s)
        {
            var lent = s.Loan;
            var c = s.Character;
            s.Loan = null;
            if (lent.InHand) SendLent(s, s, ActUnequip, lent, SlotOf(s));      // out of the hands first
            TakeOffBag(s, lent.Id, 1);
            OwnInHand(c, lent);
            if (lent.InHand)      // the player's own weapons again, to their own game, which has nothing in hand now
                for (int slot = 0; slot < c.Items.Count; slot++)
                    if (c.Items[slot].Equipped != 0 && c.Items[slot].Type == BagFile.WeaponType)
                        s.Conn.Send(ItemActionReply.Build(s.Lid, s.Gid, s.Gid, s.Lid, (byte)slot, ActEquip, (byte)((uint)c.Items[slot].Code >> 24), 0, (uint)c.Items[slot].Id, BagFile.EquipData((uint)c.Items[slot].Code)));
            storage.Save(s.Account);
            Log.Info(c.Name + " gives the " + lent.Name + " back");
            Melty.Pass("tool-back");
        }

        /// <summary>What was in the player's hands before the tool is theirs again, if nothing else is.</summary>
        static void OwnInHand(Character c, LentTool lent)
        {
            if (lent == null || c.Items.Any(i => i.Equipped != 0 && i.Type == BagFile.WeaponType)) return;
            foreach (var i in c.Items.Where(i => i.Type == BagFile.WeaponType && lent.Worn.Contains(i.Id))) i.Equipped = 1;
        }

        static byte SlotOf(Session owner) => (byte)Math.Min(BagFile.MaxItems - 1, owner.Character.Items.Count);

        /// <summary>The tool into or out of its owner's hands, for one player's game.</summary>
        static void SendLent(Session owner, Session receiver, byte action, LentTool lent, byte slot)
        {
            var reply = ItemActionReply.Build(receiver.Lid, receiver.Gid, owner.Gid, owner.Lid, slot, action, action == ActEquip ? (byte)(lent.Code >> 24) : (byte)0, 0, lent.Id, new byte[BagFile.EquipBytes]);
            if (action == ActEquip && receiver != owner) reply = RemoteEquipReply(reply, lent.Code);
            receiver.Conn.Send(reply);
        }

        /// <summary>
        /// 0105 while a tool is lent. For the tool itself: into the hand and out of it (the game acts when it hears it back, as with a weapon; a tool takes both hands, 823D8A38); any other wish is
        /// answered and does nothing. For the player's own things it only notes what is in their hands, so that it is there again once the tool is gone.
        /// </summary>
        bool LoanUse(Session s, byte[] p)
        {
            var lent = s.Loan;
            if (lent == null) return false;
            var worn = s.Character.Items.Where(i => i.Equipped != 0 && i.Type == BagFile.WeaponType).Select(i => i.Id).ToList();
            if (worn.Count > 0) lent.Worn = worn;
            byte action = ItemAction.Action(p);
            if (ItemAction.ItemId(p) != lent.Id)
            {
                if (action == ActEquip && Held(s, p)?.Type == BagFile.WeaponType) lent.InHand = false;
                return false;
            }
            if (action == ActDrop) return false;      // the way of a thing the bag doesn't have: nothing is dropped
            if (action == ActEquip || action == ActUnequip)
            {
                lent.InHand = action == ActEquip;
                List<Session> all;
                lock (gate) all = players.ToList();
                foreach (var o in all) SendLent(s, o, action, lent, ItemAction.Slot(p));
                Log.Info(s.Character.Name + (lent.InHand ? " takes the " + lent.Name + " in hand" : " puts the " + lent.Name + " away"));
                return true;
            }
            s.Conn.Send(ItemActionReply.Build(s.Lid, s.Gid, s.Gid, s.Lid, ItemAction.Slot(p), action, ItemAction.Arg(p), ItemAction.Arg2(p), lent.Id, new byte[BagFile.EquipBytes]));
            Log.Info(s.Character.Name + " item action " + action + " on the " + lent.Name + ": nothing done");
            return true;
        }

        /// <summary>The item palette a game saves, without a lent tool on it: the row gets back what the saved palette had there.</summary>
        public static byte[] WithoutLent(Character c, byte[] rows)
        {
            rows = (byte[])rows.Clone();
            var was = c.Palette.Length > 0 ? Convert.FromBase64String(c.Palette) : new byte[0];
            int at = was.Length - rows.Length;      // the item rows are the palette's last list
            for (int i = 0; i + 4 <= rows.Length; i += 4)
            {
                uint code = R.U32Be(rows, i);
                if (code != Eraser && code != Reflector) continue;
                uint old = at >= 0 ? R.U32Be(was, at + i) : 0;
                bool there = old == Eraser || old == Reflector || Enumerable.Range(0, rows.Length / 4).Any(r => R.U32Be(rows, r * 4) == old);
                W.U32Be(rows, i, there ? 0 : old);
            }
            return rows;
        }
    }
}
