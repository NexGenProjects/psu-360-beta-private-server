using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using PsuServer.Data;
using PsuServer.Generated;
using PsuServer.Net;

namespace PsuServer.Servers
{
    /// <summary>
    /// A boss fight, run the way the beta's own offline server runs it (TBossParmDragonServer, MODLOG "0.6.72" and "0.6.73"). The boss's gate makes it in
    /// every player's game (C2S 1105), asks to start (1112, answered 1113) and reports the boss ready (1102 kind 1); the server then sends its entrance (1109,
    /// kind 1). After that the boss only moves when told: each game reports a finished move (1103 {u32, kind, step}), and once every player has (or
    /// report_wait has passed since the first) the server sends the next move, picked from group n of boss_moves after a move of type n (group 0 after the
    /// entrance), with an aim (1104) at one player first. Hits on it go through Lobby.Attack like any creature's (Lobby.AddBoss); at 0 HP the server sends
    /// kind 3, its death, which the gate turns into flag_defeat.
    /// </summary>
    sealed partial class BossFight
    {
        const int ActionSize = 0x64, Slots = 10;
        const ushort Entrance = 1, Death = 3, Move = 5;
        const int ToggleParts = 5, PartsOff = 0x10;    // move types that change which motion lists play (823B61E8)

        readonly Zones.Boss boss;
        readonly Lobby place;
        readonly byte[] id;
        readonly Random dice = new Random();
        readonly HashSet<ushort> reported = new HashSet<ushort>();
        readonly object gate = new object();
        readonly Timer clock;
        uint seq;
        ushort kind, step;
        int partMode;
        bool entered, dead;
        DateTime sentAt, firstReport;
        float seconds;

        // The boss's own scenes (bosses.json cutscene and defeat_scene, played by the boss in each game, added 2026-12-23)
        const float SceneSeconds = 12;                              // every boss scene's timeline is 300 frames (10 s); 2 more for loading and the fade
        static readonly HashSet<BossFight> clearing = new HashSet<BossFight>();     // fights whose defeat scene is playing: kept here until the mission is cleared
        readonly HashSet<ushort> made = new HashSet<ushort>();      // the players whose game has made the boss
        readonly HashSet<ushort> entranceSent = new HashSet<ushort>();   // the players whose game has been sent the entrance
        Timer clearClock;

        public float X, Y, Z;
        public ushort Dir;      // the boss's facing from its 1101 (added 2026-12-11; the Gyaos style measures angles from it)

        // Gyaos style (added 2026-12-11, Onmagoug: the beta's offline TBossDaiGyaosServer, 823B8B28 / 823B8698 / 823B7928 / 823B8FD0; ~/psu-work/scratch_onma/spec.md)
        readonly bool gyaos;
        readonly bool gargoil;      // Dimmagolus (boss table row 3, TBossSandGargoil): the same fight under its own message numbers, and step 13, its tornado (added 2026-12-23)
        readonly Zones.GyaosForm form;
        int maxHp, lastHp, stagger, picks, point, targetLid = -1;
        float aimX, aimY, aimZ;

        BossFight(Zones.Boss boss, Lobby place, byte[] id, float x, float y, float z)
        {
            this.boss = boss; this.place = place; this.id = id;
            partMode = boss.PartMode;
            gyaos = boss.Style == "gyaos";
            gargoil = gyaos && boss.Kind == 3;
            if (gyaos) { form = Zones.GyaosForms.FirstOrDefault(f => f.Id == boss.Arena) ?? Zones.GyaosForms.First(f => f.Boss == boss.Moves && f.Form == boss.Form);      /* arena: a gyaos_forms row with that map's own points (added 2026-12-23) */ stagger = form.Stagger; }
            else if (boss.Style == "dragon" && (dragon = Zones.DragonForms.FirstOrDefault(f => f.Id == boss.Arena) ?? Zones.DragonForms.FirstOrDefault(f => f.Boss == boss.Moves)) != null) enrageLeft = dragon.EnrageCount;      // its own think: BossFight.Dragon.cs (added 2026-12-23)
            else if (boss.Style == "robot") robot = Zones.RobotForms.First(f => f.Boss == boss.Moves);      // BossFight.Robot.cs (added 2026-12-23)
            X = x; Y = y; Z = z;
            if (boss.Style == "fakis2") fakis2 = new Fakis2(this, x, z);      // BossFight.DulkFakis2.cs (added 2026-12-23)
            else if (boss.Style == "fakis1") fakis = NewFakis();      // Dulk Fakis, first form: BossFight.Fakis1.cs (added 2026-12-23)
            clock = new Timer(_ => Tick(), null, fakis != null ? FakisClockMs : 500, fakis != null ? FakisClockMs : 500);
        }

        public bool Dead { get { return dead; } }

        /// <summary>The gate has made the boss (1105: its 12-byte name, then where it stands). Its health comes from the mission's creature level + level_bonus.</summary>
        public static BossFight Made(Lobby place, byte[] p)
        {
            var boss = Zones.Bosses.FirstOrDefault(b => b.Place == place.Map.Id);
            if (boss == null) return null;
            bool where = p.Length >= 0x44;
            var f = new BossFight(boss, place, R.Bytes(p, 0x2C, 12), where ? R.F32(p, 0x38) : 0, where ? R.F32(p, 0x3C) : 0, where ? R.F32(p, 0x40) : 0);
            int level = ZoneFiles.EnemyLevelOf(place.Map.Quest) + boss.LevelBonus;
            var rates = new Zones.Enemy { Id = boss.Id, Name = boss.Id, AtpLow = 0.9f, HpRate = boss.HpRate, AtpRate = boss.AtpRate, DfpRate = boss.DfpRate, AtaRate = boss.AtaRate,
                EvpRate = boss.EvpRate, LuckRate = boss.LuckRate, ExpRate = boss.ExpRate };
            var row = boss.Param != null ? OwnStats(boss, rates, level) : Combat.AtLevel(rates, Math.Max(2, level));
            place.AddBoss((uint)boss.HitFirst, (uint)boss.HitLast, row);
            f.maxHp = f.lastHp = place.BossHp((uint)boss.HitFirst);
            Log.Info("boss " + boss.Id + " made at " + f.X + "," + f.Y + "," + f.Z + ": level " + level + ", HP " + place.BossHp((uint)boss.HitFirst));
            return f;
        }

        /// <summary>A boss with its own Param file's numbers (bosses.json param, added 2026-12-23): each stat its base + growth x level, the level held to
        /// 1-200 as the file's first word says (823B3968), and its element.</summary>
        static Zones.Enemy OwnStats(Zones.Boss boss, Zones.Enemy rates, int level)
        {
            level = Math.Min(200, Math.Max(1, level));
            Func<int, int> at = i => (int)(boss.Param[i][0] + boss.Param[i][1] * level);
            rates.Hp = Math.Max(1, at(0)); rates.Atp = at(1); rates.Dfp = at(2); rates.Ata = at(3); rates.Evp = at(4); rates.Luck = at(5); rates.Exp = at(6);
            rates.Element = boss.Element; rates.ElementPercent = (byte)Math.Min(100, at(7));
            return rates;
        }

        public bool Names(byte[] p) { return p.Length >= 0x38 && R.Bytes(p, 0x2C, 12).SequenceEqual(id); }

        /// <summary>A boss that runs on its server class's own clock and dies by the hit's answer: no entrance (1109 / 110A), no reports of finished moves, no death message (added 2026-12-23).</summary>
        bool OwnClock { get { return robot != null || fakis != null || fakis2 != null; } }

        /// <summary>1112 from one player's game: the boss is there and its start scene may play (added 2026-12-23).</summary>
        public void Asked() { lock (gate) fakis2?.Asked(); }

        /// <summary>1106 from one player's game: the boss's start scene is over (added 2026-12-23).</summary>
        public void Started(ushort lid) { lock (gate) { fakis2?.Started(lid); RobotStarted(lid); } }

        /// <summary>1105 from one player: their game has the boss from here on (added 2026-12-23).</summary>
        public void MadeBy(ushort lid) { lock (gate) { made.Add(lid); entranceSent.Remove(lid); } }

        /// <summary>
        /// 1102: the boss's state in one game. Kind 1 (started by its gate, waiting) gets the entrance, once. A player whose game made the boss only after the
        /// entrance went out gets one of their own (added 2026-12-23): without it their gate never starts, and the entrance scene would play at the boss's death.
        /// </summary>
        public void Ready(Session s, ushort reportedKind)
        {
            lock (gate)
            {
                if (OwnClock || reportedKind != Entrance || dead) return;
                if (entered)
                {
                    if (!entranceSent.Add(s.Lid)) return;
                    if (gyaos) s.Conn.Send(Stamp(GyaosEntranceFor(s, GyaosEntranceBody()), s));
                    else s.Conn.Send(Stamp(MoveFor(s, EntranceBody()), s));
                    Log.Info("boss " + boss.Id + " entrance for a late player " + s.Lid);
                    return;
                }
                entered = true;
                entranceSent.UnionWith(made);
                entranceSent.Add(s.Lid);
                if (gyaos) GyaosEntrance();
                else Send(Entrance, 0, 0, 0, new List<float[]>());
                Log.Info("boss " + boss.Id + " entrance sent");
            }
        }

        /// <summary>1103: one game's boss finished a move. The next comes when all have, or report_wait after the first.</summary>
        public void Finished(ushort lid, ushort doneKind, ushort doneStep)
        {
            lock (gate)
            {
                if (OwnClock || dead || !entered || doneKind != kind || doneStep != step) return;
                if (reported.Count == 0) firstReport = DateTime.UtcNow;
                reported.Add(lid);
                if (reported.Count >= place.Players.Count) Next();
            }
        }

        /// <summary>After each batch of hits: at 0 HP the boss dies in every game.</summary>
        public void AfterHits(byte[] hits = null)
        {
            lock (gate)
            {
                int hp = place.BossHp((uint)boss.HitFirst);
                if (gyaos && !dead && hp > 0) { Stagger(lastHp - hp); lastHp = hp; }
                if (fakis != null && !dead && hp > 0) { FakisHits(hits, lastHp - hp); lastHp = hp; }
                if (dead || hp != 0) return;
                dead = true;
                clock.Dispose();
                if (gyaos) GyaosSend(Death, 0, 0, 0, 0, null);
                else if (!OwnClock) Send(Death, 0, 0, 0, new List<float[]>());      // the others fall by the dead flag in the hit's own answer, 0E07 (added 2026-12-23)
                Log.Info("boss " + boss.Id + " defeated, death sent");
                if (ZoneFiles.SceneInGame(boss.DefeatScene)) ClearAfterScene();
                else place.BossDefeated();
            }
        }

        /// <summary>
        /// The defeat scene plays in every game first, then the mission is cleared and its result shown, as the full game's scripts wait for the scene's end
        /// (cwFade_Boss_Rtm_To_Result). Someone leaving the block, or finishing through its last door, clears it at once, so nobody misses the result. Added 2026-12-23.
        /// </summary>
        void ClearAfterScene()
        {
            int here = place.Players.Count;
            var fell = DateTime.UtcNow;
            lock (clearing) clearing.Add(this);
            clearClock = new Timer(_ =>
            {
                if ((DateTime.UtcNow - fell).TotalSeconds >= SceneSeconds || place.Players.Count < here) ClearNow();
            }, null, 250, 250);
        }

        /// <summary>The clear that waits for the defeat scene, now; nothing when none waits.</summary>
        public void ClearNow()
        {
            lock (clearing) if (!clearing.Remove(this)) return;
            clearClock?.Dispose();
            place.BossDefeated();
        }

        public void Stop() { lock (gate) { dead = true; clock.Dispose(); } }

        void Tick()
        {
            lock (gate)
            {
                if (dead) return;
                if (place.Players.Count == 0) { Stop(); return; }
                if (robot != null) { RobotTick(); return; }
                if (fakis != null) { FakisTick(); return; }
                if (fakis2 != null) { fakis2.Tick(); return; }
                if (!entered) return;
                var now = DateTime.UtcNow;
                if (kind == Entrance && ZoneFiles.SceneInGame(boss.Cutscene) && (now - sentAt).TotalSeconds < SceneSeconds) return;      // the entrance scene is still playing in someone's game (a move would cut it short), added 2026-12-23
                if (reported.Count > 0 && (now - firstReport).TotalSeconds >= boss.ReportWait) Next();
                else if (reported.Count == 0 && (now - sentAt).TotalSeconds >= seconds + boss.MoveWait) Next();     // no game reported: keep the fight going
            }
        }

        /// <summary>The next move: group n after a move of type n, group 0 after the entrance (823B61E8); one of its moves at random (the offline server tests each move's conditions, not ported).</summary>
        void Next()
        {
            if (gyaos) { GyaosNext(); return; }
            if (dragon != null) { DragonNext(); return; }
            int group = kind == Move ? step : 0;
            var moves = Zones.BossMoves.Where(m => m.Boss == boss.Moves && m.Group == group).ToList();
            if (moves.Count == 0) moves = Zones.BossMoves.Where(m => m.Boss == boss.Moves && m.Group == 0).ToList();
            var move = moves[dice.Next(moves.Count)];
            Aim();
            Send(Move, (ushort)move.Type, move.F1, move.Seconds, Steps(move));
            if (move.Type == ToggleParts) partMode ^= 1;
            else if (move.Type == PartsOff) partMode = 0;
            Log.Info("boss " + boss.Id + " move " + move.Id + " (type " + move.Type + ", " + move.Seconds + " s)");
        }

        /// <summary>The move's motions: each part's list merged by time, the head left out in part mode 0 and the body in part mode 1 (823B5630).</summary>
        List<float[]> Steps(Zones.BossMove move)
        {
            var steps = new List<float[]>();
            int[] lists = { move.Head, move.Body, move.Tail };
            for (int part = 0; part < 3; part++)
            {
                if (partMode != BothHeads && part == (partMode == 0 ? 0 : 1)) continue;      // De Ragnus moves both heads at once (823B4B50, added 2026-12-23)
                var list = Zones.BossMotions.FirstOrDefault(m => m.Boss == boss.Moves && m.Part == part && m.Index == lists[part]);
                if (list == null) continue;
                foreach (var s in list.Steps) steps.Add(new[] { s[0], part, s[1] });
            }
            return steps.OrderBy(s => s[0]).Take(Slots).ToList();
        }

        /// <summary>1104: where the boss aims, a player's spot in slot 0.</summary>
        void Aim()
        {
            var players = place.Players.Where(x => x.Character != null).ToList();
            if (players.Count == 0) return;
            var c = players[dice.Next(players.Count)].Character;
            foreach (var o in place.Players) o.Conn.Send(Stamp(BossAim.Build(o.Gid, id, c.X, c.Y, c.Z), o));
        }

        void Send(ushort newKind, ushort newStep, float f1, float secs, List<float[]> steps)
        {
            var a = new byte[ActionSize];
            W.U32(a, 0, (uint)steps.Count);
            W.F32(a, 4, f1);
            W.F32(a, 8, secs);
            W.U32(a, 0xC, seq++);
            W.U16(a, 0x10, newKind);
            W.U16(a, 0x12, newStep);
            for (int i = 0; i < steps.Count; i++)
            {
                W.F32(a, 0x14 + i * 8, steps[i][0]);
                a[0x18 + i * 8] = (byte)steps[i][1];
                a[0x19 + i * 8] = (byte)steps[i][2];
            }
            kind = newKind; step = newStep; seconds = secs;
            reported.Clear();
            sentAt = DateTime.UtcNow;
            foreach (var o in place.Players)
                o.Conn.Send(Stamp(MoveFor(o, a), o));
        }

        /// <summary>A dragon's action for one player: 1109, or the same body under the boss's own command (dragon_forms, added 2026-12-23).</summary>
        byte[] MoveFor(Session o, byte[] a)
        {
            var p = BossMove.Build(o.Gid, id, a);
            if (dragon != null) p[5] = (byte)dragon.Command;
            return p;
        }

        static byte[] Stamp(byte[] p, Session o) { W.U16(p, 8, o.Lid); return p; }

        // ---------------- Gyaos style (Onmagoug), added 2026-12-11; Dimmagolus's own server class (823BA2B0) differs only in message numbers and step 13 (2026-12-23) ----------------
        const ushort Swarm = 11, Strikes = 12, Tornado = 13, Pair = 18, StaggerShort = 8, StaggerLong = 20;

        /// <summary>One player the boss can measure against: its seat, where it stands, its distance and angle (degrees, s16 from the boss's facing).</summary>
        sealed class Mark { public int Lid; public float X, Y, Z, Dist, Angle; }

        List<Session> Live() => place.Players.Where(x => x.Character != null).ToList();

        Mark MarkOf(Session o)
        {
            var c = o.Character;
            float dx = c.X - X, dz = c.Z - Z;
            return new Mark { Lid = o.Lid, X = c.X, Y = c.Y, Z = c.Z, Dist = (float)Math.Sqrt(dx * dx + dz * dz), Angle = Rel(dx, dz) * 360f / 65536f };
        }

        /// <summary>The angle from the boss's facing to a direction, in 1/65536 turns (s16), as 823B8698 measures it.</summary>
        short Rel(float dx, float dz) => unchecked((short)((int)(Math.Atan2(dx, dz) * 65536.0 / (2 * Math.PI)) - Dir));

        /// <summary>The entrance (110A): the action (kind 1), the arena's point 0, the arena record +0x10..+0x1C, the form's three 4-byte entries.</summary>
        byte[] GyaosEntranceBody()
        {
            var b = new byte[60];
            Action(b, 0, 0, 0, Entrance, 0);
            var p0 = form.Points[0];
            W.F32(b, 0x14, p0[0]); W.F32(b, 0x18, p0[1]); W.F32(b, 0x1C, p0[2]);
            for (int i = 0; i < 4; i++) W.F32(b, 0x20 + 4 * i, form.ArenaData[4 + i]);
            for (int i = 0; i < 3 && i < form.Summons.Length; i++) for (int k = 0; k < 4; k++) b[0x30 + 4 * i + k] = (byte)form.Summons[i][k];
            return b;
        }

        /// <summary>The entrance as this boss's game class listens for it: 110A, or Dimmagolus's 110B.</summary>
        byte[] GyaosEntranceFor(Session o, byte[] b) => gargoil ? BossGargoilEntrance.Build(o.Gid, id, b) : BossGyaosEntrance.Build(o.Gid, id, b);

        /// <summary>A late player's entrance of the dragon style (kind 1, no motions), added 2026-12-23.</summary>
        byte[] EntranceBody()
        {
            var a = new byte[ActionSize];
            W.U32(a, 0xC, seq++);
            W.U16(a, 0x10, Entrance);
            return a;
        }

        void GyaosEntrance()
        {
            var b = GyaosEntranceBody();
            kind = Entrance; step = 0; seconds = 0;      // the first move waits for the entrance (scene and all) to be reported done; before 2026-12-23 it followed within half a second
            reported.Clear();
            sentAt = DateTime.UtcNow;
            Broadcast(o => GyaosEntranceFor(o, b));
            Log.Info("boss " + boss.Id + " entrance sent (gyaos, form " + form.Form + ")");
        }

        /// <summary>The next move (823B8F10 / 823B8B28): group n after a move of type n, first_group after the entrance; the first move of the group whose
        /// conditions pass and whose target rule finds a target. None: step 1 after a ground step (1, 9, 10, 11), else step 0, for 5 s.</summary>
        void GyaosNext()
        {
            int group = kind == Move ? step : form.FirstGroup;
            var moves = Zones.GyaosMoves.Where(m => m.Boss == boss.Moves && m.Form == form.Form).ToList();
            if (!moves.Any(m => m.Group == group)) group = 0;
            picks++;
            var players = Live().Select(MarkOf).ToList();
            var r1 = players.OrderBy(m => m.Dist).FirstOrDefault();
            var r2 = players.OrderByDescending(m => m.Dist).FirstOrDefault();
            var r3 = players.FirstOrDefault(m => m.Lid == targetLid);
            var r4 = players.OrderByDescending(m => Math.Abs(m.Angle)).FirstOrDefault();
            var r5 = players.OrderBy(m => Math.Abs(m.Angle)).FirstOrDefault();
            var marks = new[] { r1, r2, r3, r4, r5 };
            int lastTried = step;
            foreach (var m in moves.Where(x => x.Group == group).OrderBy(x => x.Order))
            {
                lastTried = m.Type;
                if (!Allowed(m, r1, r3) || !Conditions(m, marks)) continue;
                int target = -1; int newPoint = point;
                if (!Target(m, players, marks, ref target, ref newPoint)) continue;
                targetLid = target; point = newPoint;
                if (m.Type == 6 && stagger == 0) stagger = form.Stagger;
                if (m.Reset == 1) picks = 0;
                GyaosAim((ushort)m.Type, players);
                GyaosSend(Move, (ushort)m.Type, m.A, m.Seconds, m.C, m);
                Log.Info("boss " + boss.Id + " move " + m.Id + " (type " + m.Type + ", " + m.Seconds + " s, target " + target + ", point " + point + ")");
                return;
            }
            ushort idle = (ushort)(lastTried == 1 || lastTried >= 9 && lastTried <= 11 ? 1 : 0);
            targetLid = -1;
            GyaosAim(idle, players);
            GyaosSend(Move, idle, 0, 5f, 0, null);
            Log.Info("boss " + boss.Id + " no move fits in group " + group + ": step " + idle + " for 5 s");
        }

        /// <summary>823B8B28's guard: moves of type 3-5, 9-15 or 19 need the nearest player for rules 1, 2, 4-10 and a current target for 3, 11, 12.</summary>
        static bool Allowed(Zones.GyaosMove m, Mark r1, Mark r3)
        {
            bool guarded = m.Type >= 3 && m.Type <= 5 || m.Type >= 9 && m.Type <= 15 || m.Type == 19;
            if (!guarded) return true;
            if ((m.Target == 1 || m.Target == 2 || m.Target >= 4 && m.Target <= 10) && r1 == null) return false;
            if ((m.Target == 3 || m.Target == 11 || m.Target == 12) && r3 == null) return false;
            return true;
        }

        /// <summary>823B8698: every condition {ref, kind, sense} must pass (sense 0 value >= ref, 1 value <= ref, 2 equal, 3 not equal); kind 0 passes the rest.</summary>
        bool Conditions(Zones.GyaosMove m, Mark[] marks)
        {
            foreach (var c in m.Conditions)
            {
                float refv = c[0]; int k = (int)c[1], sense = (int)c[2];
                if (k == 0) return true;
                float v;
                if (k >= 1 && k <= 5) { var r = marks[k - 1]; if (r == null) return false; v = r.Dist; refv *= 10; }
                else if (k >= 6 && k <= 10) { var r = marks[k - 6]; if (r == null) return false; v = r.Angle; }
                else if (k >= 11 && k <= 15) { var r = marks[k - 11]; if (r == null) return false; v = Math.Abs(r.Angle); }
                else if (k == 16) { if (marks[2] == null) return false; continue; }
                else if (k == 17) { if (marks[0] == null) return false; continue; }
                else if (k == 18) { v = point; refv -= 1; }
                else if (k == 19) v = maxHp > 0 ? 100f * place.BossHp((uint)boss.HitFirst) / maxHp : 100f;
                else if (k == 20) v = (float)(dice.NextDouble() * 100);
                else if (k == 21) { if (stagger != 0) return false; continue; }
                else if (k == 22) v = picks;
                else continue;
                bool ok = sense == 0 ? v >= refv : sense == 1 ? v <= refv : sense == 2 ? v == refv : sense == 3 ? v != refv : false;
                if (!ok) return false;
            }
            return true;
        }

        /// <summary>823B7928's target rules: 0 none (aim at the stored point), 1-5 a measured player, 6 a random one, 7-14 an arena point near/far from a
        /// player or the boss inside a cone, 15 a random other point, 16 the move's point, 17 the next point. False: the move is skipped.</summary>
        bool Target(Zones.GyaosMove m, List<Mark> players, Mark[] marks, ref int target, ref int newPoint)
        {
            int rule = m.Target, n = form.Points.Length;
            if (rule == 0) return true;
            if (rule >= 1 && rule <= 5) { if (marks[rule - 1] != null) target = marks[rule - 1].Lid; return true; }
            if (rule == 6) { if (players.Count == 0) return false; target = players[dice.Next(players.Count)].Lid; return true; }
            int chosen = -1;
            if (rule >= 7 && rule <= 14)
            {
                Mark from = rule <= 8 ? marks[0] : rule <= 10 ? marks[1] : rule <= 12 ? marks[2] : null;
                if (rule <= 12 && from == null) return false;
                float fx = from?.X ?? X, fz = from?.Z ?? Z;
                int off = rule == 14 ? (m.Type == 3 ? -0x4000 : m.Type == 4 ? 0x4000 : 0) : 0;
                var cands = Enumerable.Range(0, n).Where(i => i != point && Math.Abs((int)unchecked((short)(Rel(form.Points[i][0] - X, form.Points[i][2] - Z) + off))) < 28672)
                    .OrderBy(i => Sq(form.Points[i][0] - fx) + Sq(form.Points[i][2] - fz)).ToList();
                bool near = rule == 7 || rule == 9 || rule == 11 || rule == 13;
                if (cands.Count > 0) chosen = near ? cands[0] : cands[cands.Count - 1];
                if (rule == 7) { if (chosen >= 0) return false; return true; }      // inverted in the game (unused by this think)
                if (chosen < 0) return false;
            }
            else if (rule == 15) { if (n == 0) return false; chosen = dice.Next(n); if (chosen == point) chosen = (chosen + 1) % n; }
            else if (rule == 16) chosen = ((m.Point % n) + n) % n;
            else if (rule == 17) chosen = (point + 1) % n;
            else return false;
            newPoint = chosen;
            aimX = form.Points[chosen][0]; aimY = 70f; aimZ = form.Points[chosen][2];
            return true;
        }

        static float Sq(float v) => v * v;

        /// <summary>1104 before each move: the target player's spot, else the stored point; mask bit 0 (snap to the floor) for steps 1, 9, 10, 11.</summary>
        void GyaosAim(ushort newStep, List<Mark> players)
        {
            var t = players.FirstOrDefault(x => x.Lid == targetLid);
            float x = t?.X ?? aimX, y = t?.Y ?? aimY, z = t?.Z ?? aimZ;
            bool floor = newStep == 1 || newStep >= 9 && newStep <= 11;
            Broadcast(o => { var p = BossAim.Build(o.Gid, id, x, y, z); if (floor) W.U16(p, 58, 1); return p; });
        }

        /// <summary>823B8FD0: damage during a move wears the stagger counter down; at 0 (not during steps 5, 8, 18, 20) the boss staggers: step 20 after an air
        /// step (1, 9-11, 16, 17, 21 on), else step 8, for the form's stagger seconds. A type-6 move re-arms the counter.</summary>
        void Stagger(int lost)
        {
            if (lost <= 0 || kind != Move || stagger <= 0) return;
            stagger = Math.Max(0, stagger - lost);
            if (stagger > 0 || step == 5 || step == StaggerShort || step == Pair || step == StaggerLong) return;
            ushort to = (ushort)(step == 1 || step >= 9 && step <= 11 || step == 16 || step == 17 || step >= 21 ? StaggerLong : StaggerShort);
            targetLid = -1;
            GyaosSend(Move, to, 0, form.StaggerSeconds, 0, null);
            Log.Info("boss " + boss.Id + " staggered: step " + to);
        }

        static void Action(byte[] b, float a, float secs, float c, ushort newKind, ushort newStep, uint s = 0)
        {
            W.F32(b, 0, a); W.F32(b, 4, secs); W.F32(b, 8, c); W.U32(b, 0xC, s); W.U16(b, 0x10, newKind); W.U16(b, 0x12, newStep);
        }

        /// <summary>A Gyaos move: 1116 for step 11 (every player's spot), 1117 for step 12 (strike points), 1118 for step 18 (two players), else 1114.
        /// Dimmagolus's (added 2026-12-23): 111B, 111C, 111E, 111D for step 13 (its tornado), else 1119.</summary>
        void GyaosSend(ushort newKind, ushort newStep, float a, float secs, float c, Zones.GyaosMove m)
        {
            uint s = seq++;
            kind = newKind; step = newStep; seconds = secs;
            reported.Clear();
            sentAt = DateTime.UtcNow;
            var players = Live();
            if (newKind == Move && newStep == Swarm && players.Count > 0)
            {
                int n = Math.Min(12, players.Count);
                var b = new byte[180];
                Action(b, a, secs, c, newKind, newStep, s);
                W.U32(b, 0x14, (uint)n);
                for (int i = 0; i < 3; i++) W.F32(b, 0x18 + 4 * i, form.Step11[i]);
                for (int i = 0; i < n; i++) { var ch = players[i].Character; W.F32(b, 0x24 + 12 * i, ch.X); W.F32(b, 0x28 + 12 * i, ch.Y); W.F32(b, 0x2C + 12 * i, ch.Z); }
                Broadcast(o => Cut(gargoil ? BossGargoilSwarm.Build(o.Gid, id, b) : BossGyaosSwarm.Build(o.Gid, id, b), 0x5C + 12 * n));
            }
            else if (newKind == Move && newStep == Strikes && players.Count > 0)
            {
                var pts = StrikePoints(players);
                var b = new byte[184];
                Action(b, a, secs, c, newKind, newStep, s);
                for (int i = 0; i < 4; i++) W.F32(b, 0x14 + 4 * i, form.Step12[i]);
                b[0x24] = (byte)pts.Count; b[0x25] = (byte)form.Step12Bytes[1];
                for (int i = 0; i < pts.Count; i++) { W.F32(b, 0x28 + 12 * i, pts[i][0]); W.F32(b, 0x2C + 12 * i, pts[i][1]); W.F32(b, 0x30 + 12 * i, pts[i][2]); }
                Broadcast(o => Cut(gargoil ? BossGargoilStrikes.Build(o.Gid, id, b) : BossGyaosStrikes.Build(o.Gid, id, b), 0x60 + 12 * pts.Count));
            }
            else if (newKind == Move && newStep == Tornado && gargoil)
            {
                var b = new byte[48];       // the form's 0x1C bytes at +0x20: four floats, two whole numbers, four bytes (823B9E88)
                Action(b, a, secs, c, newKind, newStep, s);
                for (int i = 0; i < 4; i++) W.F32(b, 0x14 + 4 * i, form.Step13[i]);
                for (int i = 0; i < 2; i++) W.U32(b, 0x24 + 4 * i, (uint)form.Step13Ints[i]);
                for (int i = 0; i < 4; i++) b[0x2C + i] = (byte)form.Step13Ints[2 + i];
                Broadcast(o => BossGargoilTornado.Build(o.Gid, id, b));
            }
            else if (newKind == Move && newStep == Pair && m != null && form.List18.Length > 0)
            {
                var row = form.List18[((m.List18 % form.List18.Length) + form.List18.Length) % form.List18.Length];
                var b = new byte[36];
                Action(b, a, secs, c, newKind, newStep, s);
                W.F32(b, 0x14, row[0]);
                for (int k = 0; k < 4; k++) b[0x18 + k] = (byte)row[1 + k];
                W.U32(b, 0x1C, players.Count > 0 ? (uint)dice.Next(players.Count) : 0xFFFFFFFF);
                W.U32(b, 0x20, players.Count > 0 ? (uint)dice.Next(players.Count) : 0xFFFFFFFF);
                Broadcast(o => gargoil ? BossGargoilPair.Build(o.Gid, id, b) : BossGyaosPair.Build(o.Gid, id, b));
            }
            else
            {
                var b = new byte[20];
                Action(b, a, secs, c, newKind, newStep, s);
                Broadcast(o => gargoil ? BossGargoilMove.Build(o.Gid, id, b) : BossGyaosMove.Build(o.Gid, id, b));
            }
        }

        /// <summary>823B7600: the strike points of step 12: every player's spot, then points around the players (radius the form's +0x10) kept inside the arena
        /// circle (else a random point in it), shuffled; as many as the form's count byte.</summary>
        List<float[]> StrikePoints(List<Session> players)
        {
            float cx = form.ArenaData[0], cz = form.ArenaData[1], radius = form.ArenaData[2], around = form.Step12[1];
            int total = Math.Max(players.Count, form.Step12Bytes[0]);
            var pts = players.Take(total).Select(o => new[] { o.Character.X, o.Character.Y, o.Character.Z }).ToList();
            for (int k = pts.Count; k < total; k++)
            {
                var c = players[k % players.Count].Character;
                double r = dice.NextDouble() * around, ang = dice.Next(65536) * 2 * Math.PI / 65536;
                float x = (float)(Math.Cos(ang) * r + c.X), z = (float)(Math.Sin(ang) * r + c.Z);
                if (Sq(x - cx) + Sq(z - cz) < radius * radius) pts.Add(new[] { x, 0f, z });
                else { r = dice.NextDouble() * radius; ang = dice.Next(65536) * 2 * Math.PI / 65536; pts.Add(new[] { (float)(Math.Cos(ang) * r) + cx, 0f, (float)(Math.Sin(ang) * r) + cz }); }
            }
            for (int i = 0; i < pts.Count - 1; i++) { int j = i + dice.Next(pts.Count - i); var t = pts[i]; pts[i] = pts[j]; pts[j] = t; }
            return pts;
        }

        static byte[] Cut(byte[] p, int size) { Array.Resize(ref p, size); W.U32(p, 0, (uint)size); return p; }

        void Broadcast(Func<Session, byte[]> build) { foreach (var o in place.Players) o.Conn.Send(Stamp(build(o), o)); }
    }
}
