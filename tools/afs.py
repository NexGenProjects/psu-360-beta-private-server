import struct,sys
def afs(path):
    f=open(path,'rb'); h=f.read(8)
    assert h[:3]==b'AFS', h
    n=struct.unpack('<I',h[4:8])[0]
    t=f.read(8*(n+1)); ents=[struct.unpack('<II',t[i*8:i*8+8]) for i in range(n)]
    noff,nsz=struct.unpack('<II',t[n*8:n*8+8])
    names=[]
    if noff:
        f.seek(noff); nt=f.read(nsz)
        for i in range(n):
            names.append(nt[i*48:i*48+32].split(b'\0')[0].decode('latin1'))
    else: names=['#%d'%i for i in range(n)]
    return [(names[i],ents[i][0],ents[i][1]) for i in range(n)]
if __name__=='__main__':
    for p in sys.argv[1:]:
        e=afs(p); print(p.split('/')[-1], len(e), 'entries'); 
        import collections
        print(' kinds', collections.Counter((x[0].split('_')[0] if '_' in x[0] else x[0][:2]) for x in e).most_common(15))
        print(' sample', [x[0] for x in e[:12]], [x[0] for x in e[-6:]])
