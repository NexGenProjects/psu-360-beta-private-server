"""PSPI's PP bar as the roll stamina bar (added 2026-12-19, request: 'you are just inserting the pp bar from pspi into the hud next to the current
pp bar but calling it stamina'): rows for the PSPI roll patch file (roll_patch.pspi_rows); checked with capstone (~/psu-work/roll/ppbar).
The beta's vital gauge has no PP display (its PP is on the action palette, laid out from interface.yncp), so the bar sits under the HP bar,
where PSPI's own gauge has its PP bar.

Pictures (put into the beta's HUD atlas ad_icon_all.xvr by the DLC Importer, Roll.StaminaBar, from the user's own DLC-PSPI):
  record 371 = PSPI's PP bar (the lower bar slot of PSPI's player gauge, ad_icon_all.xvr 268..325 x 104..109, record 315's picture),
               its even middle widened to the beta's HP bar width: 95x6 at (403,134) of the beta's 512x512 atlas
  record 372 = 2x2 white texels (the middle of a 4x4 white block at (403,142)) the fill is drawn with, tinted and stretched
Drawing: in the vital gauge's textured pass (822A9968, between 823A0E90(..,2,1,0) at 822A9A1C and 823A0F78 at 822A9E88) the per-slot
frame sprite call at 822A9AF8 (bl 822A7EE8) goes through PPBAR: the beta's frame as before, then for the local player's slot
(manager +0x2C, gauge types 0/1) the PP bar picture and the fill (width = 93 x stamina / max) with 822A7EE8
(f1/f2 scale: on-screen size = UV size x scale, r3 manager, r4 slot, r5 {u32 sprite, f32 dx, f32 dy, u32 RGBA, u32 RGBA}, r6 UV record =
*(manager+0x24) + sprite x 16, r7 slot base). Everything here goes into the PSPI roll patch file (only after the import, so record 371/372
exist); the main patch only learns to skip its plain quad bar while ON (8270C870) is 1.
"""
import struct

from roll_stamina import A

from roll_stamina import DATA as STAM   # roll_stamina's data (.data, 82974D00): +0 stamina, +0x20 max
ON, DATA, CODE, END = 0x8270C870, 0x8270C874, 0x8270C900, 0x8270CB00
HOOK, SPRITE_FN = 0x822A9AF8, 0x822A7EE8
FRAME_IDX, FILL_IDX = 371, 372
# DATA offsets (from DATA)
D_IDXF, D_IDXL, D_512, D_K, D_COLF, D_COLL = 0x00, 0x04, 0x08, 0x0C, 0x10, 0x14
D_LAY = 0x18                          # 2 gauge types x {frame dx, frame dy, fill dx, fill dy, fill w, fill h} (24 bytes each)


def code():
    a = A(CODE)
    a.mflr(12); a.stw(12, -8, 1); a.std(31, -0x10, 1); a.std(30, -0x18, 1); a.std(29, -0x20, 1); a.std(28, -0x28, 1)
    a.stwu(1, -0xA0, 1)
    a.mr(31, 3); a.mr(30, 4); a.mr(29, 7)
    a.bl(SPRITE_FN)                                                  # the beta's own frame sprite, as before
    a.lbz(11, 0x2C, 31); a.extsb(11, 11); a.cmpw6(11, 30); a.bne6('out')   # the local player's gauge only
    a.lwz(11, 0, 29); a.cmplwi6(11, 2); a.bge6('out')                # gauge types 0 and 1
    a.lis(28, (DATA + 0x8000) >> 16); a.addi(28, 28, DATA)
    for fill in (False, True):
        a.lwz(11, 0, 29); a.mulli(11, 11, 24); a.add(10, 11, 28)     # r10 = DATA + type x 24
        a.lwz(9, D_IDXL if fill else D_IDXF, 28); a.stw(9, 0x50, 1)
        a.lfs(0, D_LAY + (8 if fill else 0), 10); a.stfs(0, 0x54, 1)
        a.lfs(0, D_LAY + (12 if fill else 4), 10); a.stfs(0, 0x58, 1)
        a.lwz(8, D_COLL if fill else D_COLF, 28); a.stw(8, 0x5C, 1); a.stw(8, 0x60, 1)
        a.lwz(6, 0x24, 31); a.rlwinm(9, 9, 4, 0, 27); a.add(6, 6, 9)  # r6 = the sprite's UV record
        if fill:                                                     # scale = K x pixels (K = 512 / the fill sprite's 2 texels)
            a.lis(9, (STAM + 0x8000) >> 16); a.addi(9, 9, STAM)
            a.lfs(0, 0, 9); a.lfs(13, 0x20, 9); a.fdivs(0, 0, 13)    # stamina / max
            a.lfs(13, D_LAY + 16, 10); a.fmuls(0, 0, 13)             # x the bar's width
            a.lfs(13, D_K, 28); a.fmuls(1, 0, 13)                    # f1 = K x width x stamina/max
            a.lfs(0, D_LAY + 20, 10); a.fmuls(2, 0, 13)              # f2 = K x height
        else:
            a.lfs(1, D_512, 28); a.fmr(2, 1)                         # the picture at its own size
        a.mr(3, 31); a.mr(4, 30); a.addi(5, 1, 0x50); a.mr(7, 29)
        a.bl(SPRITE_FN)
    a.lab('out')
    a.addi(1, 1, 0xA0); a.lwz(12, -8, 1); a.mtlr(12)
    a.ld(28, -0x28, 1); a.ld(29, -0x20, 1); a.ld(30, -0x18, 1); a.ld(31, -0x10, 1); a.blr()
    return a.done()


def data(v):
    out = bytearray(CODE - DATA)
    struct.pack_into('>IIff', out, 0, FRAME_IDX, FILL_IDX, 512.0, 512.0 / 2)
    struct.pack_into('>II', out, D_COLF, 0xFFFFFFFF, int(v['stamina_bar_colour'], 16))
    for t, row in enumerate(v['pspi_bar_layout']):
        struct.pack_into('>6f', out, D_LAY + 24 * t, *row)
    return bytes(out)


def pspi_bar_rows(sheet):
    """Rows for '534507E9 - PSPI Roll.patch.toml' (RollPatch.Block): (address, type, value, why) like roll_patch.pspi_rows()."""
    v = {r['id']: r['value'] for r in sheet['rows']}
    w = code()
    assert CODE + 4 * len(w) <= END
    hook = 0x48000001 | (CODE - HOOK) & 0x03FFFFFC
    return [
        ('0x%08X' % DATA, 'array', '0x' + data(v).hex().upper(), 'PSPI stamina bar: sprites 371 (PSPI\'s PP bar) and 372 (white), scales, colours, layout per gauge type'),
        ('0x%08X' % CODE, 'array', '0x' + b''.join(struct.pack('>I', x) for x in w).hex().upper(),
         'PSPI stamina bar: after the gauge frame, PSPI\'s PP bar and the stamina fill on the local player\'s vital gauge'),
        ('0x%08X' % HOOK, 'be32', '0x%08X' % hook, 'The vital gauge\'s frame sprite call (822A9968: bl 822A7EE8) goes through the PSPI stamina bar'),
        ('0x%08X' % ON, 'be32', '0x00000001', 'PSPI stamina bar on: the main patch\'s plain quad bar steps aside'),
    ]


