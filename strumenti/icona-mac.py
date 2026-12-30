import sys,os
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from PIL import Image,ImageDraw
from marchio import mark,FULL,MID,SMALL,Y,K
# L'icona per Mac: quadrato dagli angoli tondi, con il margine che macOS si aspetta (824 su 1024)
def icon(n):
    v=FULL if n>=64 else MID if n>=32 else SMALL
    N=max(n*8,1024) if n<512 else n*4; im=Image.new('RGBA',(N,N),(0,0,0,0)); d=ImageDraw.Draw(im)
    edge=N*100/1024; d.rounded_rectangle([edge,edge,N-edge,N-edge],radius=N*185/1024,fill=Y)
    s=N*.70/100; mark(d,s,N/2-50*s,N/2-50*s,v,K)
    return im.resize((n,n),Image.LANCZOS)
sizes=(16,32,64,128,256,512,1024)
images=[icon(n) for n in sizes]
images[-1].save(sys.argv[1],format='ICNS',append_images=images[:-1])
if len(sys.argv)>2: images[-1].resize((512,512),Image.LANCZOS).save(sys.argv[2])
