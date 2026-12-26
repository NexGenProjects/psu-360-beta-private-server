using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using PsuServer.Data;
using PsuServer.Generated;

namespace MissionImporter
{
    /// <summary>Something placed in a block: where it stands. The sky view draws and moves these.</summary>
    public abstract class Placed
    {
        [Category("Where"), Description("Which block of the mission it is in (1 = the first).")] public int Block { get; set; } = 1;
        [Category("Where")] public float X { get; set; }
        [Category("Where"), Description("Height. Set from the floor under the spot you clicked.")] public float Y { get; set; }
        [Category("Where")] public float Z { get; set; }
        [Category("Where"), Description("The way it faces, in degrees (0 = toward +Z).")] public float Facing { get; set; }
        [Category("Where"), Description("When true, XYZ coordinates are locked to avoid moving this object by mistake when clicking it.")] public bool Locked { get; set; }
        [Browsable(false)] public abstract string Label { get; }
        public override string ToString() => Label;
    }
    public sealed class EnemyKind
    {
        public string Enemy { get; set; } = "";
        public int Count { get; set; } = 1;
        /// <summary>Its element, one of MissionData.ElementNames: the same enemy in that colour, where it has one (server/Data/SpawnFields.cs). Empty: its own (added 2026-12-23).</summary>
        public string Element { get; set; } = "";
        /// <summary>Added to the rank's creature level for these enemies (0 = the rank's own; added 2026-12-23).</summary>
        public int Level { get; set; }
        /// <summary>In waves: this row comes out with the row above, in the same wave (added 2026-12-23).</summary>
        public bool With { get; set; }
        public EnemyKind Copy() => (EnemyKind)MemberwiseClone();
        public override string ToString() => Count + " " + (Element.Length > 0 ? Element + " " : "") + Enemy + (Level != 0 ? " " + Level.ToString("+0;-0") : "");
    }
    public sealed class EnemyGroup : Placed
    {
        [Category("Enemy group"), Description("A short name for this fight.")] public string Id { get; set; } = "";
        [Category("Enemy group"), Description("How close a player comes before these enemies wake up (game units; the corridors use 170-220).")] public float Wake { get; set; } = 200;
        [Category("Enemy group"), Description("How far these enemies may walk from their spot (game units).")] public float Walk { get; set; } = 200;
        [Category("Enemy group"), Description("The id of a box in this block: these enemies come out when it is broken. Empty: they are there from the start.")] public string FromBox { get; set; } = "";
        [Browsable(false)] public List<EnemyKind> Enemies { get; set; } = new List<EnemyKind>();
        /// <summary>Sequencing (the checkbox above the group's enemies), in the way SequenceMode picks (added 2026-12-01: 'we do want a wave system and we want a 1 by 1 system both').</summary>
        [Browsable(false)] public bool Sequencing { get; set; }
        /// <summary>OneAtATime: one enemy out at a time, the next once the last falls (saved as sequencing). Waves: each row of the list is its own wave, all of it at
        /// once, the next row once every enemy of the last is down (saved as waveSequencing and one wave a row, as Akari's Debug editor saves it).</summary>
        [Browsable(false)] public SequencingMode SequenceMode { get; set; }
        /// <summary>The map flags this group raises as its last enemy falls and waits for before it comes out (raisesFlag, waitsFlag; 0: none). Set by the story missions; kept as they are on a save (added 2026-12-23).</summary>
        [Browsable(false)] public int RaisesFlag { get; set; }
        [Browsable(false)] public int WaitsFlag { get; set; }
        /// <summary>What else Sega's story missions say about it (MissionData.StoryKeys), as JSON; kept as it is on a save (added 2026-12-24).</summary>
        [Browsable(false)] public string StoryFlags { get; set; } = "";
        /// <summary>The map's words for it: "one at a time", "N waves", or nothing.</summary>
        [Browsable(false)] public string SequenceLabel => !Sequencing ? "" : SequenceMode == SequencingMode.Waves ? ", " + Waves.Count + (Waves.Count == 1 ? " wave" : " waves") : ", one at a time";
        /// <summary>The rows as waves: one a row, a row marked With in the wave of the row above (added 2026-12-23).</summary>
        [Browsable(false), ScriptIgnore] public List<List<EnemyKind>> Waves
        {
            get
            {
                var waves = new List<List<EnemyKind>>();
                foreach (var e in Enemies) { if (!e.With || waves.Count == 0) waves.Add(new List<EnemyKind>()); waves.Last().Add(e); }
                return waves;
            }
        }
        [Category("Enemy group"), Description("Who is in this group (edit them in the list below the map)."), ReadOnly(true)]
        public string Who => Enemies.Count == 0 ? "(none yet)" : string.Join(", ", Enemies);
        public override string Label => "Enemies " + Id + " (" + Who + ")";
    }
    public sealed class BoxSpot : Placed
    {
        [Category("Box"), Description("A short name for this box.")] public string Id { get; set; } = "";
        [Category("Box"), Description("Which of the map's box models: the list is this map's own (Map > This map's objects)."), TypeConverter(typeof(BoxModelChoice))] public int Model { get; set; } = 10;
        [Category("Box"), Description("Hits to break it.")] public int Hits { get; set; } = 1;
        [Category("Box"), Description("The box drop table it rolls.")] public int DropTable { get; set; }
        [Category("Box"), Description("Its box type, 0 or 1: which list of the drop table it rolls (see Drops).")] public int DropType { get; set; }
        [Category("Box"), Description("Its number in the block (768-1023, each different). Given by itself.")] public int Slot { get; set; } = 768;
        /// <summary>When the game shows it (32 = at once; the nest's reward boxes 243 = once De Ragan falls). The server's own boxes keep theirs.</summary>
        [Browsable(false)] public int ShowFlag { get; set; } = 32;
        /// <summary>What else Sega's story missions say about it (MissionData.StoryKeys), as JSON; kept as it is on a save (added 2026-12-24).</summary>
        [Browsable(false)] public string StoryFlags { get; set; } = "";
        public override string Label => "Box " + Id + " (" + MissionData.BoxModelName(Model) + ")";
    }
    public sealed class DoorSpot : Placed
    {
        [Category("Door"), Description("A short name for this door.")] public string Id { get; set; } = "";
        [Category("Door"), Description("next: on to the next block. back: back to the block before. start: block 1's way out (cancels). end: the last block's way out (finishes the mission). door: a door that opens as players come near. warp: a pad that moves players within the block.")]
        public string Kind { get; set; } = "next";
        [Category("Door"), Description("door only: which of the map's door models; the list is this map's own (Map > This map's objects)."), TypeConverter(typeof(DoorModelChoice))] public int Model { get; set; }
        [Category("Arrive"), Description("next / back / warp: where players arrive. Left at 0, 0, 0 for next and back, they arrive at that block's player spawn.")] public float ArriveX { get; set; }
        [Category("Arrive")] public float ArriveY { get; set; }
        [Category("Arrive")] public float ArriveZ { get; set; }
        [Category("Arrive")] public float ArriveFacing { get; set; }
        [Category("Door"), Description("warp only: how close a player steps to use it.")] public float Radius { get; set; } = 20;
        [Category("Door"), Description("end and next: the id of an enemy group in this block, or boss for the boss of its arena. Left empty, the way out is there from the start. With a group, the way out appears only once that group is defeated: a yellow pad comes out where the group stands, and stepping on it finishes the mission or leads on. door: with a group, the door stays shut until that group is defeated.")]
        public string AfterFight { get; set; } = "";
        /// <summary>A next door that takes the players along by itself this many frames (30 a second) after its fight (goesOn; 0: they walk). Set by the story missions; kept on a save (added 2026-12-23).</summary>
        [Browsable(false)] public int GoesOn { get; set; }
        /// <summary>What else Sega's story missions say about it (MissionData.StoryKeys), as JSON; kept as it is on a save (added 2026-12-24).</summary>
        [Browsable(false)] public string StoryFlags { get; set; } = "";
        [Category("Door"), Description("door only: -1 opens for anyone; 0-12: stays shut (red) until a player has the key of that number in this block (place it with Key).")] public int OpensWithKey { get; set; } = -1;
        public override string Label => (Kind == "warp" ? "Warp " : Kind == "door" ? "Door " : "Exit (" + Kind + ") ") + Id + ((Kind == "end" || Kind == "next") && !string.IsNullOrEmpty(AfterFight) ? " (after " + AfterFight + ")" : "");
    }
    /// <summary>
    /// A laser fence with its terminal (added 2026-11-15: drag and drop a laser fence with a terminal, opened with a key at the terminal): the laser wall
    /// runs between post A (where you pressed) and post B (where you let go). A player who took key OpensWithKey of this block walks up to the terminal and
    /// the fence opens. The game's own objects (sheets/laser_fences.json): the corridor maps (Linear Line, sn) have them.
    /// </summary>
    public sealed class FenceSpot : Placed
    {
        public FenceSpot() { Terminal = new TerminalSpot { Fence = this }; End = new FenceEnd { Fence = this }; }
        [Category("Laser fence"), Description("A short name for this fence.")] public string Id { get; set; } = "";
        [Category("Laser fence"), Description("The key (0-12) of this block that opens it at its terminal. Place that key with Key.")] public int OpensWithKey { get; set; }
        [Category("Laser fence"), Description("Which of the map's fence posts: the list is this map's own (0-2 on the corridor maps, 3-5 on Neudaiz's Mizuraki maps)."), TypeConverter(typeof(FenceModelChoice))] public int Model { get; set; }
        [Category("Laser fence"), Description("Which of the map's laser walls: the list is this map's own (0-2 on the corridor maps; 0, 1 and 3 on Neudaiz's Mizuraki maps)."), TypeConverter(typeof(WallModelChoice))] public int Wall { get; set; }
        [Category("Laser fence"), Description("How close a player with the key comes to the terminal for the fence to open.")] public float Reach { get; set; } = 30;
        [Category("Laser fence"), Description("The id of an enemy group in this block: the fence opens once that group is defeated, with no key and no terminal (the full game's fight fences). Empty: it opens with its key at its terminal.")] public string AfterFight { get; set; } = "";      // added 2026-12-21
        [Category("Post B"), Description("The other end of the laser wall. Drag it on the map (Select / move).")] public float EndX { get; set; }
        [Category("Post B")] public float EndY { get; set; }
        [Category("Post B")] public float EndZ { get; set; }
        TerminalSpot terminal; FenceEnd end;
        // the terminal and post B name their fence, so a mission file leaves that way back out (a fence written into itself was "a circular reference": no mission with a
        // laser fence could be exported or shared, 2026-12-25); reading one sets it again here
        [Browsable(false)] public TerminalSpot Terminal { get => terminal; set { terminal = value; if (value != null) value.Fence = this; } }
        [Browsable(false), ScriptIgnore] public FenceEnd End { get => end; set { end = value; if (value != null) value.Fence = this; } }
        [Category("Laser fence"), Description("How long the laser wall is."), ReadOnly(true)] public string Length => Math.Sqrt((EndX - X) * (EndX - X) + (EndZ - Z) * (EndZ - Z)).ToString("0");
        public override string Label => "Laser fence " + Id + " (key " + OpensWithKey + ")";
    }
    /// <summary>
    /// A Map object (added 2026-11-23: 'Add the missing objects as placeable for each map'; 2026-11-24 'setup these to be placeable Checkpoint, Healing pad, PP refill', each its own tool): one of the block map's own checkpoints, healing pads, PP
    /// refills or scenery pieces (sheets/map_objects.json kinds with tool 'object'). The server builds it into the block as the game's own object.
    /// </summary>
    public sealed class ThingSpot : Placed
    {
        [Category("Map object"), Description("A short name for it.")] public string Id { get; set; } = "";
        [Category("Map object"), Description("What it is: checkpoint, heal (healing pad), pp (PP refill) or scenery (grass, bushes, walls, lights, birds)."), TypeConverter(typeof(ThingKindChoice))] public string Kind { get; set; } = "scenery";
        [Category("Map object"), Description("Which of the map's models of its kind: the list is this map's own (Map > This map's objects)."), TypeConverter(typeof(ThingModelChoice))] public int Model { get; set; }
        [Category("Map object"), Description("Scenery only: its size, 1 = as the map's own.")] public float Scale { get; set; } = 1;
        public override string Label
        {
            get
            {
                var k = PsuServer.Generated.Zones.MapObjectKinds.FirstOrDefault(x => x.Id == Kind);
                var name = MapData.Shown?.NameOf(Kind, Model);
                return (k?.Label ?? Kind) + " " + Id + " (" + (name ?? "model " + Model) + ")";
            }
        }
    }
    /// <summary>The Map object kinds (tool 'object') the shown map has.</summary>
    public sealed class ThingKindChoice : StringConverter
    {
        public override bool GetStandardValuesSupported(ITypeDescriptorContext c) => true;
        public override bool GetStandardValuesExclusive(ITypeDescriptorContext c) => true;
        public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext c) =>
            new StandardValuesCollection(PsuServer.Generated.Zones.MapObjectKinds.Where(k => k.Tool == "object" && (MapData.Shown == null || MapData.Shown.ModelsOf(k.Id).Count > 0)).Select(k => k.Id).ToList());
    }
    /// <summary>A Map object's model as a pick-list of its kind on the shown map.</summary>
    public sealed class ThingModelChoice : Int32Converter
    {
        static string KindOf(ITypeDescriptorContext c) => (c?.Instance as ThingSpot)?.Kind ?? "scenery";
        public override bool GetStandardValuesSupported(ITypeDescriptorContext c) => (MapData.Shown?.ModelsOf(KindOf(c)).Count ?? 0) > 0;
        public override bool GetStandardValuesExclusive(ITypeDescriptorContext c) => false;
        public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext c) => new StandardValuesCollection(MapData.Shown?.ModelsOf(KindOf(c)) ?? new List<int>());
        public override object ConvertTo(ITypeDescriptorContext c, CultureInfo culture, object value, Type to)
        {
            if (to == typeof(string) && value is int n) { var name = MapData.Shown?.NameOf(KindOf(c), n); return n.ToString(CultureInfo.InvariantCulture) + (name != null ? "  " + name : ""); }
            return base.ConvertTo(c, culture, value, to);
        }
        public override object ConvertFrom(ITypeDescriptorContext c, CultureInfo culture, object value)
        {
            if (value is string s && int.TryParse(s.Trim().Split(' ')[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) return n;
            return base.ConvertFrom(c, culture, value);
        }
    }
    /// <summary>A laser fence's terminal: where a player with the key uses it. Drag it anywhere in the block.</summary>
    public sealed class TerminalSpot : Placed
    {
        [Browsable(false), ScriptIgnore] public FenceSpot Fence { get; set; }
        [Category("Terminal"), Description("Which of the map's terminals: the list is this map's own (0 on the corridor maps, 1 on Neudaiz's Mizuraki maps)."), TypeConverter(typeof(TerminalModelChoice))] public int Model { get; set; }
        [Category("Terminal"), Description("The laser fence it opens."), ReadOnly(true)] public string Opens => Fence?.Id ?? "";
        public override string Label => "Terminal of " + (Fence?.Id ?? "?");
    }
    /// <summary>
    /// A model number in the property list as a pick-list of the shown map's own models of one kind (map_objects.json, MapData.Things): "4  sk0_door01".
    /// A number the map doesn't have can still be typed (the Check button warns about it).
    /// </summary>
    public class MapModelChoice : Int32Converter
    {
        readonly string kind;
        protected MapModelChoice(string kind) { this.kind = kind; }
        List<int> Models() => MapData.Shown?.ModelsOf(kind) ?? new List<int>();
        public override bool GetStandardValuesSupported(ITypeDescriptorContext c) => Models().Count > 0;
        public override bool GetStandardValuesExclusive(ITypeDescriptorContext c) => false;
        public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext c) => new StandardValuesCollection(Models());
        public override object ConvertTo(ITypeDescriptorContext c, CultureInfo culture, object value, Type to)
        {
            if (to == typeof(string) && value is int n)
            {
                var name = MapData.Shown?.NameOf(kind, n);
                return n.ToString(CultureInfo.InvariantCulture) + (name != null ? "  " + name : MapData.Shown != null && MapData.Shown.Things.Count > 0 ? "  (not on this map)" : "");
            }
            return base.ConvertTo(c, culture, value, to);
        }
        public override object ConvertFrom(ITypeDescriptorContext c, CultureInfo culture, object value)
        {
            if (value is string s)
            {
                var first = s.Trim().Split(' ')[0];
                if (int.TryParse(first, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) return n;
            }
            return base.ConvertFrom(c, culture, value);
        }
    }
    public sealed class BoxModelChoice : MapModelChoice { public BoxModelChoice() : base("box") { } }
    public sealed class DoorModelChoice : MapModelChoice { public DoorModelChoice() : base("door") { } }
    public sealed class FenceModelChoice : MapModelChoice { public FenceModelChoice() : base("fence") { } }
    public sealed class WallModelChoice : MapModelChoice { public WallModelChoice() : base("wall") { } }
    public sealed class TerminalModelChoice : MapModelChoice { public TerminalModelChoice() : base("terminal") { } }
    /// <summary>Post B of a laser fence on the sky view (drag it to change where the wall ends).</summary>
    public sealed class FenceEnd { public FenceSpot Fence; public override string ToString() => "Post B of " + Fence.Id; }
    public enum KeyAppears { WhenItsFightIsDefeated, FromTheStart, WhenItsBoxBreaks }
    public enum SequencingMode { OneAtATime, Waves }
    /// <summary>A key: picked up, it opens the doors of its number in its block (added 2026-11-13: keys that open doors, from an enemy wave or a box).</summary>
    public sealed class KeySpot : Placed
    {
        [Category("Key"), Description("A short name for this key.")] public string Id { get; set; } = "";
        [Category("Key"), Description("Its number, 0-12: it opens this block's doors and laser fences whose Opens with key is this number. Up to 4 keys of a block may share a number: they are pieces of one key, and the door opens once every piece is taken.")] public int Number { get; set; }
        [Category("Key"), Description("When it shows: after an enemy group is defeated (Fight), lying there from the start, or when a box is broken (Box).")] public KeyAppears Appears { get; set; } = KeyAppears.WhenItsFightIsDefeated;
        [Category("Key"), Description("When its fight is defeated: the id of that enemy group in this block.")] public string Fight { get; set; } = "";
        [Category("Key"), Description("When its box breaks: the id of that box in this block. It comes out where you place the key, so put it by the box.")] public string Box { get; set; } = "";
        [Category("Key"), Description("How close a player comes to pick it up.")] public float Reach { get; set; } = 15;
        [Category("Key"), Description("How close a player with the key comes to its door for it to open.")] public float OpenReach { get; set; } = 70;
        public override string Label => "Key " + Number + " " + Id + (Appears == KeyAppears.FromTheStart ? " (from the start)" : Appears == KeyAppears.WhenItsBoxBreaks ? " (in box " + Box + ")" : " (after " + Fight + ")");
    }
    public sealed class Npc : Placed
    {
        [Category("NPC"), Description("Which lobby the NPC stands in (a place id from the server, e.g. colony-4).")] public string Place { get; set; } = "colony-1";
        [Category("NPC"), Description("Its look: a model number from dev/NPCs.json.")] public int Model { get; set; }
        public override string Label => "NPC model " + Model + " in " + Place;
    }
    public sealed class Block
    {
        [Category("Block"), Description("The map file this block plays in.")] public string Map { get; set; } = "";
        [Category("Block"), Description("What the loading screen prints.")] public string Title { get; set; } = "Block 1";
        [Category("Block"), Description("The music track the server tells the game to play (a number from dev/Music.json, -1 = the map's own).")] public int Music { get; set; } = -1;
        [Category("Player spawn")] public float X { get; set; }
        [Category("Player spawn")] public float Y { get; set; }
        [Category("Player spawn")] public float Z { get; set; }
        [Category("Player spawn")] public float Facing { get; set; }
        [Category("Player spawn"), Description("When true, the player spawn XYZ coordinates are locked to avoid moving it by mistake.")] public bool SpawnLocked { get; set; }
        [Category("Player spawn"), Description("Where the spawn came from."), ReadOnly(true)] public string SpawnFrom { get; set; } = "not found: click Player spawn, then the map";
        /// <summary>A boss fights here (Plains Overlord's nest): its fight stays the server's, so enemy groups can't be added to it.</summary>
        [Browsable(false)] public bool Boss { get; set; }
        public override string ToString() => Title + "  " + Map.Replace("xf_sn_", "").Replace("_00", "");
    }
    public sealed class RankRow
    {
        public string Rank { get; set; } = "C";
        public int RequiredLevel { get; set; }
        public int EnemyLevel { get; set; } = 1;
        public int Reward { get; set; } = 200;
        public int PartyMin { get; set; } = 1;
        public int PartyMax { get; set; } = 6;
        [Description("Enemy health in this rank, percent of their level's (C 100, B 125, A 150, S 200, S2 250 to start).")] public int EnemyHpPercent { get; set; } = 100;
        [Description("Enemy damage in this rank, percent of their level's.")] public int EnemyDamagePercent { get; set; } = 100;
        [Description("Experience from each enemy (and the boss) in this rank, percent of their level's.")] public int EnemyExpPercent { get; set; } = 100;
        /// <summary>The starting percent of a rank (added 2026-11-13).</summary>
        public static int DefaultBoost(string rank) => rank == "B" ? 125 : rank == "A" ? 150 : rank == "S" ? 200 : rank == "S2" ? 250 : 100;
        public static RankRow For(string rank) => new RankRow { Rank = rank, EnemyHpPercent = DefaultBoost(rank), EnemyDamagePercent = DefaultBoost(rank) };
    }
    public sealed class DropRow
    {
        [Description("enemy = an enemy id (or * for every enemy of the mission); box = box type 0 or 1")] public string From { get; set; } = "*";
        public string Kind { get; set; } = "enemy";
        public string Item { get; set; } = "";
        public string Name { get; set; } = "";
        public double Percent { get; set; } = 10;
        [Description("How many land (for Meseta, how much).")] public int Amount { get; set; } = 1;
        [Description("Up to: with a number above Amount, each drop is a random amount from Amount up to this (a pile of Meseta). 0 = always Amount.")] public int AmountMax { get; set; }
        [Description("All, or one rank (C, B, A, S, S2)")] public string Rank { get; set; } = "All";
        /// <summary>Rows of one roll share its number, so a kill (or a box) gives at most one of them, as the games' tables do (added 2026-12-22, tools/mission_drops.py). 0 = a roll of its own.</summary>
        [Description("Rows with the same roll number share one roll: at most one of them drops. 0 = a roll of its own.")] public int Roll { get; set; }
        [Description("Box rows: the box's drop table (list) it belongs to.")] public int Table { get; set; }
    }
    public sealed class RewardRow
    {
        public string Rank { get; set; } = "C";
        public string Item { get; set; } = "";
        public string Name { get; set; } = "";
    }
    public sealed class NewCounter
    {
        public bool Use { get; set; }
        public int Number { get; set; } = 40;
        public string Place { get; set; } = "colony-1";
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public float Facing { get; set; }
        public bool Locked { get; set; }
        public string Name { get; set; } = "";
        public string Text { get; set; } = "";
        public int Background { get; set; }
    }
    public enum MissionCategory { None, Story, Event, TradeIn }
    /// <summary>One mission as the importer edits it; saved into MongoDB as the server's ImportedMissions reads it.</summary>
    public sealed class Mission
    {
        [Category("Mission"), Description("Its name in the counter's list. Each mission's name is its own.")] public string Name { get; set; } = "New Mission";
        [Category("Mission"), Description("Clyez City, Parum or Neudaiz. Saving sets it to the chosen counter's city.")] public string City { get; set; } = "Clyez City";
        [Category("Mission"), Description("Which mission counter lists it: click for the list and type part of its name, place or number. Or the number of a new counter (Counter tab)."), TypeConverter(typeof(CounterConverter)), Editor(typeof(CounterEditor), typeof(System.Drawing.Design.UITypeEditor))] public int Counter { get; set; }
        [Category("Mission"), Description("The area name the game shows.")] public string Location { get; set; } = "";
        [Category("Mission"), Description("The mission's orders.")] public string Orders { get; set; } = "Clear the area.";
        [Category("Mission"), Description("The result window's line when it is cleared.")] public string ClearText { get; set; } = "Mission cleared!";
        [Category("Mission"), Description("The quest number the game knows it by (given by itself, from 1030000).")] public int Quest { get; set; }
        [Category("Mission"), Description("The hardest rank it goes up to: C, B, A, S or S2.")] public string MaxRank { get; set; } = "S2";
        [Category("Mission"), Description("The lobby players go to when they clear it (a place id, dev/Missions.json lobbies).")] public string FinishTo { get; set; } = "colony-4";
        [Category("Mission"), Description("The lobby block 1's way out takes them back to.")] public string CancelTo { get; set; } = "colony-4";
        [Category("Mission"), Description("Off: the server leaves it out (it stays in MongoDB).")] public bool Enabled { get; set; } = true;
        [Category("Mission"), Description("Where the GUARDIANS counter (Guardians Colony 5) lists it: Story, Event or Trade-in missions. None: only at its own counter.")]
        public MissionCategory GuardiansList { get; set; } = MissionCategory.None;
        [Category("Mission"), Description("An imported online mission's other layouts: who is in its enemy groups, picked anew each run by the online game's own chances. Off: always the enemies shown here. Nothing changes for a mission that has none.")]
        public bool RandomLayouts { get; set; } = true;
        /// <summary>Those layouts as saved (its "- Layouts" list, tools/mission_layouts.py), carried along as text: the editor doesn't show them (added 2026-12-23).</summary>
        [Browsable(false)] public string Layouts { get; set; } = "";
        [Browsable(false)] public List<RankRow> Ranks { get; set; } = new List<RankRow>();
        [Browsable(false)] public List<Block> Blocks { get; set; } = new List<Block>();
        [Browsable(false)] public List<EnemyGroup> Enemies { get; set; } = new List<EnemyGroup>();
        [Browsable(false)] public List<BoxSpot> Boxes { get; set; } = new List<BoxSpot>();
        [Browsable(false)] public List<DoorSpot> Doors { get; set; } = new List<DoorSpot>();
        [Browsable(false)] public List<KeySpot> Keys { get; set; } = new List<KeySpot>();
        [Browsable(false)] public List<ThingSpot> Things { get; set; } = new List<ThingSpot>();
        [Browsable(false)] public List<FenceSpot> Fences { get; set; } = new List<FenceSpot>();
        [Browsable(false)] public List<DropRow> Drops { get; set; } = new List<DropRow>();
        [Browsable(false)] public List<RewardRow> Rewards { get; set; } = new List<RewardRow>();
        [Browsable(false)] public List<Npc> Npcs { get; set; } = new List<Npc>();
        /// <summary>Imported 3D models placed in its blocks (ModelSpots.cs, added 2026-12-22).</summary>
        [Browsable(false)] public List<ModelSpot> Models { get; set; } = new List<ModelSpot>();
        [Browsable(false)] public NewCounter NewCounter { get; set; } = new NewCounter();
        /// <summary>One of the server's own missions (Unsafe Passage, Mad Creatures, Plains Overlord): saving it saves over the server's (added 2026-11-13).</summary>
        [Browsable(false)] public bool ServerOwn { get; set; }
        /// <summary>A server mission with a saved version in MongoDB that the server plays in place of its own.</summary>
        [Browsable(false)] public bool Changed { get; set; }
        /// <summary>Its saved version wrote drop lists of its own (so taking its drops out, or restoring, gives the server's drops back).</summary>
        [Browsable(false)] public bool HadOwnDrops { get; set; }
        /// <summary>The name it has in MongoDB (null: not saved yet).</summary>
        [Browsable(false)] public string SavedAs { get; set; }
        public override string ToString() => Name + (ServerOwn ? (Changed ? "  (server's own, your version)" : "  (server's own)") : Enabled ? "" : "  (off)");
    }
    /// <summary>The reference lists the server writes into dev\ (Missions.json, Maps.json, Music.json, All Items.json, NPCs.json), and MongoDB.</summary>
    public static class MissionData
    {
        public const int MaxKeyNumber = Zones.KeyKinds - 1;
        public static readonly string[] Ranks = { "C", "B", "A", "S", "S2" };
        public static List<(string Id, string Name)> Enemies = new List<(string, string)>();
        /// <summary>Each enemy's row in the game's EnemyLVTable (from Missions.json): enemies of one row are one kind to the game (Gohmon and Olgohmon share row 17).</summary>
        public static Dictionary<string, int> EnemyRows = new Dictionary<string, int>();
        public static List<(string Id, string Name, float X, float Y, float Z, float Facing)> Lobbies = new List<(string, string, float, float, float, float)>();
        public static List<(int Number, string City, string Name, string Place)> Counters = new List<(int, string, string, string)>();
        public static List<(int Track, string Name)> Music = new List<(int, string)>();
        public static List<(string Code, string Name, string Category)> Items = new List<(string, string, string)>();
        public const string MesetaCode = "12000000";      // the server's Meseta (category 0x12): picked up, it adds to the player's Meseta
        public static List<(int Model, string Look)> NpcModels = new List<(int, string)>();
        public static Dictionary<string, (float X, float Y, float Z, float Facing, string Name)> MapSpawns = new Dictionary<string, (float, float, float, float, string)>();
        public static Dictionary<string, string> MapNames = new Dictionary<string, string>();
        public static List<Mission> BuiltIn = new List<Mission>();
        public static List<int> UsedQuests = new List<int>();
        public static string DevDir;
        static readonly JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        static List<object> Arr(object o) => (o as System.Collections.ArrayList)?.Cast<object>().ToList() ?? (o as object[])?.ToList() ?? new List<object>();
        static Dictionary<string, object> Obj(object o) => o as Dictionary<string, object> ?? new Dictionary<string, object>();
        static string S(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : "";
        static float Fl(object o) { try { return Convert.ToSingle(o, CultureInfo.InvariantCulture); } catch { return 0; } }
        static float Fl(Dictionary<string, object> d, string k, float otherwise = 0) => d.TryGetValue(k, out var v) && v != null ? Fl(v) : otherwise;
        static int In(Dictionary<string, object> d, string k, int otherwise = 0) => d.TryGetValue(k, out var v) && v != null ? (int)Math.Round(Fl(v)) : otherwise;
        /// <summary>The elements an enemy row can ask for (sheets/elements.json's names, as they are saved).</summary>
        public static readonly string[] ElementNames = { "fire", "ice", "lightning", "ground", "light", "dark" };

        /// <summary>A saved enemy row, with its element, level and Same wave when it has them (added 2026-12-23; older missions have none).</summary>
        static EnemyKind KindOf(Dictionary<string, object> k) => new EnemyKind { Enemy = S(k, "enemy"), Count = In(k, "count", 1), Level = In(k, "level"), With = Bo(k, "with"),
            Element = ElementNames.Contains(S(k, "element")) ? S(k, "element") : "" };

        /// <summary>An enemy row as it is saved: the added fields only when they say something, so a mission without them is saved as it always was.</summary>
        static object KindDoc(EnemyKind e)
        {
            var d = D("enemy", e.Enemy, "count", e.Count);
            if (!string.IsNullOrEmpty(e.Element)) d["element"] = e.Element;
            if (e.Level != 0) d["level"] = e.Level;
            if (e.With) d["with"] = true;
            return d;
        }

        /// <summary>The elements an enemy has skins for at a level (sheets/enemy_forms.json), as names.</summary>
        public static List<string> SkinsOf(string enemy, int level)
        {
            int row = PsuServer.Generated.Zones.Enemies.FirstOrDefault(e => e.Id == enemy)?.Row ?? -1;
            var form = PsuServer.Generated.Zones.EnemyForms.FirstOrDefault(f => f.Row == row && f.From <= level && level <= f.To);
            return form == null ? new List<string>() : ElementNames.Where((n, i) => (form.Skins & 2 << i) != 0).ToList();
        }

        static bool Bo(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) && v != null && S(d, k).Equals("True", StringComparison.OrdinalIgnoreCase);
        public static string BoxModelName(int model) => model == 0 ? "rubble" : model == 4 ? "hay (medium)" : model == 5 ? "hay (small)" : model == 10 ? "container" : model == 20 ? "capsule"
            : model == 30 || model == 31 || model == 32 ? "tree " + (model - 29) : model == 40 ? "capsule (rare)" : "model " + model;
        /// <summary>The box models a map has (the server's rule for its maps: field maps hay, capsules and trees; the nest a container; corridors rubble, container, capsules).</summary>
        public static int[] BoxModels(string file)
        {
            if (file != null && MapData.Cache.TryGetValue(file, out var md) && md.Beta && md.ModelsOf("box").Count > 0) return md.ModelsOf("box").ToArray();     // the map's own (map_objects.json)
            return file.Contains("_sf0") ? new[] { 4, 5, 20, 30, 31, 32, 40 } : file.Contains("_bs0") ? new[] { 10 } : new[] { 0, 10, 20, 40 };
        }
        public static List<string> LoadReference(string devDir)
        {
            DevDir = devDir;
            var notes = new List<string>();
            T Read<T>(string file, Func<object, T> take, T otherwise)
            {
                string p = Path.Combine(devDir, file);
                if (!File.Exists(p)) { notes.Add(file + " is not in the dev folder yet: start the server once (it writes it)."); return otherwise; }
                try { return take(js.DeserializeObject(File.ReadAllText(p))); }
                catch (Exception e) { notes.Add(file + " could not be read: " + e.Message); return otherwise; }
            }
            Read("Missions.json", o =>
            {
                var d = Obj(o);
                Enemies = Arr(d.TryGetValue("enemies", out var e) ? e : null).Select(Obj).Select(x => (S(x, "id"), S(x, "name"))).ToList();
                EnemyRows = Arr(d.TryGetValue("enemies", out var er) ? er : null).Select(Obj).Where(x => x.ContainsKey("row")).GroupBy(x => S(x, "id")).ToDictionary(g => g.Key, g => In(g.First(), "row", -1));
                Lobbies = Arr(d.TryGetValue("lobbies", out var l) ? l : null).Select(Obj).Select(x =>
                {
                    var sp = Arr(x["spawn"]);
                    return (S(x, "id"), S(x, "name"), Fl(sp[0]), Fl(sp[1]), Fl(sp[2]), Fl(x, "facing"));
                }).ToList();
                Counters = Arr(d.TryGetValue("counters", out var c) ? c : null).Select(Obj).Select(x => (In(x, "number"), S(x, "city"), S(x, "name"), S(x, "place"))).ToList();
                foreach (var m in Arr(d.TryGetValue("missions", out var ms) ? ms : null).Select(Obj))
                {
                    var mission = FromGuide(m);
                    UsedQuests.Add(mission.Quest);
                    if (!(m.TryGetValue("imported", out var imp) && Equals(imp, true))) BuiltIn.Add(mission);
                }
                return 0;
            }, 0);
            Read("Music.json", o => Music = Arr(o).Select(Obj).Where(x => !x.ContainsKey("onDisc") || Equals(x["onDisc"], true)).Select(x => (In(x, "track"), S(x, "name"))).ToList(), Music);
            Read("All Items.json", o => Items = Arr(o).Select(Obj).Select(x => (S(x, "item"), S(x, "name"), S(x, "category"))).ToList(), Items);
            if (!Items.Any(i => i.Code.Equals(MesetaCode, StringComparison.OrdinalIgnoreCase))) Items.Insert(0, (MesetaCode, "Meseta", "Meseta"));     // a drop of money: its Amount is how much
            Read("NPCs.json", o => NpcModels = Arr(o).Select(Obj).Select(x => (In(x, "model"), S(x, "type") + " " + S(x, "folder").ToLowerInvariant() + ", " + S(x, "hair") + " hair, " + S(x, "outfit") + " outfit")).ToList(), NpcModels);
            Read("Maps.json", o =>
            {
                foreach (var m in Arr(o).Select(Obj))
                {
                    string file = S(m, "file");
                    var places = Arr(m.TryGetValue("places", out var p) ? p : null).Select(Obj).ToList();
                    var missions = Arr(m.TryGetValue("missions", out var mi) ? mi : null).Select(x => x.ToString()).ToList();
                    var first = places.FirstOrDefault();
                    if (first != null)
                    {
                        var sp = Arr(first["spawn"]);
                        MapSpawns[file] = (Fl(sp[0]), Fl(sp[1]), Fl(sp[2]), Fl(first, "facing"), S(first, "name"));
                        MapNames[file] = string.Join(", ", places.Select(x => S(x, "name")).Distinct());
                    }
                    else if (missions.Count > 0) MapNames[file] = missions[0];
                }
                return 0;
            }, 0);
            foreach (var b in BuiltIn.SelectMany(m => m.Blocks))
                if (!MapSpawns.ContainsKey(b.Map)) MapSpawns[b.Map] = (b.X, b.Y, b.Z, b.Facing, b.Title);
            return notes;
        }
        /// <summary>A mission as dev/Missions.json gives it (the server's own missions are shown as they are, and copied to make a new one).</summary>
        static Mission FromGuide(Dictionary<string, object> m)
        {
            var x = new Mission { Name = S(m, "name"), City = S(m, "city"), Counter = In(m, "counter"), Quest = In(m, "quest"), Location = S(m, "location"), Orders = S(m, "orders"),
                ClearText = S(m, "clearText"), ServerOwn = true, Changed = m.TryGetValue("changed", out var ch) && Equals(ch, true) };
            x.Ranks = Arr(m["ranks"]).Select(Obj).Select(r => new RankRow { Rank = S(r, "rank"), RequiredLevel = In(r, "requiredLevel"), EnemyLevel = In(r, "enemyLevel"), Reward = In(r, "reward"),
                PartyMin = In(r, "partyMin", 1), PartyMax = In(r, "partyMax", 6), EnemyHpPercent = In(r, "hpPercent", RankRow.DefaultBoost(S(r, "rank"))), EnemyDamagePercent = In(r, "damagePercent", RankRow.DefaultBoost(S(r, "rank"))), EnemyExpPercent = In(r, "expPercent", 100) }).OrderBy(r => Array.IndexOf(Ranks, r.Rank)).ToList();
            x.MaxRank = x.Ranks.Count > 0 ? x.Ranks.Last().Rank : "C";
            var places = new List<string>();
            foreach (var b in Arr(m["blocks"]).Select(Obj))
            {
                var sp = Arr(b["spawn"]);
                places.Add(S(b, "place"));
                x.Blocks.Add(new Block { Map = S(b, "map"), Title = S(b, "title"), Music = In(b, "music", -1), X = Fl(sp[0]), Y = Fl(sp[1]), Z = Fl(sp[2]), Facing = Fl(b, "facing"), SpawnFrom = "the server's own mission",
                    Boss = b.TryGetValue("boss", out var bo) && Equals(bo, true) });
            }
            int BlockOf(Dictionary<string, object> d) => places.IndexOf(S(d, "place")) + 1;
            void At(Placed p, Dictionary<string, object> d) { var a = Arr(d["at"]); p.Block = BlockOf(d); p.X = Fl(a[0]); p.Y = Fl(a[1]); p.Z = Fl(a[2]); p.Facing = Fl(d, "facing"); }
            foreach (var e in Arr(m["enemies"]).Select(Obj))
            {
                bool inWaves = S(e, "waveSequencing").Equals("True", StringComparison.OrdinalIgnoreCase);
                var g = new EnemyGroup { Id = S(e, "id"), Wake = Fl(e, "wake"), Walk = Fl(e, "walk"), Sequencing = inWaves || S(e, "sequencing").Equals("True", StringComparison.OrdinalIgnoreCase),
                    SequenceMode = inWaves ? SequencingMode.Waves : SequencingMode.OneAtATime };
                At(g, e);
                foreach (var w in Arr(e["waves"]).Select(Obj).Take(inWaves ? int.MaxValue : 1))      // in waves: each wave is a row of the list
                    g.Enemies.AddRange(Arr(w["enemies"]).Select(Obj).Select((k, i) => { var e2 = KindOf(k); e2.With = inWaves && i > 0; return e2; }));
                x.Enemies.Add(g);
            }
            foreach (var b in Arr(m["boxes"]).Select(Obj))
            {
                var s = new BoxSpot { Id = S(b, "id"), Model = In(b, "model"), Hits = In(b, "hits", 1), DropTable = In(b, "dropTable"), DropType = In(b, "dropType"), Slot = In(b, "slot", 0), ShowFlag = In(b, "showFlag", 32) };
                At(s, b);
                x.Boxes.Add(s);
            }
            NumberBoxes(x);
            foreach (var d in Arr(m["doors"]).Select(Obj))
            {
                var s = new DoorSpot { Id = S(d, "id"), Kind = S(d, "kind"), Model = In(d, "model"), OpensWithKey = DoorKey(d) };
                At(s, d);
                if (d.TryGetValue("arrive", out var ar)) { var a = Arr(ar); s.ArriveX = Fl(a[0]); s.ArriveY = Fl(a[1]); s.ArriveZ = Fl(a[2]); s.ArriveFacing = Fl(d, "arriveFacing"); }
                x.Doors.Add(s);
            }
            x.Rewards = Arr(m["rewards"]).Select(Obj).Select(r => new RewardRow { Rank = S(r, "rank"), Item = S(r, "item"), Name = S(r, "name") }).ToList();
            foreach (var k in Arr(m.TryGetValue("keys", out var ks) ? ks : null).Select(Obj))
            {
                var s = new KeySpot { Id = S(k, "id"), Number = In(k, "kind"), Fight = S(k, "after"), Box = S(k, "box"), Reach = Fl(k, "reach", 15), OpenReach = Fl(k, "openReach", 70) };
                s.Appears = s.Box.Length > 0 ? KeyAppears.WhenItsBoxBreaks : s.Fight.Length > 0 ? KeyAppears.WhenItsFightIsDefeated : KeyAppears.FromTheStart;
                At(s, k);
                x.Keys.Add(s);
            }
            foreach (var f in Arr(m.TryGetValue("fences", out var fs) ? fs : null).Select(Obj))
            {
                var end = Arr(f["end"]);
                var terminal = Arr(f["terminal"]);
                var s = new FenceSpot { Id = S(f, "id"), OpensWithKey = In(f, "key"), Model = In(f, "model"), Wall = In(f, "wall"), Reach = Fl(f, "reach", 30),
                    EndX = Fl(end[0]), EndY = Fl(end[1]), EndZ = Fl(end[2]) };
                At(s, f);
                s.Terminal.X = Fl(terminal[0]); s.Terminal.Y = Fl(terminal[1]); s.Terminal.Z = Fl(terminal[2]);
                s.Terminal.Facing = Fl(f, "terminalFacing"); s.Terminal.Model = In(f, "terminalModel");
                x.Fences.Add(s);
            }
            // the lobbies its way out and its end door lead to
            foreach (var d in Arr(m["doors"]).Select(Obj))
            {
                if (S(d, "kind") == "end" && S(d, "to").Length > 0) x.FinishTo = S(d, "to");
                if (S(d, "kind") == "start" && S(d, "to").Length > 0) x.CancelTo = S(d, "to");
            }
            if (x.Doors.All(d => d.Kind != "start")) x.CancelTo = x.FinishTo;
            return x;
        }
        static int DoorKey(Dictionary<string, object> row)
        {
            int key = In(row, "key", 255);
            return key == 255 ? -1 : key;
        }

        /// <summary>A copy to make a new mission from (the server's own missions are never changed by the importer).</summary>
        public static Mission Copy(Mission m, string name)
        {
            var c = js.Deserialize<Mission>(js.Serialize(m));
            c.Name = name;
            c.ServerOwn = c.Changed = c.HadOwnDrops = false;
            c.SavedAs = null;
            c.Quest = 0;
            c.Enabled = true;
            foreach (var b in c.Blocks) b.SpawnFrom = "copied from " + m.Name;
            return c;
        }
        // ---------------- MongoDB ----------------
        public static string MongoHost = "localhost", MongoDb = "PSU";
        public static int MongoPort = 27017;
        /// <summary>The server's MongoDB, as its server.ini (and this PC's dev.ini) says.</summary>
        public static void ReadServerSettings()
        {
            string dir = Environment.GetEnvironmentVariable("MELTY_NET_DIR");
            if (string.IsNullOrEmpty(dir)) dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PSUPrivateServer");
            foreach (var f in new[] { Path.Combine(dir, "server.ini"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PSUPrivateServer", "dev.ini") })
            {
                if (!File.Exists(f)) continue;
                foreach (var raw in File.ReadAllLines(f))
                {
                    var line = raw.Trim().TrimStart('\uFEFF');
                    if (line.StartsWith("#") || !line.Contains("=")) continue;
                    string k = line.Substring(0, line.IndexOf('=')).Trim().ToLowerInvariant(), v = line.Substring(line.IndexOf('=') + 1).Trim();
                    if (k == "mongo_db" && v.Length > 0) MongoDb = v;
                    if (k == "mongo_uri" && Uri.TryCreate(v, UriKind.Absolute, out var u)) { MongoHost = u.Host; MongoPort = u.Port > 0 ? u.Port : 27017; }
                }
            }
        }
        public static MongoLite Db(string suffix) => new MongoLite(MongoHost, MongoPort, MongoDb + suffix, "PSU", 2000);
        const string Missions = "Missions";
        /// <summary>A mission's other layouts (server/Data/MissionLayouts.cs), added 2026-12-23.</summary>
        const string LayoutList = " - Layouts";
        /// <summary>Sega's own doors, fences, keys and switches of its blocks (server/Data/MissionSets.cs): the editor doesn't show them, keeps them, and takes them along when the mission gets another name. Added 2026-12-25.</summary>
        const string SetList = " - Set";
        static readonly string[] GroupKeys = { "endsFlag", "sega" }, DoorKeys = { "afterFlags", "afterAny", "segaBox", "waitsFlag", "worksFlag", "raisesFlag" }, BoxKeys = { "raisesFlag", "waitsFlag", "breakableAt", "alsoFlags" };
        static string KeptOf(Dictionary<string, object> row, string[] keys) { var kept = keys.Where(row.ContainsKey).ToDictionary(k => k, k => row[k]); return kept.Count == 0 ? "" : js.Serialize(kept); }
        static object WithKept(Dictionary<string, object> row, string kept) { if (!string.IsNullOrEmpty(kept)) foreach (var kv in (Dictionary<string, object>)js.DeserializeObject(kept)) row[kv.Key] = Plain(kv.Value); return row; }
        static object Plain(object o) => o is Dictionary<string, object> d ? d.ToDictionary(k => k.Key, k => Plain(k.Value)) : o is object[] a ? a.Select(Plain).ToList() : o is decimal n ? (double)n : o;
        public static List<Mission> LoadImported()
        {
            var list = new List<Mission>();
            using (var db = Db("-Missions"))
            using (var boxes = Db("-Boxes"))
            using (var drops = Db("-Drops"))
            {
                foreach (var m in db.All(Missions))
                {
                    var x = new Mission { Name = S(m, "_id"), City = S(m, "city"), Counter = In(m, "counter"), Location = S(m, "location"), Orders = S(m, "orders"), ClearText = S(m, "clearText"),
                        Quest = In(m, "quest"), MaxRank = S(m, "maxRank"), FinishTo = S(m, "finishTo"), CancelTo = S(m, "cancelTo"), Enabled = !S(m, "enabled").Equals("False", StringComparison.OrdinalIgnoreCase) };
                    string cat = S(m, "category").ToLowerInvariant();
                    x.GuardiansList = cat == "story" ? MissionCategory.Story : cat == "event" ? MissionCategory.Event : cat == "trade-in" ? MissionCategory.TradeIn : MissionCategory.None;
                    x.SavedAs = x.Name;
                    x.RandomLayouts = !S(m, "randomLayouts").Equals("False", StringComparison.OrdinalIgnoreCase);
                    var laid = db.All(x.Name + LayoutList);
                    if (laid.Count > 0) x.Layouts = js.Serialize(laid);
                    x.ServerOwn = x.Changed = S(m, "replaces").Equals("True", StringComparison.OrdinalIgnoreCase);
                    x.HadOwnDrops = S(m, "ownDrops").Equals("True", StringComparison.OrdinalIgnoreCase);
                    foreach (var r in Lst(m, "ranks"))
                        x.Ranks.Add(new RankRow { Rank = S(r, "rank"), RequiredLevel = In(r, "requiredLevel"), EnemyLevel = In(r, "enemyLevel", 1), Reward = In(r, "reward"), PartyMin = In(r, "partyMin", 1), PartyMax = In(r, "partyMax", 6),
                            EnemyHpPercent = In(r, "hpPercent", RankRow.DefaultBoost(S(r, "rank"))), EnemyDamagePercent = In(r, "damagePercent", RankRow.DefaultBoost(S(r, "rank"))), EnemyExpPercent = In(r, "expPercent", 100) });
                    if (m.TryGetValue("newCounter", out var ncv) && ncv is Dictionary<string, object> nc)
                        x.NewCounter = new NewCounter { Use = true, Number = x.Counter, Place = S(nc, "place"), X = Fl(nc, "x"), Y = Fl(nc, "y"), Z = Fl(nc, "z"), Facing = Fl(nc, "facing"), Locked = Bo(nc, "locked"), Name = S(nc, "name"), Text = S(nc, "text"), Background = In(nc, "background") };
                    foreach (var n in Lst(m, "npcs"))
                        x.Npcs.Add(new Npc { Place = S(n, "place"), Model = In(n, "model"), X = Fl(n, "x"), Y = Fl(n, "y"), Z = Fl(n, "z"), Facing = Fl(n, "facing"), Locked = Bo(n, "locked") });
                    foreach (var b in db.All(x.Name + " - Blocks").OrderBy(b => In(b, "block")))
                        x.Blocks.Add(new Block { Map = S(b, "map"), Title = S(b, "title"), Music = In(b, "music", -1), X = Fl(b, "x"), Y = Fl(b, "y"), Z = Fl(b, "z"), Facing = Fl(b, "facing"), SpawnLocked = Bo(b, "spawnLocked"), SpawnFrom = S(b, "spawnFrom") });
                    foreach (var e in db.All(x.Name + " - Enemies"))
                    {
                        var g = new EnemyGroup { Id = S(e, "_id"), Block = In(e, "block", 1), X = Fl(e, "x"), Y = Fl(e, "y"), Z = Fl(e, "z"), Facing = Fl(e, "facing"), Locked = Bo(e, "locked"), Wake = Fl(e, "wake", 200), Walk = Fl(e, "walk", 200), FromBox = S(e, "fromBox"), Sequencing = Bo(e, "waveSequencing") || S(e, "sequencing").Equals("True", StringComparison.OrdinalIgnoreCase),
                            SequenceMode = Bo(e, "waveSequencing") ? SequencingMode.Waves : SequencingMode.OneAtATime,
                            RaisesFlag = In(e, "raisesFlag"), WaitsFlag = In(e, "waitsFlag"), StoryFlags = KeptOf(e, GroupKeys) };
                        g.Enemies = Lst(e, "enemies").Select(KindOf).ToList();
                        x.Enemies.Add(g);
                    }
                    foreach (var d in db.All(x.Name + " - Doors"))
                        x.Doors.Add(new DoorSpot { Id = S(d, "_id"), Block = In(d, "block", 1), Kind = S(d, "kind"), X = Fl(d, "x"), Y = Fl(d, "y"), Z = Fl(d, "z"), Facing = Fl(d, "facing"), Locked = Bo(d, "locked"), Model = In(d, "model"),
                            ArriveX = Fl(d, "arriveX"), ArriveY = Fl(d, "arriveY"), ArriveZ = Fl(d, "arriveZ"), ArriveFacing = Fl(d, "arriveFacing"), Radius = Fl(d, "radius", 20),
                            OpensWithKey = DoorKey(d), AfterFight = S(d, "afterFight"), GoesOn = In(d, "goesOn"), StoryFlags = KeptOf(d, DoorKeys) });
                    foreach (var k in Lst(m, "keys"))
                        x.Keys.Add(new KeySpot { Id = S(k, "id"), Block = In(k, "block", 1), X = Fl(k, "x"), Y = Fl(k, "y"), Z = Fl(k, "z"), Facing = Fl(k, "facing"), Locked = Bo(k, "locked"), Number = In(k, "kind"),
                            Appears = S(k, "appears") == "start" ? KeyAppears.FromTheStart : S(k, "appears") == "box" ? KeyAppears.WhenItsBoxBreaks : KeyAppears.WhenItsFightIsDefeated,
                            Fight = S(k, "fight"), Box = S(k, "box"), Reach = Fl(k, "reach", 15), OpenReach = Fl(k, "openReach", 70) });
                    foreach (var o in Lst(m, "objects"))
                        x.Things.Add(new ThingSpot { Id = S(o, "id"), Block = In(o, "block", 1), Kind = S(o, "kind"), Model = In(o, "model"), X = Fl(o, "x"), Y = Fl(o, "y"), Z = Fl(o, "z"), Facing = Fl(o, "facing"), Locked = Bo(o, "locked"), Scale = Fl(o, "scale", 1) });
                    foreach (var o in Lst(m, "models")) x.Models.Add(ModelSpot.FromRow(o));      // imported models (added 2026-12-22)
                    foreach (var f in Lst(m, "fences"))
                    {
                        var t = f.TryGetValue("terminal", out var to) ? to as Dictionary<string, object> : null;
                        var fs = new FenceSpot { Id = S(f, "id"), Block = In(f, "block", 1), X = Fl(f, "x"), Y = Fl(f, "y"), Z = Fl(f, "z"), Locked = Bo(f, "locked"), EndX = Fl(f, "x2"), EndY = Fl(f, "y2"), EndZ = Fl(f, "z2"),
                            Model = In(f, "model"), Wall = In(f, "wall"), OpensWithKey = In(f, "key"), Reach = Fl(f, "reach", 30), AfterFight = S(f, "afterFight") };
                        if (t != null) { fs.Terminal.X = Fl(t, "x"); fs.Terminal.Y = Fl(t, "y"); fs.Terminal.Z = Fl(t, "z"); fs.Terminal.Facing = Fl(t, "facing"); fs.Terminal.Model = In(t, "model"); fs.Terminal.Locked = Bo(t, "locked"); }
                        fs.Terminal.Block = fs.Block;
                        x.Fences.Add(fs);
                    }
                    foreach (var w in db.All(x.Name + " - Rewards"))
                        x.Rewards.Add(new RewardRow { Rank = S(w, "rank"), Item = S(w, "item"), Name = S(w, "name") });
                    string slug = Slug(x.Name);
                    foreach (var b in boxes.All(x.Name))
                    {
                        string place = S(b, "place");
                        int block = int.TryParse(place.Substring(place.LastIndexOf('-') + 1), out int n) ? n : 1;
                        x.Boxes.Add(new BoxSpot { Id = S(b, "_id"), Block = block, X = Fl(b, "x"), Y = Fl(b, "y"), Z = Fl(b, "z"), Facing = Fl(b, "facing"), Locked = Bo(b, "locked"), Model = In(b, "model"), Hits = In(b, "hits", 1),
                            DropTable = In(b, "dropTable"), DropType = In(b, "dropType"), Slot = In(b, "id", 768), ShowFlag = In(b, "showFlag", 32), StoryFlags = KeptOf(b, BoxKeys) });
                    }
                    foreach (var d in Lst(m, "drops"))
                        x.Drops.Add(new DropRow { Kind = S(d, "kind"), From = S(d, "from"), Item = S(d, "item"), Name = S(d, "name"), Percent = Fl(d, "percent"), Amount = In(d, "amount", 1), AmountMax = In(d, "amountMax", 0), Rank = S(d, "rank"),
                            Roll = In(d, "roll", 0), Table = In(d, "table", 0) });      // shared rolls and box tables (added 2026-12-22)
                    list.Add(x);
                }
            }
            return list;
        }
        static List<Dictionary<string, object>> Lst(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) && v is List<object> l ? l.OfType<Dictionary<string, object>>().ToList() : new List<Dictionary<string, object>>();
        public static string Slug(string name)
        {
            var s = new string(name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray());
            while (s.Contains("--")) s = s.Replace("--", "-");
            return s.Trim('-');
        }
        /// <summary>Everything that would stop the server playing it, the way the server checks it (ImportedMissions), before anything is written.</summary>
        public static List<string> Check(Mission m, IEnumerable<Mission> others)
        {
            var p = new List<string>();
            if (string.IsNullOrWhiteSpace(m.Name)) p.Add("The mission needs a name.");
            if (!m.ServerOwn && BuiltIn.Any(b => b.Name.Equals(m.Name, StringComparison.OrdinalIgnoreCase))) p.Add("\"" + m.Name + "\" is the name of one of the server's own missions.");
            if (m.ServerOwn && !BuiltIn.Any(b => b.Name == m.Name)) p.Add("The server's own missions keep their names (the server knows them by it). For a new mission, use Copy as new mission.");
            for (int i = 0; i < m.Blocks.Count; i++)
                if (m.Blocks[i].Boss && m.Enemies.Any(g => g.Block == i + 1)) p.Add("Block " + (i + 1) + " has a boss: its fight is the server's, so enemy groups can't be added to it yet.");
            // a mission already saved under this name is replaced when it is saved again (the window asks first)
            if (Array.IndexOf(Ranks, m.MaxRank) < 0) p.Add("Max rank must be C, B, A, S or S2.");
            if (m.Blocks.Count == 0) p.Add("Add at least one block (pick a map and press Add block).");
            for (int i = 0; i < m.Blocks.Count; i++)
            {
                var b = m.Blocks[i];
                if (b.X == 0 && b.Y == 0 && b.Z == 0 && b.SpawnFrom.StartsWith("not found")) p.Add("Block " + (i + 1) + ": its player spawn is not set (click Player spawn, then the map).");
                if (i < m.Blocks.Count - 1 && !m.Doors.Any(d => d.Block == i + 1 && d.Kind == "next")) p.Add("Block " + (i + 1) + " has no next door to block " + (i + 2) + ".");
                if (i > 0 && !m.Doors.Any(d => d.Block == i + 1 && d.Kind == "back")) p.Add("Block " + (i + 1) + " has no back door (players can't go back; fine if you want that, but the server's missions have one).");
            }
            if (m.Blocks.Count > 0 && !m.Doors.Any(d => d.Block == m.Blocks.Count && d.Kind == "end")) p.Add("The last block needs an end door, or the mission can never be finished.");
            foreach (var d in m.Doors)
            {
                if (d.Block < 1 || d.Block > m.Blocks.Count) p.Add("Door " + d.Id + " is in block " + d.Block + ", which the mission doesn't have.");
                if (d.Kind == "next" && d.Block >= m.Blocks.Count) p.Add("Door " + d.Id + " (next) is in the last block: use an end door there.");
                if (d.Kind == "back" && d.Block <= 1) p.Add("Door " + d.Id + " (back) is in block 1: use a start door there.");
                if (d.Kind == "warp" && d.ArriveX == 0 && d.ArriveY == 0 && d.ArriveZ == 0) p.Add("Warp " + d.Id + " has nowhere to send players (set Arrive).");
                if (!new[] { "next", "back", "start", "end", "door", "warp" }.Contains(d.Kind)) p.Add("Door " + d.Id + ": kind must be next, back, start, end, door or warp.");
            }
            foreach (var g in m.Enemies)
            {
                if (g.Enemies.Count == 0) p.Add("Enemy group " + g.Id + " has no enemies.");
                if (g.Sequencing && g.SequenceMode == SequencingMode.Waves)
                {
                    // each row is a wave: at most 10 in one, and the gateway (size 30) numbers every wave's enemies in a row (ImportedMissions.WavesOf)
                    foreach (var w in g.Waves.Where(w => w.Sum(e => e.Count) > 10)) p.Add("Enemy group " + g.Id + ": at most 10 enemies a wave (a row, with the rows marked Same wave under it).");
                    if (g.Enemies.Sum(e => e.Count) > 30) p.Add("Enemy group " + g.Id + ": at most 30 enemies in all its waves together.");
                }
                else if (g.Enemies.Sum(e => e.Count) > 10) p.Add("Enemy group " + g.Id + ": at most 10 enemies a group" + (g.Sequencing ? "." : " (Sequencing in waves takes up to 10 a row, 30 in all)."));
                foreach (var e in g.Enemies) if (!Enemies.Any(x => x.Id == e.Enemy)) p.Add("Enemy group " + g.Id + ": \"" + e.Enemy + "\" is not one of the server's enemies.");
            }
            // a map loads at most 4 enemy kinds (sheets/enemies.json about); enemies of one EnemyLVTable row are one kind
            foreach (var b in m.Enemies.GroupBy(g => g.Block))
            {
                var kinds = b.SelectMany(g => g.Enemies).Select(e => EnemyRows.TryGetValue(e.Enemy, out int row) ? "row " + row : e.Enemy).Distinct().Count();
                if (kinds > 4) p.Add("Block " + b.Key + " has " + kinds + " kinds of enemies: a map loads at most 4, so move some to another block.");
            }
            foreach (var g in m.Enemies.Where(g => g.FromBox.Length > 0 && !m.Boxes.Any(b => b.Block == g.Block && b.Id == g.FromBox)))
                p.Add("Enemy group " + g.Id + " comes out of box \"" + g.FromBox + "\", which block " + g.Block + " doesn't have.");
            foreach (var k in m.Keys)
            {
                if (k.Number < 0 || k.Number > MaxKeyNumber) p.Add("Key " + k.Id + ": its number must be 0-" + MaxKeyNumber + ".");
                if (!m.Doors.Any(d => d.Block == k.Block && d.Kind == "door" && d.OpensWithKey == k.Number) && !m.Fences.Any(f => f.Block == k.Block && f.OpensWithKey == k.Number)) p.Add("Key " + k.Id + " opens no door or laser fence: give a door of block " + k.Block + " Opens with key " + k.Number + ", or a laser fence that key. Until one does, the server leaves this key out and the rest of the mission plays (fine if you want that).");
                if (k.Appears == KeyAppears.WhenItsFightIsDefeated && !m.Enemies.Any(g => g.Block == k.Block && g.Id == k.Fight)) p.Add("Key " + k.Id + " comes out after fight \"" + k.Fight + "\", which block " + k.Block + " doesn't have.");
                if (k.Appears == KeyAppears.WhenItsBoxBreaks && !m.Boxes.Any(b => b.Block == k.Block && b.Id == k.Box)) p.Add("Key " + k.Id + " comes out of box \"" + k.Box + "\", which block " + k.Block + " doesn't have.");
            }
            foreach (var block in m.Keys.GroupBy(k => k.Block))
            {
                var groups = block.GroupBy(k => k.Number).ToList();
                foreach (var key in groups.Where(g => g.Count() > Zones.MaxPiecesPerKey))
                    p.Add("Block " + block.Key + ": key " + key.Key + " can have at most " + Zones.MaxPiecesPerKey + " pieces.");
                if (groups.Count(g => g.Count() >= 3) > Zones.KeyKinds - Zones.FirstFourPieceKind)
                    p.Add("Block " + block.Key + ": at most 4 keys may have 3 or 4 pieces.");
                if (groups.Count(g => g.Count() >= 2) > Zones.KeyKinds - Zones.FirstTwoPieceKind)
                    p.Add("Block " + block.Key + ": at most 8 keys may have multiple pieces.");
                int showFlags = Zones.LastKeyShowFlag - Zones.FirstKeyShowFlag;
                if (block.Count(k => k.Appears != KeyAppears.WhenItsBoxBreaks) > showFlags)
                    p.Add("Block " + block.Key + ": at most " + showFlags + " pickups may appear at the start or after a fight.");
            }
            foreach (var d in m.Doors.Where(d => d.Kind == "door" && (d.OpensWithKey < -1 || d.OpensWithKey > MaxKeyNumber)))
                p.Add("Door " + d.Id + ": Opens with key must be -1 or 0-" + MaxKeyNumber + ".");
            foreach (var d in m.Doors.Where(d => (d.Kind == "end" || d.Kind == "next") && !string.IsNullOrEmpty(d.AfterFight) && d.AfterFight != "boss" && !m.Enemies.Any(g => g.Block == d.Block && g.Id == d.AfterFight)))      // boss: the block's real boss (sheets/bosses.json), added 2026-12-23
                p.Add("Door " + d.Id + " (" + d.Kind + ") comes out after fight \"" + d.AfterFight + "\", which block " + d.Block + " doesn't have.");
            foreach (var d in m.Doors.Where(d => d.Kind == "door" && d.OpensWithKey >= 0 && d.OpensWithKey <= MaxKeyNumber && !m.Keys.Any(k => k.Block == d.Block && k.Number == d.OpensWithKey)))
                p.Add("Door " + d.Id + " waits on key " + d.OpensWithKey + ", but block " + d.Block + " has no key " + d.OpensWithKey + " (fine if you want that: the server's end doors that open when the mission clears are so).");
            foreach (var f in m.Fences)
            {
                if (!string.IsNullOrEmpty(f.AfterFight))
                {
                    if (!m.Enemies.Any(g => g.Block == f.Block && g.Id == f.AfterFight)) p.Add("Laser fence " + f.Id + " opens after fight \"" + f.AfterFight + "\", which block " + f.Block + " doesn't have.");
                }
                else if (f.OpensWithKey < 0 || f.OpensWithKey > MaxKeyNumber) p.Add("Laser fence " + f.Id + ": its key must be 0-" + MaxKeyNumber + ".");
                else if (!m.Keys.Any(k => k.Block == f.Block && k.Number == f.OpensWithKey)) p.Add("Laser fence " + f.Id + " opens with key " + f.OpensWithKey + ", but block " + f.Block + " has no key " + f.OpensWithKey + ": place one with Key so the server can load the mission.");
                if (f.Model < 0 || f.Model > 49 || f.Wall < 0 || f.Wall > 49 || f.Terminal.Model < 0 || f.Terminal.Model > 9) p.Add("Laser fence " + f.Id + ": post and wall 0-49, terminal 0-9 (the corridor maps have posts and walls 0-2 and terminal 0).");
                if ((f.EndX - f.X) * (f.EndX - f.X) + (f.EndZ - f.Z) * (f.EndZ - f.Z) < 10 * 10) p.Add("Laser fence " + f.Id + " is too short: drag its post B away from post A.");
            }
            foreach (var blk in m.Fences.GroupBy(f => f.Block))
                if (blk.Count() > 16) p.Add("Block " + blk.Key + ": at most 16 laser fences a block.");
            foreach (var blk in m.Boxes.GroupBy(b => b.Block))
                if (blk.Count() > 256) p.Add("Block " + blk.Key + ": at most 256 boxes a block.");
            foreach (var r in m.Rewards) if (!uint.TryParse(r.Item, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _)) p.Add("Reward \"" + r.Name + "\": item " + r.Item + " is not an item code.");
            foreach (var r in m.Drops) if (!uint.TryParse(r.Item, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _)) p.Add("Drop \"" + r.Name + "\": item " + r.Item + " is not an item code.");
            if (m.NewCounter.Use)
            {
                if (Counters.Any(c => c.Number == m.NewCounter.Number)) p.Add("Counter " + m.NewCounter.Number + " is already one of the server's counters: pick another number for the new one.");
                if (!Lobbies.Any(l => l.Id == m.NewCounter.Place)) p.Add("The new counter's place \"" + m.NewCounter.Place + "\" is not a lobby.");
            }
            else if (!(m.Counter == 20 && m.GuardiansList != MissionCategory.None) && !Counters.Any(c => c.Number == m.Counter) && !others.Any(o => o.Name != m.Name && o.Enabled && o.NewCounter.Use && o.NewCounter.Number == m.Counter))      // or another mission's own counter (added 2026-12-19); 20: the GUARDIANS counter, whose own missions are its Story, Event or Trade-in lists (added 2026-12-23)
                p.Add("Counter " + m.Counter + " is not one of the server's mission counters.");
            if (!Lobbies.Any(l => l.Id == m.FinishTo)) p.Add("Finish lobby \"" + m.FinishTo + "\" is not a lobby.");
            if (!Lobbies.Any(l => l.Id == m.CancelTo)) p.Add("Cancel lobby \"" + m.CancelTo + "\" is not a lobby.");
            foreach (var n in m.Npcs) if (!Lobbies.Any(l => l.Id == n.Place)) p.Add("An NPC stands in \"" + n.Place + "\", which is not a lobby.");
            return p;
        }
        /// <summary>The next quest number no mission uses: 1030000, 1040000... (the server's own are 1000000, 1010000, 1020000; 1100000 and up are lobbies).</summary>
        public static int NextQuest(IEnumerable<Mission> imported)
        {
            var used = new HashSet<int>(UsedQuests.Concat(imported.Select(m => m.Quest)).Concat(PsuServer.Generated.Zones.Maps.Select(z => z.Quest)).Select(q => q / 10000));      // and the server's own places' quests (1130000, 1140000: the full game's town rooms, added 2026-12-21)
            for (int q = 103; ; q++) if (q != 110 && q != 112 && !used.Contains(q)) return q * 10000;
        }
        static Dictionary<string, object> D(params object[] kv)
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1] is float f ? (double)f : kv[i + 1];
            return d;
        }
        /// <summary>Each block's boxes numbered 768-1023, each different: a box keeps its number (the server's own boxes theirs), boxes without one or sharing one get free ones.</summary>
        public static void NumberBoxes(Mission m)
        {
            foreach (var blk in m.Boxes.GroupBy(b => b.Block))
            {
                var used = new HashSet<int>();
                var redo = new List<BoxSpot>();
                foreach (var b in blk) if (b.Slot < 768 || b.Slot > 1023 || !used.Add(b.Slot)) redo.Add(b);
                int n = 768;
                foreach (var b in redo) { while (used.Contains(n) && n < 1023) n++; b.Slot = n; used.Add(n); }
            }
        }
        /// <summary>Whether MongoDB already has a mission of this name.</summary>
        public static bool Saved(string name)
        {
            using (var db = Db("-Missions")) return db.All(Missions).Any(d => S(d, "_id") == name);
        }
        /// <summary>Writes one mission into MongoDB, replacing what it had there: its row, its blocks, enemies, doors and rewards, its boxes and (when it has any) its drops.</summary>
        public static void Save(Mission m, string oldName)
        {
            string slug = Slug(m.Name);
            NumberBoxes(m);
            foreach (var g in new IEnumerable<string>[] { m.Enemies.Select(x => x.Id), m.Boxes.Select(x => x.Id), m.Doors.Select(x => x.Id), m.Fences.Select(x => x.Id), m.Things.Select(x => x.Id) })
                if (g.Distinct().Count() != g.Count()) throw new Exception("two things share a name (" + string.Join(", ", g.GroupBy(x => x).Where(x => x.Count() > 1).Select(x => x.Key)) + "): rename one");
            using (var db = Db("-Missions"))
            using (var boxes = Db("-Boxes"))
            using (var drops = Db("-Drops"))
            {
                var sets = new List<object>();
                if (!string.IsNullOrEmpty(oldName) && oldName != m.Name) { sets = db.All(oldName + SetList).Cast<object>().ToList(); Delete(oldName); }
                if (sets.Count > 0) { db.DropCollection(m.Name + SetList); db.Insert(m.Name + SetList, sets); }
                if (!m.NewCounter.Use && Counters.Any(c => c.Number == m.Counter)) m.City = Counters.First(c => c.Number == m.Counter).City;     // a counter lists its own city's missions (counter 4: Neudaiz)
                int top = Array.IndexOf(Ranks, m.MaxRank);
                var ranks = Ranks.Take(top + 1).Select(r => m.Ranks.FirstOrDefault(x => x.Rank == r) ?? RankRow.For(r)).ToList();
                var doc = D("_id", m.Name, "enabled", m.Enabled, "city", m.City, "counter", m.NewCounter.Use ? m.NewCounter.Number : m.Counter, "location", m.Location, "orders", m.Orders,
                    "clearText", m.ClearText, "quest", m.Quest, "maxRank", m.MaxRank, "finishTo", m.FinishTo, "cancelTo", m.CancelTo, "ownDrops", m.Drops.Count > 0, "replaces", m.ServerOwn,
                    "ranks", ranks.Select(r => (object)D("rank", r.Rank, "requiredLevel", r.RequiredLevel, "enemyLevel", r.EnemyLevel, "reward", r.Reward, "partyMin", r.PartyMin, "partyMax", r.PartyMax, "hpPercent", r.EnemyHpPercent, "damagePercent", r.EnemyDamagePercent, "expPercent", r.EnemyExpPercent)).ToList(),
                    "npcs", m.Npcs.Select(n => (object)D("place", n.Place, "model", n.Model, "x", n.X, "y", n.Y, "z", n.Z, "facing", n.Facing, "locked", n.Locked)).ToList(),
                    "keys", m.Keys.Select(k => (object)D("id", k.Id, "block", k.Block, "x", k.X, "y", k.Y, "z", k.Z, "facing", k.Facing, "locked", k.Locked, "kind", k.Number,
                        "appears", k.Appears == KeyAppears.FromTheStart ? "start" : k.Appears == KeyAppears.WhenItsBoxBreaks ? "box" : "fight", "fight", k.Fight, "box", k.Box, "reach", k.Reach, "openReach", k.OpenReach)).ToList(),
                    "objects", m.Things.Select(o => (object)D("id", o.Id, "block", o.Block, "kind", o.Kind, "model", o.Model, "x", o.X, "y", o.Y, "z", o.Z, "facing", o.Facing, "locked", o.Locked, "scale", o.Scale)).ToList(),
                    "models", m.Models.Select(o => (object)o.Row()).ToList(),      // imported models (ModelSpots.cs, added 2026-12-22)
                    "fences", m.Fences.Select(f => (object)D("id", f.Id, "block", f.Block, "x", f.X, "y", f.Y, "z", f.Z, "locked", f.Locked, "x2", f.EndX, "y2", f.EndY, "z2", f.EndZ, "model", f.Model, "wall", f.Wall,
                        "key", f.OpensWithKey, "reach", f.Reach, "afterFight", f.AfterFight ?? "", "terminal", D("x", f.Terminal.X, "y", f.Terminal.Y, "z", f.Terminal.Z, "facing", f.Terminal.Facing, "model", f.Terminal.Model, "locked", f.Terminal.Locked))).ToList(),
                    "drops", m.Drops.Select(d => (object)D("kind", d.Kind, "from", d.From, "item", d.Item.ToLowerInvariant(), "name", d.Name, "percent", d.Percent, "amount", d.Amount, "amountMax", d.AmountMax, "rank", d.Rank, "roll", d.Roll, "table", d.Table)).ToList(),
                    "howTo", "Made with the Level Editor (dev\\Level Editor.exe). Change it there, or here: the server reads this database when it starts. ranks: one row a rank, C up to maxRank. " +
                             "Its blocks, enemies, doors and rewards are the collections named after it; its boxes the boxes' database list of the same name; its drops the drops' lists '<name> - C' and so on.");
                if (m.ServerOwn) doc["howTo"] = "Your version of one of the server's own missions, saved with the Level Editor: the server plays it in place of its own while this row is here. " +
                        "The importer's Restore server's original button takes it out again (and puts the server's boxes back).";
                if (m.NewCounter.Use)
                    doc["newCounter"] = D("place", m.NewCounter.Place, "x", m.NewCounter.X, "y", m.NewCounter.Y, "z", m.NewCounter.Z, "facing", m.NewCounter.Facing, "locked", m.NewCounter.Locked,
                        "name", m.NewCounter.Name.Length > 0 ? m.NewCounter.Name : m.Name, "text", m.NewCounter.Text.Length > 0 ? m.NewCounter.Text : m.Orders, "background", m.NewCounter.Background);
                doc["category"] = m.GuardiansList == MissionCategory.Story ? "story" : m.GuardiansList == MissionCategory.Event ? "event" : m.GuardiansList == MissionCategory.TradeIn ? "trade-in" : "";
                if (!m.RandomLayouts) doc["randomLayouts"] = false;      // said only when off (added 2026-12-23)
                db.Replace(Missions, m.Name, doc);
                void Fill(string list, List<object> rows)
                {
                    db.DropCollection(list);
                    if (rows.Count > 0) db.Insert(list, rows);
                }
                Fill(m.Name + " - Blocks", m.Blocks.Select((b, i) => (object)D("_id", "block-" + (i + 1), "block", i + 1, "map", b.Map, "title", b.Title, "music", b.Music,
                    "x", b.X, "y", b.Y, "z", b.Z, "facing", b.Facing, "spawnLocked", b.SpawnLocked, "spawnFrom", b.SpawnFrom)).ToList());
                Fill(m.Name + " - Enemies", m.Enemies.Select(g => WithKept(D("_id", g.Id, "block", g.Block, "x", g.X, "y", g.Y, "z", g.Z, "facing", g.Facing, "locked", g.Locked, "wake", g.Wake, "walk", g.Walk, "fromBox", g.FromBox ?? "",
                    "sequencing", g.Sequencing && g.SequenceMode == SequencingMode.OneAtATime, "waveSequencing", g.Sequencing && g.SequenceMode == SequencingMode.Waves, "raisesFlag", g.RaisesFlag, "waitsFlag", g.WaitsFlag,
                    "enemies", g.Enemies.Select(KindDoc).ToList(),
                    "waves", (g.Sequencing && g.SequenceMode == SequencingMode.Waves
                        ? g.Waves.Select(w => (object)D("enemies", w.Select(KindDoc).ToList()))
                        : new[] { (object)D("enemies", g.Enemies.Select(KindDoc).ToList()) }).ToList()), g.StoryFlags)).ToList());
                Fill(m.Name + " - Doors", m.Doors.Select(d => WithKept(D("_id", d.Id, "block", d.Block, "kind", d.Kind, "x", d.X, "y", d.Y, "z", d.Z, "facing", d.Facing, "locked", d.Locked, "model", d.Model,
                    "arriveX", d.ArriveX, "arriveY", d.ArriveY, "arriveZ", d.ArriveZ, "arriveFacing", d.ArriveFacing, "radius", d.Radius, "key", d.OpensWithKey == -1 ? 255 : d.OpensWithKey, "afterFight", d.Kind == "end" || d.Kind == "door" || d.Kind == "next" ? d.AfterFight ?? "" : "", "goesOn", d.GoesOn), d.StoryFlags)).ToList());      // door: shut until that group is down (added 2026-12-21)
                Fill(m.Name + LayoutList, string.IsNullOrEmpty(m.Layouts) ? new List<object>() : ((object[])js.DeserializeObject(m.Layouts)).Select(Plain).ToList());
                Fill(m.Name + " - Rewards", m.Rewards.Select((r, i) => (object)D("_id", r.Rank + "-" + i, "rank", r.Rank, "item", r.Item.ToLowerInvariant(), "name", r.Name)).ToList());
                // the server's own boxes list, kept once as it was before the first save over it, for Restore server's original
                if (m.ServerOwn && boxes.All(Backup(m.Name)).Count == 0)
                {
                    var before = boxes.All(m.Name).Cast<object>().ToList();
                    if (before.Count > 0) boxes.Insert(Backup(m.Name), before);
                }
                // and the counter's rows for its ranks (levels, rewards, music), kept once for Restore server's original
                if (m.ServerOwn && db.All(LevelsBackup(m.Name)).Count == 0)
                    using (var main = Db(""))
                    {
                        var before = main.All(m.City + ".Missions").Where(d => S(d, "mission") == m.Name).Cast<object>().ToList();
                        if (before.Count > 0) db.Insert(LevelsBackup(m.Name), before);
                    }
                boxes.DropCollection(m.Name);
                var boxRows = m.Boxes.Select(b => WithKept(D("_id", b.Id, "block", b.Block, "place", slug + "-" + b.Block, "x", b.X, "y", b.Y, "z", b.Z, "facing", b.Facing, "locked", b.Locked, "model", b.Model,
                    "modelName", BoxModelName(b.Model), "hits", b.Hits, "dropTable", b.DropTable, "dropType", b.DropType, "showFlag", b.ShowFlag, "id", b.Slot), b.StoryFlags)).ToList();
                if (boxRows.Count > 0) boxes.Insert(m.Name, boxRows);
                foreach (var r in ranks)
                {
                    string list = m.Name + " - " + (r.Rank == "S" ? "S1" : r.Rank), id = slug + "-" + r.Rank.ToLowerInvariant();
                    if (m.ServerOwn && m.Drops.Count == 0 && !m.HadOwnDrops) continue;     // no drops set here: the server's drop lists (and any edits made in them) stay as they are
                    drops.DropCollection(list);
                    if (m.Drops.Count == 0) continue;     // no drops of its own: the server fills the lists from its enemies' and boxes' usual drops
                    var rows = new List<object>();
                    var enemies = m.Enemies.SelectMany(g => g.Enemies).Select(e => e.Enemy).Distinct().ToList();
                    var mine = m.Drops.Where(d => d.Rank == "All" || d.Rank == r.Rank).ToList();
                    int roll = 0, shared = mine.Select(d => d.Roll).DefaultIfEmpty(0).Max(), n = 0;      // a row's own roll comes after the shared ones (added 2026-12-22)
                    foreach (var d in mine)
                    {
                        roll++;
                        int at = d.Roll > 0 ? d.Roll : shared + roll;
                        string tail = d.Roll > 0 ? ":" + d.Item.ToLowerInvariant() + ":" + (++n) : "";      // rows sharing a roll: one id each
                        if (d.Kind == "box")
                            rows.Add(D("_id", id + ":box:" + (d.Roll > 0 ? d.Table + ":" + d.From : at.ToString()) + tail, "mission", id, "missionTitle", m.Name + " " + r.Rank, "kind", "box", "boxType", int.TryParse(d.From, out int t) ? t : 0, "table", d.Table,
                                "item", d.Item.ToLowerInvariant(), "name", d.Name, "percent", d.Percent, "amount", d.Amount, "amountMax", d.AmountMax, "tier", "Common",
                                "howItWorks", "A broken box rolls its type's table once: percent is this item's chance, and what's left of 100 drops nothing."));
                        else
                            foreach (var e in d.From == "*" || d.From == "" ? enemies : new List<string> { d.From })
                                rows.Add(D("_id", id + ":" + e + ":" + at + tail, "mission", id, "missionTitle", m.Name + " " + r.Rank, "kind", "enemy", "enemy", e, "roll", at,
                                    "item", d.Item.ToLowerInvariant(), "name", d.Name, "percent", d.Percent, "amount", d.Amount, "amountMax", d.AmountMax, "tier", "Common",
                                    "howItWorks", "Each roll of a defeated enemy gives at most one item: percent is this item's chance in its roll, and what's left of 100 drops nothing."));
                    }
                    if (rows.Count > 0) drops.Insert(list, rows);
                }
            }
        }
        static string Backup(string name) => name + " (the server's, before your version)";
        static string LevelsBackup(string name) => name + " - the server's counter rows, before your version";
        /// <summary>
        /// Takes a mission out of MongoDB. For one of the server's own (serverOwn) that is Restore server's original: its boxes list goes back to
        /// what it was before the first save over it (none kept: emptied, and the server writes its own boxes again at its next start), and its
        /// drop lists are only emptied (the server fills them again) when the saved version had drops of its own.
        /// </summary>
        public static void Delete(string name, bool serverOwn = false, bool ownDrops = true, string city = null)
        {
            using (var db = Db("-Missions"))
            using (var boxes = Db("-Boxes"))
            using (var drops = Db("-Drops"))
            {
                db.Delete(Missions, name);
                if (serverOwn && city != null)
                    using (var main = Db(""))
                    {
                        // the counter's rows as they were before the first save over it; none kept: taken out, and the server writes its own at its next start
                        string list = city + ".Missions";
                        var before = db.All(LevelsBackup(name));
                        foreach (var d in main.All(list).Where(d => S(d, "mission") == name)) main.Delete(list, S(d, "_id"));
                        foreach (var d in before) main.Replace(list, S(d, "_id"), d);
                        db.DropCollection(LevelsBackup(name));
                    }
                foreach (var part in new[] { " - Blocks", " - Enemies", " - Doors", " - Rewards", LayoutList, SetList }) db.DropCollection(name + part);
                boxes.DropCollection(name);
                if (serverOwn)
                {
                    var before = boxes.All(Backup(name)).Cast<object>().ToList();
                    if (before.Count > 0) boxes.Insert(name, before);
                    boxes.DropCollection(Backup(name));
                }
                if (!serverOwn || ownDrops)
                    foreach (var r in Ranks) drops.DropCollection(name + " - " + (r == "S" ? "S1" : r));
            }
        }
    }
}
