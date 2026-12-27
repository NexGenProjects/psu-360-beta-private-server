using System;
using System.Linq;
using PsuServer.Generated;

namespace PsuServer.Data
{
    /// <summary>
    /// What a used item (type 03) does to the one it lands on, by the item's own row (added 2026-12-26: "some of the items from the full game arent fully implemented such as the koltova juice").
    /// As Sega's own server works it out (823A8A08, then 823AB818): an amount above 0 heals, one below 0 hurts, whatever else the row says; a reviving item works only on the fallen; the rest is an
    /// ailment, a boost or a cure. sheets/consumables.json holds the rows; damage_rules used_items 0 puts back what was before: only the five healing ones do anything.
    /// </summary>
    public static class UsedItems
    {
        public const uint StandsUp = 0x40000, Cured = 0x80000, Raised = 0x1000000;      // the result's status word (823AB1D8, 823AB0D0): the game shows 40000 as a revival, 80000 as a recovery (82233CA0)
        public const uint ScapeDoll = 0x03010900;
        const uint Hurts = 0x45200, HurtsBy = 0x5200, Heals = 0x1400, Revives = 0x800, Full = 0x20000, Boosts = 0x2400, Ails = 0x2200;      // the attack's flags in 0E07 (823A8A08, 823ABB20)
        const int PlainLuck = 100, Percent = 100;      // an item has no luck of its own: 823ABA18 sets 100, so its ailment takes at the base chance less STA

        static readonly (uint Bits, string Word)[] Gives = { (Ailments.Burn, "burning"), (Ailments.Poison, "poison"), (Ailments.Infection, "infection"), (Ailments.Shock, "shock"), (Ailments.Silence, "silence"), (Ailments.Freeze, "freezing"),
            (Ailments.Sleep, "sleep"), (Ailments.Stun, "stun"), (Ailments.Confusion, "confusion"), (Ailments.AllUp, "every stat"), (0x80000, "ATP"), (0x100000, "DFP"), (0x200000, "TP and MST"), (0x400000, "ATA and EVP") };

        /// <summary>What an item does, in a plain sentence, for the inventory lists of the server's own pages.</summary>
        public static string Words(Zones.Consumable row)
        {
            string much = Math.Abs(row.Heal) + (row.Percent ? "% of the full HP" : " HP"), given = string.Join(" and ", Gives.Where(g => (row.Ailment & g.Bits) != 0).Select(g => g.Word));
            var said = new System.Collections.Generic.List<string>();
            if (row.Code == ScapeDoll) said.Add("Works by itself: raises its owner when they fall, with full HP");
            else if (row.Revive) said.Add("Raises fallen allies near by, with " + much);
            else if (row.Heal != 0) said.Add((row.Heal > 0 ? "Restores " : "Takes ") + much);
            if (row.Cures && !row.Revive) said.Add("Cures every ailment and lowered stat");
            if ((row.Ailment & Ailments.Ups) != 0) said.Add("Boosts " + given + " for a while" + ((row.Ailment & Ailments.Draining) != 0 ? ", but drains HP" : ""));
            else if (row.Ailment != 0) said.Add("May cause " + given);
            if (row.Near && !row.Revive) said.Add("Allies near by too");
            return string.Join(". ", said) + ".";
        }

        public static bool On(Combat.Copy c) => c.Rule("used_items") != 0;

        public static Combat.Outcome Use(Combat.Copy c, uint code, int hp, int max, bool onSelf)
        {
            var o = new Combat.Outcome();
            var row = c.Consumables.FirstOrDefault(r => r.Code == code);
            if (row == null) return o;
            if (!On(c)) { if (row.HealsHp) o.Healed = Combat.Healed(c, code, hp, max); return o; }
            if (row.Heal < 0 || row.Ailment != 0) if (!row.Near && !onSelf) return o;      // meant for the one who uses it: never on another
            int amount = row.Percent ? (int)((long)max * Math.Abs(row.Heal) / Percent) : Math.Abs(row.Heal);
            if (row.Revive)
            {
                if (hp != 0) return o;
                o.Healed = Math.Min(amount, max); o.StandsUp = true; o.Shows = Heals | Revives | (row.Percent && row.Heal == Percent ? Full : 0);
                return o;
            }
            if (hp == 0) return o;
            if (row.Heal > 0) o.Healed = Math.Min(amount, max - hp);
            else if (row.Heal < 0) { o.Damage = amount; o.Shows = row.Percent ? Hurts : HurtsBy; }      // it can bring them down (823AB410: 823AAF38 leaves 0)
            if (row.Cures) o.Shows |= Boosts;
            if (row.Ailment == 0) return o;
            o.AilLevel = row.Level - 1;
            if ((row.Ailment & Ailments.Ups) != 0) { o.Raises = row.Ailment; o.Shows |= Boosts; }
            else { o.Ailments = row.Ailment; o.AilLuck = PlainLuck; o.Shows |= Ails; }
            return o;
        }
    }
}
