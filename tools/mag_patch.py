"""Builds the PSP's R-Mag (TItemWpnMagAuto) for the beta from sheets/mag_auto.json: the code the game patch puts in the gap after the game's
code (creator 2026-12-07: 'just import the psp code into our psu as it is for those kind of mags'). Used by gen.py and preflight.py.

The PSP's mag (boot_psp1.elf 08A2A3DC..08A2AED4, MODLOG 'PSP mag attacks (2)', 'PSP mag port') ported to the beta's own pieces:
  - the weapon factory 821DEA20 makes a left-hand gun at 821DEA50 (b 821E3CE8); that branch now goes to `factory`, which makes a mag instead when
    the item's number is in the mag table (the Item Manager writes it: patches/534507E9 - Item Manager mags.patch.toml): the gun's object
    (base 821DEA60, 0x90 bytes: the gun's 0x88 + the mag's timer, shots left, state and side), the left-hand gun's table copied with the
    every-frame update (slot 82) the mag's own;
  - `update` = PSP 08A2A6FC: the base update (821DF250), then, only for the local player's mag (owner 8222DC10(+0x24) == *828F93C0) while
    the player may act (vfunc 0x30): state 0 waits the row's wait (frames at 30 a second), 1 looks for the nearest lock-on target
    (82234F28 / 82233A58, 0x38 a target, its x/y/z at +0x20) within +-30 deg of the player's facing (+0x124) and +-45 deg up/down from the
    player's position (+0x114) - none: wait again; found: 2 with the row's shots (a shotgun row: all at once) fired the row's gap apart through
    the game's own gun fire (821C87F8, as the left-hand gun's shot), the aim kept for them;
  - the bullet's aim (821C9198) takes the mag's aim at 821C93F0 when the bullet's item (+0x34) is the mag that fired last, from its volley
    until its next wait is over (PSP 08A2A3C0 / 08A509C4).
Times use the time base (mftb, 50,000,000 a second) like the run's code."""
import struct

TICKS = 50000000
SIZE = 0xB00                    # bytes checked free at code_address (0x800, then 0x900 on 2026-12-10; the function table and constants moved to 8270AC00 / 8270AD80)
VT_SLOTS = 94                   # the beta's weapon tables
ENTRY = 8                       # the mag table: u32 count, then {u32 item, u8 wait, u8 gap, u8 shots, u8 bullet kind}
MAX_MAGS = 200


def hx(v):
    return int(v, 16) if isinstance(v, str) else v


class Asm:
    def __init__(self, base, labels):
        self.base, self.w, self.labels = base, [], labels

    def at(self):
        return self.base + len(self.w) * 4

    def lab(self, name):
        self.labels[name] = self.at()

    def L(self, name):
        return self.labels.get(name, self.at())

    def e(self, word):
        self.w.append(word & 0xFFFFFFFF)

    def d(self, op, rt, ra, imm):
        self.e(op << 26 | rt << 21 | ra << 16 | imm & 0xFFFF)

    def x(self, rs, ra, rb, xo, rc=0):
        self.e(31 << 26 | rs << 21 | ra << 16 | rb << 11 | xo << 1 | rc)

    # loads and stores
    def lwz(self, r, o, a): self.d(32, r, a, o)
    def stw(self, r, o, a): self.d(36, r, a, o)
    def lbz(self, r, o, a): self.d(34, r, a, o)
    def lhz(self, r, o, a): self.d(40, r, a, o)
    def stb(self, r, o, a): self.d(38, r, a, o)
    def lfs(self, f, o, a): self.d(48, f, a, o)
    def stfd(self, f, o, a): self.d(54, f, a, o)
    def lfd(self, f, o, a): self.d(50, f, a, o)
    def std(self, r, o, a): self.e(62 << 26 | r << 21 | a << 16 | o & 0xFFFC)
    def ld(self, r, o, a): self.e(58 << 26 | r << 21 | a << 16 | o & 0xFFFC)
    def stwu(self, r, o, a): self.d(37, r, a, o)

    # arithmetic
    def li(self, r, v): self.d(14, r, 0, v)
    def addi(self, r, a, v): self.d(14, r, a, v)
    def lis(self, r, v): self.d(15, r, 0, v)
    def ori(self, a, s, v): self.d(24, s, a, v)
    def andi_(self, a, s, v): self.d(28, s, a, v)
    def andis_(self, a, s, v): self.d(29, s, a, v)
    def mr(self, a, s): self.x(s, a, s, 444)
    def add(self, t, a, b): self.x(t, a, b, 266)
    def subf(self, t, a, b): self.x(t, a, b, 40)              # t = b - a
    def mullw(self, t, a, b): self.x(t, a, b, 235)
    def nor(self, a, s, b): self.x(s, a, b, 124)
    def stwx(self, s, a, b): self.x(s, a, b, 151)
    def lwzx(self, t, a, b): self.x(t, a, b, 23)
    def extsb(self, a, s): self.x(s, a, 0, 954)
    def extsh(self, a, s): self.x(s, a, 0, 922)
    def rlwinm(self, a, s, sh, mb, me): self.e(21 << 26 | s << 21 | a << 16 | sh << 11 | mb << 6 | me << 1)
    def orr(self, a, s, b): self.x(s, a, b, 444)
    def neg(self, t, a): self.x(t, a, 0, 104)
    def srawi(self, a, s, sh): self.e(31 << 26 | s << 21 | a << 16 | sh << 11 | 824 << 1)
    def xor(self, a, s, b): self.x(s, a, b, 316)
    def mulli(self, t, a, v): self.d(7, t, a, v)
    def clrlwi_(self, a, s, n): self.e(21 << 26 | s << 21 | a << 16 | n << 6 | 31 << 1 | 1)

    def addr(self, r, v):                                     # r = v (lis + addi, ha/lo)
        v &= 0xFFFFFFFF
        self.lis(r, (v + 0x8000) >> 16 & 0xFFFF)
        self.addi(r, r, v & 0xFFFF)

    def word(self, r, v):                                     # r = v (lis + ori)
        self.lis(r, v >> 16 & 0xFFFF)
        self.ori(r, r, v & 0xFFFF)

    # compares (cr0) and branches
    def cmpwi(self, a, v): self.d(11, 0, a, v)
    def cmplwi(self, a, v): self.d(10, 0, a, v)
    def cmpw(self, a, b): self.x(0, a, b, 0)
    def cmplw(self, a, b): self.x(0, a, b, 32)
    def fcmpu(self, a, b): self.e(63 << 26 | a << 16 | b << 11)

    def bc(self, bo, bi, name): self.e(16 << 26 | bo << 21 | bi << 16 | (self.L(name) - self.at()) & 0xFFFC)
    def blt(self, n): self.bc(12, 0, n)
    def bgt(self, n): self.bc(12, 1, n)
    def beq(self, n): self.bc(12, 2, n)
    def bge(self, n): self.bc(4, 0, n)
    def ble(self, n): self.bc(4, 1, n)
    def bne(self, n): self.bc(4, 2, n)
    def b(self, n): self.e(18 << 26 | (self.L(n) - self.at()) & 0x03FFFFFC)
    def ba(self, t): self.e(18 << 26 | (t - self.at()) & 0x03FFFFFC)          # b to an address
    def bl(self, t): self.e(18 << 26 | (t - self.at()) & 0x03FFFFFC | 1)
    def bll(self, n): self.bl(self.L(n))
    def blr(self): self.e(0x4E800020)
    def bctrl(self): self.e(0x4E800421)
    def mtctr(self, r): self.x(r, 9, 0, 467)                  # mtspr 9
    def mflr(self, r): self.x(r, 8, 0, 339)
    def mtlr(self, r): self.x(r, 8, 0, 467)
    def mftb(self, r): self.e(31 << 26 | r << 21 | 12 << 16 | 8 << 11 | 371 << 1)

    # floating point
    def fsubs(self, t, a, b): self.e(59 << 26 | t << 21 | a << 16 | b << 11 | 20 << 1)
    def fadds(self, t, a, b): self.e(59 << 26 | t << 21 | a << 16 | b << 11 | 21 << 1)
    def fmuls(self, t, a, c): self.e(59 << 26 | t << 21 | a << 16 | c << 6 | 25 << 1)
    def fmadds(self, t, a, c, b): self.e(59 << 26 | t << 21 | a << 16 | b << 11 | c << 6 | 29 << 1)
    def frsp(self, t, b): self.e(63 << 26 | t << 21 | b << 11 | 12 << 1)
    def fctiwz(self, t, b): self.e(63 << 26 | t << 21 | b << 11 | 15 << 1)
    def fmr(self, t, b): self.e(63 << 26 | t << 21 | b << 11 | 72 << 1)
    def stfiwx(self, f, a, b): self.x(f, a, b, 983)

    def vcall(self, obj, off):                                # r3 = obj; call its vfunc at off
        self.mr(3, obj)
        self.lwz(11, 0, obj)
        self.lwz(11, off, 11)
        self.mtctr(11)
        self.bctrl()


def build(v, labels):
    code = hx(v['code_address'])
    vt, table, g, consts = hx(v['vtable_address']), hx(v['table_address']), hx(v['globals_address']), hx(v['constants_address'])
    a = Asm(code, labels)
    alloc, base_init, gun_ctor = hx(v['alloc']), hx(v['weapon_init']), hx(v['subgun_ctor'])
    base_update, owner_of, fire = hx(v['base_update']), hx(v['owner_of']), hx(v['gun_fire'])
    atan2, sqrt, angle_diff = hx(v['atan2']), hx(v['sqrt']), hx(v['angle_diff'])
    sensor, sensor_count, sensor_list = hx(v['sensor']), hx(v['sensor_count']), hx(v['sensor_list'])
    forward = hx(v['forward'])
    player_ptr, init_arg, gun_name = hx(v['player_pointer']), hx(v['weapon_init_arg']), hx(v['subgun_name'])
    rad_to_units = hx(v['rad_to_units'])
    per_frame = TICKS // 30
    G_ON, G_ITEM, G_YAW, G_PITCH = 0, 4, 8, 12
    # added 2026-12-10: the bullet kind the mag fires (its row's, e.g. 0x14 handgun; 0 = the weapon's own) and the counters the recorder
    # notes as 'mag2': bullets the aim hook took, the mag's model record (pointer, state byte, shape instance), its PP, the last bullet's class
    # and start
    G_KIND, C_AIMED, C_REC, C_STATE, C_SHAPE, C_PP, C_BCLASS, C_BAT = 0x78, 0x54, 0x58, 0x5C, 0x60, 0x64, 0x68, 0x6C
    # counters the Game Launcher's recorder notes (palette_watch: 'mag ...'): factory calls, mags made, updates, local ones, listed ones,
    # searches, targets last seen, shots, the last item number the factory and the update saw
    C_FAC, C_MAG, C_UPD, C_LOCAL, C_LIST, C_SEARCH, C_TARGETS, C_SHOT, C_FACITEM, C_UPDITEM = 0x10, 0x14, 0x18, 0x1C, 0x20, 0x24, 0x28, 0x2C, 0x30, 0x34

    def inc(off):                                             # uses r11, r12
        a.addr(12, g)
        a.lwz(11, off, 12)
        a.addi(11, 11, 1)
        a.stw(11, off, 12)

    def keep(off, r):                                         # G+off = r (uses r12)
        a.addr(12, g)
        a.stw(r, off, 12)

    # ---- find: r3 = item number -> r3 = its mag table entry, or 0 (uses r9-r11)
    a.lab('find')
    a.addr(11, table)
    a.lwz(10, 0, 11)
    a.addi(11, 11, 4)
    a.lab('find_loop')
    a.cmpwi(10, 0)
    a.beq('find_none')
    a.lwz(9, 0, 11)
    a.cmplw(9, 3)
    a.beq('find_hit')
    a.addi(11, 11, ENTRY)
    a.addi(10, 10, -1)
    a.b('find_loop')
    a.lab('find_hit')
    a.mr(3, 11)
    a.blr()
    a.lab('find_none')
    a.li(3, 0)
    a.blr()

    # ---- factory: r3 = the item (number at +4); a mag, or on to the left-hand gun
    a.lab('factory')
    a.mflr(12)
    a.stw(12, -8, 1)
    a.stwu(1, -0x60, 1)
    a.std(31, 0x50, 1)
    a.std(30, 0x48, 1)
    a.mr(31, 3)
    inc(C_FAC)
    a.lwz(3, 4, 31)
    keep(C_FACITEM, 3)
    a.bll('find')
    a.cmplwi(3, 0)
    a.bne('fac_mag')
    a.mr(3, 31)
    a.ld(31, 0x50, 1)
    a.ld(30, 0x48, 1)
    a.addi(1, 1, 0x60)
    a.lwz(12, -8, 1)
    a.mtlr(12)
    a.ba(gun_ctor)                                            # not a mag: the left-hand gun, as before
    a.lab('fac_mag')
    a.lbz(11, 7, 3)                                           # added 2026-12-10: the row's bullet kind (14..23) is the item's bullet family, so the
    a.cmplwi(11, 14)                                          # weapon's resources (slot 31) are that kind's
    a.blt('fac_rule')
    a.cmplwi(11, 23)
    a.bgt('fac_rule')
    a.stb(11, 0x18, 31)
    a.li(0, 0)
    a.stb(0, 0x19, 31)
    a.stb(0, 0x1A, 31)
    a.b('fac_fam')
    a.lab('fac_rule')
    a.lbz(11, 0x18, 31)                                       # the left-hand gun's bullet family rule (821E3CFC)
    a.addi(11, 11, -14)
    a.cmplwi(11, 9)
    a.ble('fac_fam')
    a.li(0, 0)
    a.stb(0, 0x19, 31)
    a.stb(0, 0x1A, 31)
    a.lbz(11, 5, 31)
    a.stb(11, 0x18, 31)
    a.lab('fac_fam')
    a.li(3, 0x90)
    a.bl(alloc)
    a.cmplwi(3, 0)
    a.beq('fac_out')
    a.mr(30, 3)
    inc(C_MAG)
    a.lis(11, (init_arg + 0x8000) >> 16 & 0xFFFF)
    a.lwz(4, init_arg & 0xFFFF, 11)
    a.mr(5, 31)
    a.bl(base_init)
    a.addr(11, vt)
    a.stw(11, 0, 30)
    a.lis(11, (gun_name + 0x8000) >> 16 & 0xFFFF)
    a.lwz(11, gun_name & 0xFFFF, 11)
    a.stw(11, 4, 30)
    a.li(0, 0)
    a.stw(0, 0x88, 30)
    a.stw(0, 0x8C, 30)
    a.mr(3, 30)
    a.lab('fac_out')
    a.ld(31, 0x50, 1)
    a.ld(30, 0x48, 1)
    a.addi(1, 1, 0x60)
    a.lwz(12, -8, 1)
    a.mtlr(12)
    a.blr()

    # ---- update: r3 = the mag. +0x88 the time it acts next, +0x8C shots left, +0x8D state, +0x8E side
    F = 0x120
    a.lab('update')
    a.mflr(12)
    a.stw(12, -8, 1)
    a.stwu(1, -F, 1)
    for i, r in enumerate(range(20, 32)):
        a.std(r, 0x80 + 8 * i, 1)
    for i, f in enumerate((29, 30, 31)):
        a.stfd(f, 0xE0 + 8 * i, 1)
    a.mr(31, 3)
    a.bl(base_update)
    inc(C_UPD)
    a.lwz(3, 0x34, 31)
    keep(C_UPDITEM, 3)
    a.lwz(3, 0x24, 31)
    a.bl(owner_of)
    a.cmplwi(3, 0)
    a.beq('out')
    a.lis(11, (player_ptr + 0x8000) >> 16 & 0xFFFF)
    a.lwz(11, player_ptr & 0xFFFF, 11)
    a.cmplw(3, 11)
    a.bne('out')                                              # only the local player's mag
    a.mr(30, 3)
    a.vcall(30, 0x30)                                         # the player may act (as the gun fire asks)
    a.clrlwi_(3, 3, 24)
    a.beq('out')
    inc(C_LOCAL)
    a.lwz(3, 0x34, 31)                                        # the mag's item number (821C7BD0: +0x34)
    a.bll('find')
    a.cmplwi(3, 0)
    a.beq('out')
    inc(C_LIST)
    a.mr(29, 3)                                               # its entry: +4 wait, +5 gap, +6 shots, +7 bullet kind
    a.mftb(28)
    a.word(27, per_frame)
    a.lbz(11, 0x8D, 31)
    a.cmpwi(11, 1)
    a.beq('state1')
    a.cmpwi(11, 2)
    a.beq('state2')
    # state 0: wait
    a.li(11, 1)
    a.stb(11, 0x8D, 31)
    a.lab('rewait')
    a.lbz(10, 4, 29)
    a.mullw(10, 10, 27)
    a.add(10, 10, 28)
    a.stw(10, 0x88, 31)
    a.b('out')
    # state 1: look for a target when the wait is over
    a.lab('state1')
    a.lwz(10, 0x88, 31)
    a.subf(10, 10, 28)
    a.cmpwi(10, 0)
    a.blt('out')
    a.addr(12, g)                                             # the last volley's aim ends with the wait after it
    a.li(11, 0)
    a.stw(11, G_ON, 12)
    inc(C_SEARCH)
    # added 2026-12-10: the player's sensor list (everything within 150 of the player, nearest first, up to 16; refreshed every frame by
    # 82249A10), not the weapon's hit list (82234F28, filled only while attacking or locked on)
    a.lwz(11, sensor, 30)
    a.cmplwi(11, 0)
    a.beq('rewait')
    a.lwz(24, sensor_count, 11)
    a.addi(25, 11, sensor_list)
    keep(C_TARGETS, 24)
    a.cmpwi(24, 0)
    a.ble('rewait')
    a.li(23, 0)
    a.li(22, 0)
    # where the player faces, as the game itself works it out (82234CC0: (0,0,1) turned by +0x124 and +0x224), measured the same way as the
    # targets (atan2(x, z)), so left and right can't come out swapped; r21 = that angle, 0x78 = +1 or -1: how the player's own angle runs
    a.mr(3, 30)
    a.addi(4, 1, 0x68)
    a.bl(forward)
    a.lfs(1, 0x68, 1)
    a.lfs(2, 0x70, 1)
    a.bl(atan2)
    a.frsp(0, 1)
    a.addr(11, rad_to_units)
    a.lfs(13, 0, 11)
    a.fmuls(0, 0, 13)
    a.fctiwz(0, 0)
    a.addi(11, 1, 0x74)
    a.stfiwx(0, 0, 11)
    a.lwz(21, 0x74, 1)
    a.lwz(3, 0x124, 30)
    a.mr(4, 21)
    a.bl(angle_diff)
    a.mr(20, 3)
    a.lwz(3, 0x124, 30)
    a.neg(3, 3)
    a.mr(4, 21)
    a.bl(angle_diff)
    a.li(11, 1)
    a.cmpw(20, 3)
    a.ble('sign_ok')
    a.li(11, -1)
    a.lab('sign_ok')
    a.stw(11, 0x78, 1)
    a.addr(11, consts)
    a.lfs(31, 0, 11)                                          # the nearest so far: far away
    a.lab('scan')
    a.mulli(11, 23, 0x38)
    a.add(26, 25, 11)                                         # this target; its x/y/z at +0x20
    a.lwz(10, 0x1C, 26)                                       # added 2026-12-10: lock-on targets only (attribute bit 1, as the PSP's search
    a.andi_(10, 10, 1)                                        # and the lock-on picker 82249710), not players and allies (group 0x10000)
    a.beq('next')
    a.lwz(10, 0x18, 26)
    a.andis_(10, 10, 1)
    a.bne('next')
    a.lfs(1, 0x20, 26)
    a.lfs(0, 0x114, 30)
    a.fsubs(1, 1, 0)
    a.d(52, 1, 1, 0x50)                                       # stfs f1,0x50(r1)  dx
    a.lfs(2, 0x28, 26)
    a.lfs(0, 0x11C, 30)
    a.fsubs(2, 2, 0)
    a.d(52, 2, 1, 0x58)                                       # dz
    a.lfs(3, 0x24, 26)
    a.lfs(0, 0x118, 30)
    a.addr(11, consts)
    a.lfs(13, 4, 11)
    a.fadds(0, 0, 13)                                         # from the player's chest, not the feet
    a.fsubs(3, 3, 0)
    a.d(52, 3, 1, 0x54)                                       # dy
    a.fmuls(0, 1, 1)
    a.fmadds(30, 2, 2, 0)                                     # f30 = dx*dx + dz*dz
    a.d(52, 30, 1, 0x5C)
    a.bl(atan2)                                               # atan2(dx, dz): which way it is
    a.frsp(0, 1)
    a.addr(11, rad_to_units)
    a.lfs(13, 0, 11)
    a.fmuls(0, 0, 13)
    a.fctiwz(0, 0)
    a.addi(11, 1, 0x60)
    a.stfiwx(0, 0, 11)
    a.lwz(11, 0x60, 1)
    a.subf(11, 21, 11)
    a.extsh(11, 11)                                           # how far round from where the player faces (16-bit angle)
    a.srawi(10, 11, 31)
    a.xor(9, 11, 10)
    a.subf(9, 10, 9)
    a.cmpwi(9, hx(v['side_limit']))
    a.bgt('next')
    a.lwz(10, 0x78, 1)
    a.cmpwi(10, 0)
    a.bgt('yaw_same')
    a.neg(11, 11)
    a.lab('yaw_same')
    a.lwz(10, 0x124, 30)
    a.add(11, 11, 10)
    a.stw(11, 0x7C, 1)                                        # the bullet's angle: the player's own, turned toward the target
    a.lfs(1, 0x5C, 1)
    a.bl(sqrt)
    a.fmr(2, 1)
    a.lfs(1, 0x54, 1)
    a.bl(atan2)                                               # atan2(dy, along the ground): how high
    a.frsp(0, 1)
    a.addr(11, rad_to_units)
    a.lfs(13, 0, 11)
    a.fmuls(0, 0, 13)
    a.fctiwz(0, 0)
    a.addi(11, 1, 0x64)
    a.stfiwx(0, 0, 11)
    a.lwz(11, 0x64, 1)
    a.srawi(10, 11, 31)
    a.xor(9, 11, 10)
    a.subf(9, 10, 9)                                          # |pitch|
    a.cmpwi(9, hx(v['height_limit']))
    a.bgt('next')
    a.lfs(0, 0x5C, 1)
    a.lfs(1, 0x54, 1)
    a.fmadds(0, 1, 1, 0)                                      # distance squared
    a.fcmpu(0, 31)
    a.bge('next')
    a.fmr(31, 0)
    a.li(22, 1)
    a.addr(12, g)
    a.lwz(11, 0x7C, 1)
    a.stw(11, G_YAW, 12)
    # where the mag floats: above the player's left shoulder (PSP: the mag fires from itself, in the air), G+0x44/48/4C
    a.addr(11, consts)
    a.lfs(13, 8, 11)                                          # how far to the side
    a.lfs(12, 12, 11)                                         # how high above the feet
    a.lfs(0, 0x70, 1)                                         # fz
    a.lfs(1, 0x114, 30)
    a.fmadds(1, 0, 13, 1)                                     # x + fz * side
    a.d(52, 1, 12, 0x44)
    a.lfs(1, 0x118, 30)
    a.fadds(1, 1, 12)
    a.d(52, 1, 12, 0x48)
    a.lfs(0, 0x68, 1)                                         # fx
    a.lfs(1, 0x11C, 30)
    a.fmuls(0, 0, 13)
    a.fsubs(1, 1, 0)                                          # z - fx * side
    a.d(52, 1, 12, 0x4C)
    a.lwz(11, 0x124, 30)
    a.stw(11, 0x38, 12)                                       # for the recorder: the player's facing, the forward angle, the sign
    a.stw(21, 0x3C, 12)
    a.lwz(11, 0x78, 1)
    a.stw(11, 0x40, 12)
    a.lwz(11, 0x64, 1)
    a.stw(11, G_PITCH, 12)
    a.lab('next')
    a.addi(23, 23, 1)
    a.cmpw(23, 24)
    a.blt('scan')
    a.cmpwi(22, 0)
    a.beq('rewait')
    a.lbz(11, 6, 29)                                          # shots; a shotgun row fires them together
    a.stb(11, 0x8C, 31)
    a.li(11, 2)
    a.stb(11, 0x8D, 31)
    a.stw(28, 0x88, 31)
    a.b('out')
    # state 2: fire
    a.lab('state2')
    a.lwz(10, 0x88, 31)
    a.subf(10, 10, 28)
    a.cmpwi(10, 0)
    a.blt('out')
    a.lbz(11, 7, 29)
    a.cmpwi(11, 15)
    a.beq('all')
    a.lbz(11, 5, 29)
    a.cmpwi(11, 0)
    a.bne('one')
    a.lab('all')
    a.lbz(26, 0x8C, 31)
    a.bll('fire')
    a.b('done')
    a.lab('one')
    a.li(26, 1)
    a.bll('fire')
    a.lbz(11, 0x8C, 31)
    a.addi(11, 11, -1)
    a.stb(11, 0x8C, 31)
    a.cmpwi(11, 0)
    a.ble('done')
    a.lbz(10, 5, 29)
    a.mullw(10, 10, 27)
    a.add(10, 10, 28)
    a.stw(10, 0x88, 31)
    a.b('out')
    a.lab('done')
    a.li(11, 0)
    a.stb(11, 0x8D, 31)
    a.lab('out')
    for i, r in enumerate(range(20, 32)):
        a.ld(r, 0x80 + 8 * i, 1)
    for i, f in enumerate((29, 30, 31)):
        a.lfd(f, 0xE0 + 8 * i, 1)
    a.addi(1, 1, F)
    a.lwz(12, -8, 1)
    a.mtlr(12)
    a.blr()

    # ---- fire: r26 shots through the game's gun fire, the mag's aim on (r31 the mag; keeps the update's frame)
    a.lab('fire')
    a.mflr(0)
    a.stw(0, 0x70, 1)
    a.addr(12, g)
    a.li(11, 1)
    a.stw(11, G_ON, 12)
    a.lwz(11, 0x34, 31)
    a.stw(11, G_ITEM, 12)
    a.lbz(11, 7, 29)                                          # added 2026-12-10: the row's bullet kind for the kind hook (one bullet a shot, as
    a.cmplwi(11, 14)                                          # the PSP's: a handgun row a Normal bullet, not the mechgun's beam)
    a.blt('fire_nokind')
    a.cmplwi(11, 23)
    a.ble('fire_kind')
    a.lab('fire_nokind')
    a.li(11, 0)
    a.lab('fire_kind')
    a.stw(11, G_KIND, 12)
    a.lwz(11, 0x7C, 31)                                       # the model record (821CC660 -> +0x7C): state 2 = loaded, +0x2C the shape instance
    a.stw(11, C_REC, 12)
    a.li(10, 0xFF)
    a.li(9, 0)
    a.cmplwi(11, 0)
    a.beq('fire_rec')
    a.lbz(10, 0, 11)
    a.lwz(9, 0x2C, 11)
    a.lab('fire_rec')
    a.stw(10, C_STATE, 12)
    a.stw(9, C_SHAPE, 12)
    a.lhz(11, 0x3C, 31)
    a.stw(11, C_PP, 12)
    a.lab('fire_loop')
    a.cmpwi(26, 0)
    a.ble('fire_end')
    inc(C_SHOT)
    a.mr(3, 31)
    a.li(4, 0)                                                # the first muzzle (model part 0; part 1 is a bone the mag has not)
    a.bl(fire)
    a.cmpwi(3, 0)                                             # the game's gun fire made its bullet(s): counted for the recorder (G+0x50)
    a.beq('fire_none')
    inc(0x50)
    a.lab('fire_none')
    a.addi(26, 26, -1)
    a.b('fire_loop')
    a.lab('fire_end')
    a.lwz(0, 0x70, 1)
    a.mtlr(0)
    a.blr()

    # ---- icon: at the item icon picker 822D0F50 (r3 the item's number, a byte at a time): a listed mag's own icon (creator 2026-12-07: 'bring
    # the icon for it in the game files too. It's not supposed to show a machine gun as the icon for it'): T-Mags (table kind 0) the PSP's
    # icon 386 in cell tmag_icon, R-Mags its 387 in cell rmag_icon (the Item Manager draws them into ad_icon_all.xvr's blank whip/slicer cells)
    a.lab('icon')
    a.lbz(11, 0, 3)
    a.cmpwi(11, 1)
    a.bne('icon_back')
    a.lbz(12, 0, 3)
    for k in (1, 2, 3):
        a.lbz(11, k, 3)
        a.rlwinm(12, 12, 8, 0, 23)
        a.orr(12, 12, 11)
    a.addr(11, table)
    a.lwz(10, 0, 11)
    a.addi(11, 11, 4)
    a.lab('icon_loop')
    a.cmpwi(10, 0)
    a.beq('icon_back')
    a.lwz(9, 0, 11)
    a.cmplw(9, 12)
    a.beq('icon_hit')
    a.addi(11, 11, ENTRY)
    a.addi(10, 10, -1)
    a.b('icon_loop')
    a.lab('icon_hit')
    a.lbz(9, 7, 11)
    a.li(3, hx(v['rmag_icon']))
    a.cmpwi(9, 0)
    a.bne('icon_done')
    a.li(3, hx(v['tmag_icon']))
    a.lab('icon_done')
    a.blr()
    a.lab('icon_back')
    a.e(hx(v['icon_original']))                               # the word the hook replaced (lbz r11,0(r3))
    a.ba(hx(v['icon_hook']) + 4)

    # ---- aim: at 821C93F0 (r31 the bullet, r23 its pitch, r27 its yaw): the mag's aim for the mag's bullets
    aim_back = hx(v['aim_hook']) + 4
    a.lab('aim')
    a.addr(12, g)
    a.lwz(11, G_ON, 12)
    a.cmpwi(11, 0)
    a.beq('aim_back')
    a.lwz(11, 0x34, 31)
    a.lwz(10, G_ITEM, 12)
    a.cmplw(11, 10)
    a.bne('aim_back')
    a.lwz(11, G_PITCH, 12)
    a.stw(11, 0, 23)
    a.lwz(11, G_YAW, 12)
    a.stw(11, 0, 27)
    for o in (0, 4, 8):                                       # it leaves from the mag in the air, not the hand
        a.lwz(11, 0x44 + o, 12)
        a.stw(11, 0x40 + o, 31)
        a.stw(11, C_BAT + o, 12)
    a.lwz(11, C_AIMED, 12)                                    # added 2026-12-10: counted, with the bullet's class
    a.addi(11, 11, 1)
    a.stw(11, C_AIMED, 12)
    a.lwz(11, 0, 31)
    a.stw(11, C_BCLASS, 12)
    a.word(10, hx(v['normal_bullet_vtable']))                 # its start copy too (a Normal bullet keeps it at +0x78, an Arrow at +0x7C)
    a.cmplw(11, 10)
    a.li(10, 0x78)
    a.beq('aim_copy')
    a.word(10, hx(v['arrow_bullet_vtable']))
    a.cmplw(11, 10)
    a.li(10, 0x7C)
    a.bne('aim_back')
    a.lab('aim_copy')
    for o in (0, 4, 8):
        a.lwz(11, 0x44 + o, 12)
        a.stwx(11, 31, 10)
        a.addi(10, 10, 4)
    a.lab('aim_back')
    a.e(hx(v['aim_original']))                                # the word the hook replaced (lis r11,-0x7E00)
    a.ba(aim_back)

    # ---- kind (added 2026-12-10): at 821C88AC in the gun fire (r3 the weapon's item number, r31 the weapon; the next word reloads r10),
    # where it takes the bullet kind from the item's type byte: the mag's row kind while the mag fires, so a handgun row makes one Normal
    # bullet a shot (through the aim hook) instead of the mechgun's beam
    kind_back = hx(v['kind_hook']) + 4
    a.lab('kind')
    a.addr(10, g)
    a.lwz(11, G_KIND, 10)
    a.cmpwi(11, 0)
    a.beq('kind_own')
    a.lwz(11, G_ITEM, 10)
    a.lwz(10, 0x34, 31)
    a.cmplw(11, 10)
    a.bne('kind_own')
    a.addr(10, g)
    a.lwz(11, G_KIND, 10)
    a.ba(kind_back)
    a.lab('kind_own')
    a.e(hx(v['kind_original']))                               # the word the hook replaced (lbz r11,1(r3))
    a.ba(kind_back)

    # ---- sound (added 2026-12-10: 'its using the shooting sounce effect over and over like in an infinate loop ... It would use the handgun
    # sound for pistols when it shoots'): at 821E7898 in the Normal bullet's set-up (r3 the sound 821C8F10 chose from the item's type, r31 the
    # bullet; 821C8F88 plays it once): a mag bullet takes its row kind's type sound instead (the mechgun's 0x21A9 is the beam's held loop,
    # never stopped when played once; the handgun's 0x09A9 is a single shot)
    snd_back = hx(v['sound_hook']) + 4
    params = hx(v['bullet_params'])
    a.lab('sound')
    a.e(hx(v['sound_original']))                              # mr r4,r3
    a.addr(12, g)
    a.lwz(11, G_ITEM, 12)
    a.lwz(10, 0x34, 31)
    a.cmplw(11, 10)
    a.bne('sound_back')
    a.lwz(11, G_KIND, 12)
    a.addi(10, 11, -14)
    a.cmplwi(10, 9)
    a.bgt('sound_back')
    a.lis(10, (params + 0x8000) >> 16 & 0xFFFF)
    a.lwz(10, params & 0xFFFF, 10)
    a.cmplwi(10, 0)
    a.beq('sound_back')
    a.addi(11, 11, 4)                                         # the type's table: *(*(828F8754) + (type + 4) * 4), its sound at +4
    a.rlwinm(11, 11, 2, 0, 29)
    a.lwzx(10, 10, 11)
    a.cmplwi(10, 0)
    a.beq('sound_back')
    a.lwz(4, 4, 10)
    a.lab('sound_back')
    a.ba(snd_back)

    # ---- row (added 2026-12-10: 'For R-mags there not supposed to be able to be swapped too as in I cant press rb to swap to the weapon'):
    # at 8224BE6C, the end of 8224BD48 (the palette rows read back from the items' marks: r29 the right hands, r25 the left hands, 6 rows;
    # r27 / r28 free): a row whose only weapon is a listed R-Mag reads as empty, so the palette window drops it (82287B70 keeps a row only
    # with a right or a left weapon) and RB never switches to the mag alone; a mag beside a right-hand weapon stays as its partner
    a.lab('row')
    a.li(28, 0)
    a.lab('row_loop')
    a.rlwinm(27, 28, 2, 0, 29)
    a.lwzx(11, 29, 27)
    a.cmpwi(11, -1)
    a.bne('row_next')
    a.lwzx(3, 25, 27)
    a.cmpwi(3, -1)
    a.beq('row_next')
    a.bl(hx(v['item_by_handle']))
    a.cmplwi(3, 0)
    a.beq('row_next')
    a.lwz(3, 0x34, 3)
    a.bll('find')
    a.cmplwi(3, 0)
    a.beq('row_next')
    a.lbz(11, 7, 3)                                           # R-Mags only (a bullet kind 14..23; T-Mags, kind 0, stay as they are)
    a.cmplwi(11, 14)
    a.blt('row_next')
    a.li(11, -1)
    a.stwx(11, 25, 27)
    a.lab('row_next')
    a.addi(28, 28, 1)
    a.cmpwi(28, 6)
    a.blt('row_loop')
    a.e(hx(v['palette_original']))                            # lis r11,-0x7D8F
    a.ba(hx(v['palette_hook']) + 4)
    return a.w


def asm(vals):
    labels = {}
    build(vals, labels)
    w = build(vals, labels)
    code = b''.join(struct.pack('>I', i) for i in w)
    if len(code) > SIZE:
        raise SystemExit('mag_auto: the code is %d bytes, %d free' % (len(code), SIZE))
    return code, labels


def vtable(vals, labels, pe):
    """The mag's table, shaped as the PSP's TItemWpnMagAuto (a TItemWeapon with a few slots of its own): the base weapon's table (vals
    base_vtable: no firing by hand, no gun stance - creator 2026-12-07: 'the r mag should just auto aim and shoot by itself and make it where we
    cant swap to the r mag'), the left-hand gun's slots in vals subgun_slots (its 'left hand' answer, PSP slot 55 = beta 60, and its bullet row
    0x8C that the game's gun fire asks for), and the every-frame update (slot update_slot) the mag's."""
    def table(at):
        return list(struct.unpack('>%dI' % VT_SLOTS, pe[at - 0x82000000:at - 0x82000000 + 4 * VT_SLOTS]))
    words, gun = table(hx(vals['base_vtable'])), table(hx(vals['subgun_vtable']))
    for slot in [int(x) for x in str(vals['subgun_slots']).split(',')]:
        words[slot] = gun[slot]
    words[int(vals['update_slot'])] = labels['update']
    return b''.join(struct.pack('>I', x) for x in words)


def rows(sheet, pe=None):
    vals = {r['id']: r['value'] for r in sheet['rows']}
    if not int(vals['enabled']):
        return []
    code, labels = asm(vals)
    if pe is None:
        pe = open('C:/Users/12175/psu-work/xex/psu_demo.pe', 'rb').read()
    vt = vtable(vals, labels, pe)
    consts = struct.pack('>ffff', 1e30, float(vals['chest_height']), float(vals['float_side']), float(vals['float_height']))
    # the weapon icon table by type, longer (the PSP's 08C992B4 runs to type 27): the beta's 26 entries (82029038), then the T-Mag and R-Mag cells
    old = hx(vals['icon_table_old'])
    types = list(struct.unpack('>26I', pe[old - 0x82000000:old - 0x82000000 + 26 * 4])) + [hx(vals['tmag_icon']), hx(vals['rmag_icon'])]
    icon_table = b''.join(struct.pack('>I', t) for t in types)
    it = hx(vals['icon_table_address']); lis_at = hx(vals['icon_table_lis'])

    def jump(where, to):
        a = hx(vals[where])
        return '0x%08X' % (18 << 26 | (labels[to] - a) & 0x03FFFFFC)

    return [{'id': 'mag-auto-code', 'type': 'bytes', 'address': vals['code_address'], 'value': code.hex().upper(), 'max_len': len(code),
             'purpose': "The PSP's R-Mag ported (mag_auto.json): the mag's factory, every-frame attack, fire and aim"},
            {'id': 'mag-auto-table', 'type': 'bytes', 'address': vals['vtable_address'], 'value': vt.hex().upper(), 'max_len': len(vt),
             'purpose': "The mag's function table: the base weapon's (no firing by hand), the left-hand gun's 'left hand' answer and bullet row, the mag's every-frame update"},
            {'id': 'mag-auto-constants', 'type': 'bytes', 'address': vals['constants_address'], 'value': consts.hex().upper(), 'max_len': len(consts),
             'purpose': "The mag's numbers: the nearest-target start (far away), the chest height its up/down limit is measured from"},
            {'id': 'mag-auto-factory', 'type': 'be32', 'address': vals['factory_hook'], 'value': jump('factory_hook', 'factory'), 'max_len': 4,
             'purpose': "A left-hand gun is made through the mag's factory (b 821E3CE8 becomes b to it): a mag when its number is in the mag table"},
            {'id': 'mag-auto-icon', 'type': 'be32', 'address': vals['icon_hook'], 'value': jump('icon_hook', 'icon'), 'max_len': 4,
             'purpose': "An item's icon goes through the mag's: a listed T-Mag or R-Mag shows the PSP's mag icon"},
            {'id': 'mag-auto-icon-types', 'type': 'bytes', 'address': vals['icon_table_address'], 'value': icon_table.hex().upper(), 'max_len': len(icon_table),
             'purpose': "The weapon icon table by type, to type 27 (T-Mag 26, R-Mag 27) as the PSP's"},
            {'id': 'mag-auto-icon-types-hi', 'type': 'be32', 'address': '0x%08X' % lis_at, 'value': '0x%08X' % (15 << 26 | 11 << 21 | ((it + 0x8000) >> 16 & 0xFFFF)), 'max_len': 4,
             'purpose': "The icon picker reads the longer table (lis r11)"},
            {'id': 'mag-auto-icon-types-lo', 'type': 'be32', 'address': '0x%08X' % (lis_at + 4), 'value': '0x%08X' % (14 << 26 | 11 << 21 | 11 << 16 | (it & 0xFFFF)), 'max_len': 4,
             'purpose': "The icon picker reads the longer table (addi r11)"},
            {'id': 'mag-auto-aim', 'type': 'be32', 'address': vals['aim_hook'], 'value': jump('aim_hook', 'aim'), 'max_len': 4,
             'purpose': "A bullet's aim goes through the mag's: its target's angles while the mag fires"},
            {'id': 'mag-auto-kind', 'type': 'be32', 'address': vals['kind_hook'], 'value': jump('kind_hook', 'kind'), 'max_len': 4,
             'purpose': "The gun fire's bullet kind goes through the mag's: the mag's row kind (one bullet a shot) while the mag fires"},
            {'id': 'mag-auto-sound', 'type': 'be32', 'address': vals['sound_hook'], 'value': jump('sound_hook', 'sound'), 'max_len': 4,
             'purpose': "A mag bullet's shot sound is its row kind's (the handgun's single shot), not the mechgun's held loop"},
            {'id': 'mag-auto-palette', 'type': 'be32', 'address': vals['palette_hook'], 'value': jump('palette_hook', 'row'), 'max_len': 4,
             'purpose': "A palette row holding only an R-Mag reads as empty, so RB never switches to the mag alone"}]


def original_words(vals):
    """What the beta has at the two hooks, for the preflight."""
    old = hx(vals['icon_table_old'])
    return {'factory_hook': 18 << 26 | (hx(vals['subgun_ctor']) - hx(vals['factory_hook'])) & 0x03FFFFFC, 'aim_hook': hx(vals['aim_original']),
            'icon_hook': hx(vals['icon_original']), 'kind_hook': hx(vals['kind_original']),
            'sound_hook': hx(vals['sound_original']), 'palette_hook': hx(vals['palette_original']), 'icon_table_lis': 15 << 26 | 11 << 21 | ((old + 0x8000) >> 16 & 0xFFFF)}
