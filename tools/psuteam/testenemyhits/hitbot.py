"""Takes a creature's every attack from four sides on a practice server and checks the answer (S2C 0E07) against sheets/enemy_attacks.json (added 2026-12-26). run.sh starts it.
usage: hitbot.py <account> <rows> <mission> <rank> sega | old      sega: strength, reaction and side by the attack's own row, a row without a reaction sends the plain word, a number without
a row and a player's hits on creatures and players are as ever; old: with damage_rules sega_enemy_hits 0 every answer has the plain word."""
import sys,os,json,struct; HOW=sys.argv.pop(); HERE=os.path.dirname(os.path.abspath(__file__))
_s=open('E:/psu-work/lumia/scenes/tools/trialbot.py',encoding='utf-8').read(); exec(_s[_s.index('import re\n'):_s.index('NAT=None')])
J=lambda n: json.load(open(HERE+'/../../../sheets/%s.json'%n,encoding='utf-8')); ROWS={r['kind']:r for r in J('enemy_attacks')['rows']}; KIND={r['id']:r['kind'] for r in J('enemies')['rows']}
WORD={0x10:0x80,0x20:0x100,0x30:0x400,0x40:0x200,0x50:0x2000000}; bad=0; seenkinds=set()
def check(what,good):
    global bad
    if not good or len(sys.argv)>9: print(('ok   ' if good else 'BAD  ')+what)
    bad+=not good
enter(1,None); HA,HS,RS=0x38,0x50,0x68; foes=[]; n=0
for x in sorted((x for x in part('Enemies') if x['block']==1),key=lambda x:x['_id']):
    for w in x.get('waves') or [x]:
        for e in w['enemies']:
            for k in range(e.get('count',1)): n+=1; foes.append((0x400+n,e['enemy']))
ME=struct.unpack_from('<H',next(p for p in reversed(seen) if cmd(p)=='0236'),8)[0]
def hit(a,b,number,side=0):
    """One blow, the player at 0,0 looking along +z (facing 0); side 0 front, 1 behind, 2 and 3 the sides. (damage, status word, health left)"""
    del seen[:]; q=bytearray(HA+HS); struct.pack_into('<I',q,0,len(q)); q[4]=0x0E; q[6]=2; struct.pack_into('<I',q,0x2C,1); struct.pack_into('<III',q,HA+0xC,a,b,number)
    fx,fz=[(0,30),(0,-30),(30,0),(-30,0)][side]; q[HA+0x1C:HA+0x2C]=bytes([1,1,0,0])+struct.pack('<3f',fx,0,fz); q[HA+0x2C:HA+0x3C]=bytes([1,1,0,0])+struct.pack('<3f',0,0,0); g.sendall(q); quiet(.12)
    r=next(p for p in seen if cmd(p)=='0E07'); return struct.unpack_from('<I',r,0x34)[0],struct.unpack_from('<I',r,0x30+0x34)[0],struct.unpack_from('<I',r,0x30+0x3C)[0]
SIDE=[0,0x6800,0x2000,0x5000]      # 823AB280 for these four (compare.ps1 has every angle)
tries=0
for a,name in foes:
    row=ROWS[KIND[name]]
    for number,text in enumerate(row['attacks']+['']):
        f=int(text.split()[0],16) if text else 0; want=WORD.get(f&0x70,0) if HOW=='sega' and not f&0x400 else 0; seenkinds.add(want)
        for side in range(4):
            for k in range(25):
                d,s,left=hit(a,ME,number,side); tries+=1
                if left==0: enter(1,0)
                if d or f&0x400: break
            if f&0x400 and HOW=='sega': check('%s %d heals or strengthens: nothing happens (%d %X)'%(name,number,d,s),d==0 and not s&~0x20000); continue
            if not d: print('--   %s %d never got through (the character is too strong here)'%(name,number)); break
            got=s&~(1|0x400000|0x20000|0x800000); check('%s attack %d side %d: %d damage, word %X, wanted %X'%(name,number,side,d,got,want|(SIDE[side] if want else 0)),got==(want|(SIDE[side] if want else 0)))
d,s,left=hit(ME,foes[0][0],0,1); check('a player\'s plain hit on a creature: no fall, only the side it came from (since 2026-12-26): %d %X'%(d,s),not s&~(1|0x10|0x400000|0x20000|0x7800)); d,s,left=hit(ME,ME,0,1); check('a player on themselves: nothing',d==0)
print('PASS' if not bad else 'FAIL',HOW,tries,'blows, kinds of reaction',sorted(hex(x) for x in seenkinds))
