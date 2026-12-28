import sys
from PIL import Image, ImageDraw
Y=(255,199,15,255); K=(26,24,20,255)
# coordinate su un riquadro 100x100, centro (50,50); ogni voce: distanza dal centro, alto, basso
FULL=dict(head=(47,83,14.5),w=6.4,side=[(11.8,40,55),(20.4,25,55.5),(29,13+5,53),(37.6,25,49.5),(45.6-0.8,33.5,44.5)])
MID=dict(head=(46,85,17),w=8.4,side=[(14.4,37,55),(26,19,55),(37.6,28,48.5)])
SMALL=dict(head=(48,86,20),w=12,side=[(18.5,33,57),(35.5,22,47)])
def mark(d,s,ox,oy,v,color):
    def bar(cx,t,b,w): d.rounded_rectangle([ox+(cx-w/2)*s,oy+t*s,ox+(cx+w/2)*s,oy+b*s],radius=w*s/2,fill=color)
    t,b,w=v['head']; bar(50,t,b,w)
    for dx,t,b in v['side']: bar(50+dx,t,b,v['w']); bar(50-dx,t,b,v['w'])
def sign(n,v,scale,dy,square=False,round_=.11):
    ss=8; N=n*ss; im=Image.new('RGBA',(N,N),(0,0,0,0))
    if square:
        ImageDraw.Draw(im).rounded_rectangle([0,0,N-1,N-1],radius=int(N*.16),fill=Y)
    else:
        side=int(N*0.755); sq=Image.new('L',(side,side),0); ImageDraw.Draw(sq).rounded_rectangle([0,0,side-1,side-1],radius=int(side*round_*1.35),fill=255)
        rot=sq.rotate(45,expand=True,resample=Image.BICUBIC); im.paste(Y,(int(N/2-rot.width/2),int(N/2-rot.height/2)),rot)
    s=N*scale/100; mark(ImageDraw.Draw(im),s,N/2-50*s,N/2-50*s+dy*N,v,K)
    return im.resize((n,n),Image.LANCZOS)
if __name__=='__main__':  # anteprima
    W=Image.new('RGBA',(1300,620),(255,255,255,255)); ImageDraw.Draw(W).rectangle([0,430,1300,620],fill=(32,32,32,255))
    a=sign(360,FULL,.78,.0); W.paste(a,(20,20),a); b=sign(360,MID,.74,0); W.paste(b,(400,20),b)
    q=sign(360,FULL,.9,0,True); W.paste(q,(790,20),q)
    x=20
    for y in (445,):
        x=20
        for n in (96,64,48,32,24,20,16):
            v=FULL if n>=64 else MID if n>=28 else SMALL
            i=sign(n,v,.78 if v is FULL else .76,0); W.paste(i,(x,y),i); x+=n+18
        for n in (48,32,24,20,16):
            v=FULL if n>=64 else MID if n>=28 else SMALL
            i=sign(n,v,.92,0,True); W.paste(i,(x,y),i); x+=n+18
    z=sign(16,SMALL,.76,0).resize((128,128),Image.NEAREST); W.paste(z,(900,445),z); z=sign(16,SMALL,.92,0,True).resize((128,128),Image.NEAREST); W.paste(z,(1050,445),z)
    W.convert('RGB').save(sys.argv[1])
