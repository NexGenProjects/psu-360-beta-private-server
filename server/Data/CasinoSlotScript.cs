using System;
using PsuServer.Generated;

namespace PsuServer.Data
{
    /// <summary>
    /// A game at a slot machine with its close-up (added 2026-12-24). Script call 293 is ours (tools/slot_patch.py): one number, its top byte says what; a game
    /// without the patch answers 0 to anything. A puts a coin in, Y starts, B leaves, as online. Whatever happens on the way (no answer, a refusal, the
    /// close-up gone), the way out is the same: the close-up closed, the camera given back, then the routine's own end gives the controls back.
    /// </summary>
    public static partial class CasinoScript
    {
        const int Close = 1, Pad = 2, Lines = 3, Win = 4, Turn = 5, Stop = 6, Moving = 7, Fever = 8, Open = 0;       // slot_patch.OPS
        const int SlotCall = 293, CameraSet = 219, CameraRelease = 221;
        const uint Tick = 0x55, PushFloat = 0x03;
        const float SceneY = 3000, CameraFar = 200;         // where the machine stands (lobby_objects casino-slot-*) and how far before it the online picture is taken
        static readonly int[] LinesIn = { 0, 0x21, 0xE7, 0x3FF };        // the lines and lamps of 0 to 3 coins: five bits lines, five bits lamps

        sealed partial class Writer
        {
            public void Float(float f) { words.Add(PushFloat); words.Add(BitConverter.ToUInt32(BitConverter.GetBytes(f), 0)); }
            /// <summary>Our script call; its answer is left on the stack.</summary>
            public void Slot(int what, int value = 0) { Num(what << 24 | value); Sys(SlotCall); }
            public void Set(int id, int value) { Num(id); Num(value); Call(SetNumber); }
            /// <summary>On if the number on the stack has the bit (and it is dropped), else it stays and the script goes on.</summary>
            public void JumpIfBit(int bit, string label, string next) { Op(Dup); Num(bit); Op(And); JumpZero(next); Op(Drop); Go(label); Label(next); }
        }

        static void SlotView(Writer c, CasinoRules.Machine m, string at, string leave)
        {
            string N(string s) => at + "view-" + s;
            int kind = Array.IndexOf(new[] { "bronze", "silver", "gold" }, m.CoinName);
            c.Slot(Open, kind);
            c.JumpZero(N("old"));
            c.Set(Casino.View, m.Number);
            c.JumpIfRefused(N("refused"));
            Board(c, N("first"));
            foreach (float f in new[] { 0, SceneY, CameraFar, 0, SceneY, 0 }) c.Float(f);
            c.Sys(CameraSet);
            c.Go(N("wait0"));
            for (int n = 0; n <= 3; n++)
            {
                c.Label(N("in" + n));                       // n coins, if the server says so
                c.Set(Casino.CoinsIn, n);
                c.JumpIfRefused(N("lost"));
                if (n > 0) { c.Op(Dup); c.Num(n); c.Op(Equal); c.JumpZero(N("short" + n)); }
                c.Op(Drop);
                c.Slot(Lines, LinesIn[n]);
                c.Op(Drop);
                c.Label(N("wait" + n));
                c.Op(Tick);
                c.Slot(Pad);
                c.Op(Dup);
                c.JumpZero(N("lost"));                      // the close-up is gone
                c.JumpIfBit(2, N("leave"), N("not-b" + n));
                if (n < 3) c.JumpIfBit(1, N("in" + (n + 1)), N("not-a" + n));
                if (n > 0) c.JumpIfBit(4, N("start" + n), N("not-y" + n));
                c.Op(Drop);
                c.Go(N("wait" + n));
                if (n == 0) continue;
                c.Label(N("short" + n));                    // not enough coins: as before, the machine's lines say so
                c.Op(Drop);
                c.Go(N("wait" + (n - 1)));
                c.Label(N("start" + n));
                c.Slot(Turn);
                c.Op(Drop);
                c.Set(m.Number, n);
                c.Go(N("drawn"));
            }
            c.Label(N("drawn"));
            c.JumpIfRefused(N("lost"));
            c.Op(Drop);
            c.Num(Stop << 24); c.Get(Casino.StopsAt);
            c.JumpIfRefused(N("lost2"));
            c.Op(Add); c.Sys(SlotCall); c.Op(Drop);
            c.Label(N("turning"));
            c.Op(Tick);
            c.Slot(Moving);
            c.Op(Dup);
            c.JumpZero(N("lost"));
            c.Num(2); c.Op(Equal);
            c.JumpZero(N("stand"));
            c.Go(N("turning"));
            c.Label(N("stand"));
            c.Num(Win << 24); c.Set(Casino.Landed, 1);
            c.JumpIfRefused(N("lost2"));
            c.Op(Add); c.Sys(SlotCall); c.Op(Drop);
            c.Get(Casino.FeverLeft);
            Board(c, N("next"));
            c.Go(N("wait0"));

            c.Label(N("lost2"));
            c.Op(Drop);
            c.Label(N("lost"));
            c.Op(Drop);
            c.Label(N("leave"));
            Shut(c);
            c.Go(leave);
            c.Label(N("refused"));                          // the answer stays for the routine's own words
            Shut(c);
            c.Go("refused");
            c.Label(N("old"));
        }

        static void Shut(Writer c)
        {
            c.Set(Casino.View, 0);
            c.Op(Drop);
            c.Slot(Close);
            c.Op(Drop);
            c.Sys(CameraRelease);
        }

        /// <summary>The number on the stack (fever games left, or a refusal) chooses the board: with a fever the doubled numbers.</summary>
        static void Board(Writer c, string at)
        {
            c.Num(1); c.Op(AtLeast);
            c.JumpZero(at + "-calm");
            c.Slot(Fever, 1);
            c.Go(at + "-board");
            c.Label(at + "-calm");
            c.Slot(Fever, 0);
            c.Label(at + "-board");
            c.Op(Drop);
        }
    }
}
