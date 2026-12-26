"""Phantasy Star Portable 2 Infinity's CAST parts in the beta (added 2026-12-25: 'theres also new clothes from pspi that are usually drops, lets set those up'; CAST parts approved
the same day). Dev tool, never shipped. Which sets: sheets/pspi_cast.json.

The work and the commands are tools/pspi_clothes.py's (make, release, check, go, undo, sheets); only this is another:
- codes 0A 06 NN 00: type 6 of the CAST parts, whole sets, NN again the disc's own place (the beta's 11 rows are its first 11). The disc has no new single torso, legs or arms.
- the rows are in itemPartsParam.ynr, the names in ItemCostumeText group 12, the explanations' group is 110 entries long.
- a CAST's piece has eight colours where clothes have five (pictures _res_01 .. _08, the glowing marks _res_09), and in its pictures two blocks of colours are the same in all
  eight: 128-159 metal, 160-191 skin (tools/pspi_clothes_shape.py).
- the disc keeps its later sets whole in the arms (its later clothes: whole in the top); they are shared over the three pieces the same way.
Its own backup folder (DATA/PSPI CAST backup) and its own releases: E:/PSU backups/pspcast-release/<version>. Clothes, CAST sets, My Room's tickets and the mission disc can be put
in and taken out in any order; the one thing left then may be entries in the middle of an archive that nothing names any more."""
import os, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pspi_clothes as M      # noqa: E402

M.__doc__ = __doc__ + '\n\n' + M.__doc__.replace('pspi_clothes', 'pspi_cast').replace('pspclothes-release', 'pspcast-release')
M.TYPE, M.TABLE, M.SCRIPT = '0a', 'itemPartsParam', 'pspi_cast'
M.TAG = 'tools/pspi_cast.py'
M.KEPT = 'PSPI CAST backup'
M.GROUP, M.TEXTS, M.OLD_ROWS = 6, 110, 11
M.TXT, M.OLD_LINES = 11, 16
M.STRETCH = '0a066e00'
M.ENTRY, M.WHAT = 180, 'CAST sets'
M.DEV_KIND = 'CAST Parts'
M.MODEL = r'51[0-3]00'
M.RELEASES = 'E:/PSU backups/pspcast-release'
M.SHEET = os.path.join(M.HERE, '..', 'sheets', 'pspi_cast.json')

if __name__ == '__main__':
    M.main()
