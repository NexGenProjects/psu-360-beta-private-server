using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using MemoryProfiler.Generated;

namespace MemoryProfiler
{
    /// <summary>
    /// The running game's memory, read (and, for the highlight, written) from outside the emulator (added 2026-12-15). Xenia keeps the guest's 4 GB at
    /// Profiler.GuestBase in xenia_canary_netplay.exe; guest memory is big-endian.
    /// </summary>
    sealed class GameMemory : IDisposable
    {
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool ReadProcessMemory(IntPtr h, IntPtr at, byte[] into, IntPtr size, out IntPtr got);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool WriteProcessMemory(IntPtr h, IntPtr at, byte[] from, IntPtr size, out IntPtr done);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        const int VmOperation = 0x8, VmRead = 0x10, VmWrite = 0x20, QueryInfo = 0x400;

        public readonly Process Process;
        readonly IntPtr handle;
        public bool CanWrite { get; }

        GameMemory(Process p, IntPtr h, bool write) { Process = p; handle = h; CanWrite = write; }

        /// <summary>The emulator running the game, or null. Writing is asked for (the highlight); without it the profiler still reads.</summary>
        public static GameMemory Attach()
        {
            foreach (var p in Process.GetProcessesByName("xenia_canary_netplay").Concat(Process.GetProcessesByName("xenia_canary")))
            {
                var h = OpenProcess(VmRead | VmWrite | VmOperation | QueryInfo, false, p.Id);
                if (h != IntPtr.Zero) return new GameMemory(p, h, true);
                h = OpenProcess(VmRead | QueryInfo, false, p.Id);
                if (h != IntPtr.Zero) return new GameMemory(p, h, false);
            }
            return null;
        }

        public bool Alive { get { try { return !Process.HasExited; } catch { return false; } } }

        static long Host(uint guest) => Profiler.GuestBase + guest + (guest >= 0xE0000000u ? 0x1000 : 0);

        public byte[] Read(uint guest, int n)
        {
            if (guest == 0 || n <= 0 || (ulong)guest + (ulong)n > 0x100000000UL) return null;
            var b = new byte[n];
            return ReadProcessMemory(handle, new IntPtr(Host(guest)), b, new IntPtr(n), out var got) && got.ToInt64() == n ? b : null;
        }

        public bool Write(uint guest, byte[] data)
        {
            if (!CanWrite || guest == 0 || data == null) return false;
            return WriteProcessMemory(handle, new IntPtr(Host(guest)), data, new IntPtr(data.Length), out var done) && done.ToInt64() == data.Length;
        }

        public uint U32(uint guest) { var b = Read(guest, 4); return b == null ? 0 : Be32(b, 0); }
        public ushort U16(uint guest) { var b = Read(guest, 2); return b == null ? (ushort)0 : (ushort)(b[0] << 8 | b[1]); }

        public string CStr(uint guest, int max = 64)
        {
            var b = Read(guest, max);
            if (b == null) return null;
            int n = Array.IndexOf(b, (byte)0);
            if (n <= 0) return null;
            for (int i = 0; i < n; i++) if (b[i] < 32 || b[i] > 126) return null;
            return Encoding.ASCII.GetString(b, 0, n);
        }

        public static uint Be32(byte[] b, int o) => (uint)(b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3]);
        public static ushort Be16(byte[] b, int o) => (ushort)(b[o] << 8 | b[o + 1]);
        public static float BeF32(byte[] b, int o) => BitConverter.ToSingle(BitConverter.GetBytes(Be32(b, o)), 0);
        public static byte[] BeBytes(uint v) => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };
        public static byte[] BeBytes(float v) => BeBytes(BitConverter.ToUInt32(BitConverter.GetBytes(v), 0));

        public void Dispose() { CloseHandle(handle); }
    }

    /// <summary>One game object (a task of the game's task tree) as read at the last refresh.</summary>
    sealed class TaskInfo
    {
        public uint Addr, Vtable, Parent, Type, NetId;
        public ushort Flags;
        public string Name, Class;
        public int Depth;
        public bool HasPos;
        public float X, Y, Z;
        public string Kind => (Type & 0x200000) != 0 ? "enemy" : (Type & 0x10000) != 0 ? "character" : (Type & 0x100000) != 0 ? "item" : (Type & 0x100) != 0 ? "actor" : "";
    }

    /// <summary>
    /// Walks the game's task tree (added 2026-12-15; sheets/memory_profiler.json): from the static TMainTask, each task's children (+0x18 first, +0x10 next),
    /// as the game's own update loops do (8226A960). A task is named by its vtable's RTTI (vtable -4 -> CompleteObjectLocator, +0xC -> TypeDescriptor, the
    /// name from +8: '.?AVTPlayer@@' -> TPlayer); a branch whose vtable doesn't resolve, or a dying task (flags 0x43), is skipped.
    /// </summary>
    sealed class Walker
    {
        readonly Dictionary<uint, string> classes = new Dictionary<uint, string>();
        readonly Dictionary<uint, uint> positionFns = new Dictionary<uint, uint>();
        readonly Dictionary<uint, string> names = new Dictionary<uint, string>();

        public string ClassOf(GameMemory m, uint vt)
        {
            if (classes.TryGetValue(vt, out var c)) return c;
            string name = null;
            if (vt >= 0x82000000 && vt < 0x83000000)
            {
                uint col = m.U32(vt - 4);
                if (col >= 0x82000000 && col < 0x83000000)
                {
                    uint td = m.U32(col + 0xC);
                    var raw = td >= 0x82000000 && td < 0x83000000 ? m.CStr(td + 8, 96) : null;
                    if (raw != null && raw.StartsWith(".?A")) name = raw.Substring(4).Replace("@@", "").Replace("@", "::");
                }
            }
            classes[vt] = name;
            return name;
        }

        public List<TaskInfo> Walk(GameMemory m)
        {
            var list = new List<TaskInfo>();
            var seen = new HashSet<uint>();
            var stack = new Stack<(uint addr, int depth)>();
            stack.Push((Profiler.TaskRoot, 0));
            while (stack.Count > 0 && list.Count < Profiler.TaskLimit)
            {
                var (a, depth) = stack.Pop();
                if (a == 0 || !seen.Add(a)) continue;
                var b = m.Read(a, 0x130);
                if (b == null) continue;
                uint vt = GameMemory.Be32(b, 0);
                string cls = ClassOf(m, vt);
                if (cls == null) continue;
                ushort flags = GameMemory.Be16(b, (int)Profiler.TaskFlags);
                if ((flags & 0x43) != 0) continue;
                var t = new TaskInfo { Addr = a, Vtable = vt, Class = cls, Depth = depth, Flags = flags, Parent = GameMemory.Be32(b, (int)Profiler.TaskParent), Type = GameMemory.Be32(b, (int)Profiler.TaskType) };
                uint np = GameMemory.Be32(b, (int)Profiler.TaskName);
                if (np != 0) { if (!names.TryGetValue(np, out var nm)) names[np] = nm = m.CStr(np); t.Name = nm; }
                if ((t.Type & 0x100) != 0) t.NetId = GameMemory.Be32(b, (int)Profiler.ActorNetid);
                if (!positionFns.TryGetValue(vt, out uint fn)) positionFns[vt] = fn = m.U32(vt + Profiler.VtPosition);
                int at = fn == Profiler.PosActorFn ? (int)Profiler.PosActor : fn == Profiler.PosEnemyFn ? (int)Profiler.PosEnemy : -1;
                if (at > 0 && (t.Type & 0x100) != 0) { t.HasPos = true; t.X = GameMemory.BeF32(b, at); t.Y = GameMemory.BeF32(b, at + 4); t.Z = GameMemory.BeF32(b, at + 8); }
                list.Add(t);
                // children, in their own order (pushed last first)
                var kids = new List<uint>();
                for (uint c = GameMemory.Be32(b, (int)Profiler.TaskChild); c != 0 && kids.Count < 4096 && !kids.Contains(c); c = m.U32(c + Profiler.TaskNext)) kids.Add(c);
                for (int i = kids.Count - 1; i >= 0; i--) stack.Push((kids[i], depth + 1));
            }
            return list;
        }
    }

    /// <summary>
    /// The in-game highlight (added 2026-12-15): one of the HUD's 32 lock-on reticle slots (TWindowLockOn at *lockon_window, slot i at +0x24 + i x 0x1C:
    /// +0 kind, +4 state, +8 spin, +0xC timer, +0x10 x/y/z), borrowed and kept on the chosen object. The game takes slots from 0 up (at most 18), so the
    /// profiler uses marker_slot; it stops if the game took the slot (its kind changed) and fades it out (state 2) when cleared.
    /// </summary>
    sealed class Highlight
    {
        uint window, slot;
        public bool On { get; private set; }
        public string Why { get; private set; } = "";

        uint Window(GameMemory m)
        {
            uint w = m.U32(Profiler.LockonWindow);
            return w != 0 && m.U32(w) == Profiler.LockonVtable ? w : 0;
        }

        public bool Show(GameMemory m, float x, float y, float z)
        {
            if (!m.CanWrite) { Why = "the profiler couldn't open the emulator for writing"; return false; }
            uint w = Window(m);
            if (w == 0) { Why = "the HUD's lock-on window isn't up (in a menu or loading?)"; On = false; return false; }
            uint s = w + Profiler.LockonSlots + Profiler.MarkerSlot * Profiler.LockonSlotSize;
            if (On && (w != window || s != slot || m.U32(s) != Profiler.MarkerKind)) { On = false; Why = "the game took the reticle slot back"; return false; }
            if (!m.Write(s + 0x10, GameMemory.BeBytes(x).Concat(GameMemory.BeBytes(y + Profiler.MarkerLift)).Concat(GameMemory.BeBytes(z)).ToArray())) { Why = "writing the reticle failed"; return false; }
            if (!On)
            {
                if (m.U32(s + 4) != 0 && m.U32(s) != Profiler.MarkerKind) { Why = "the reticle slot is in use by the game"; return false; }
                m.Write(s, GameMemory.BeBytes(Profiler.MarkerKind));
                m.Write(s + 8, GameMemory.BeBytes(0u));
                m.Write(s + 0xC, GameMemory.BeBytes(0u));
                m.Write(s + 4, GameMemory.BeBytes(1u));      // fading in, last
                window = w; slot = s; On = true; Why = "";
            }
            return true;
        }

        public void Clear(GameMemory m)
        {
            if (!On || m == null) { On = false; return; }
            if (Window(m) == window && m.U32(slot) == Profiler.MarkerKind) { m.Write(slot + 0xC, GameMemory.BeBytes(0u)); m.Write(slot + 4, GameMemory.BeBytes(2u)); }
            On = false;
        }
    }
}
