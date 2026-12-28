import sys,io,struct
sys.path.insert(0,sys.argv[1])
from marchio import sign,FULL,MID,SMALL
out=[]
for n in (256,64,48,40,32,24,20,16):
    v=FULL if n>=64 else MID if n>=28 else SMALL
    im=sign(n,v,.78 if v is FULL else .76,0)
    if n>=64: b=io.BytesIO(); im.save(b,'PNG',optimize=True); data=b.getvalue()
    else:
        px=im.load(); rows=b''.join(struct.pack('4B',px[x,y][2],px[x,y][1],px[x,y][0],px[x,y][3]) for y in range(n-1,-1,-1) for x in range(n))
        data=struct.pack('<IiiHHIIiiII',40,n,n*2,1,32,0,len(rows),0,0,0,0)+rows+b'\0'*(((n+31)//32*4)*n)
    out.append((n,data))
head=struct.pack('<HHH',0,1,len(out)); at=6+16*len(out); d=b''
for n,b in out: head+=struct.pack('<BBBBHHII',n%256,n%256,0,0,1,32,len(b),at); at+=len(b); d+=b
open(sys.argv[2],'wb').write(head+d); print('ico',len(head+d))
