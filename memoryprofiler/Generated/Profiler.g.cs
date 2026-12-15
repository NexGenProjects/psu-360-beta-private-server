// Generated from sheets/memory_profiler.json by tools/gen.py. Do not edit.
namespace MemoryProfiler.Generated
{
    public static class Profiler
    {
        public const long GuestBase = 0x100000000;      // Where Xenia maps the guest's 4 GB in xenia_canary_netplay.exe (host = base + guest address; +0x1000 more from guest 0xE0000000). Guest memory is big-e
        public const uint TaskRoot = 0x8271AE5C;      // The static TMainTask: the root of the task tree every game object hangs in (players, NPCs, enemies, set objects, items, windows, managers)
        public const uint TaskName = 0x4;      // Task +4: char* its name (each constructor stores its class name, e.g. 'TObjNpc'; layers 'TL_PLAYER')
        public const uint TaskFlags = 0x8;      // Task +8: u16 flags (0x1 kill asked, 0x2 kill now, 0x40 being destroyed: 0x43 = dying, skipped)
        public const uint TaskNext = 0x10;      // Task +0x10: next sibling (0 ends)
        public const uint TaskParent = 0x14;      // Task +0x14: parent
        public const uint TaskChild = 0x18;      // Task +0x18: first child
        public const uint TaskType = 0x1C;      // Task +0x1C: type bits (0x100 actor, 0x10000 character, 0x100000 item, 0x200000 enemy)
        public const uint TaskLimit = 6000;      // The most tasks a walk visits (a guard against a broken link)
        public const uint ActorNetid = 0x30;      // Actor +0x30: the network id (enemies 0x401.., the hit ids)
        public const uint VtPosition = 0x38;      // The vtable slot of an actor's 'get position' function (+0x38)
        public const uint PosActorFn = 0x8226FEE8;      // That function for TActor3D classes (players, set objects, NPCs, partners): position floats at pos_actor
        public const uint PosActor = 0x114;      // TActor3D position x/y/z at +0x114/+0x118/+0x11C
        public const uint PosEnemyFn = 0x82333078;      // That function for TEnemyComponent (enemies): position floats at pos_enemy
        public const uint PosEnemy = 0x124;      // TEnemyComponent position x/y/z at +0x124/+0x128/+0x12C
        public const uint LockonWindow = 0x828F9F84;      // Pointer to the HUD's lock-on window TWindowLockOn (vtable lockon_vtable): 32 reticle slots of 0x1C bytes at +0x24
        public const uint LockonVtable = 0x820242FC;      // TWindowLockOn's vtable, checked before writing a slot
        public const uint LockonSlots = 0x24;      // The first reticle slot in the window; slot i at +0x24 + i x 0x1C: +0 kind, +4 state, +8 spin, +0xC timer, +0x10 x/y/z
        public const uint LockonSlotSize = 0x1C;      // One reticle slot's size
        public const uint MarkerSlot = 31;      // The slot the profiler borrows (the game takes slots from 0 up and uses at most 18)
        public const uint MarkerKind = 5;      // The reticle the profiler shows: 5 = yellow with three marks (0-2 red, 3-4 blue; the game's own lock is 4)
        public const float MarkerLift = 10.0f;      // How far above the object's position the reticle sits (1 m)
        public const uint MarkerMs = 40;      // How often the profiler moves the reticle onto the object (milliseconds)
    }
}
