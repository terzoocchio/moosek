import sys
from fontTools.ttLib import TTFont
from fontTools.varLib import instancer
from fontTools import subset
src,out=sys.argv[1],sys.argv[2]
names={400:'Regular',500:'Medium',600:'SemiBold',700:'Bold'}
for w,n in names.items():
    f=TTFont(src); f=instancer.instantiateVariableFont(f,{'wght':w},inplace=False)
    opt=subset.Options(); opt.layout_features=['*']; opt.name_IDs=['*']; opt.notdef_outline=True; opt.glyph_names=False; opt.hinting=False
    s=subset.Subsetter(opt); s.populate(unicodes=list(range(0x20,0x250))+list(range(0x1E00,0x1F00))+list(range(0x2010,0x2040))+[0x20AC,0x2122,0x2190,0x2191,0x2192,0x2193,0x2212,0x2026,0x00D7]); s.subset(f)
    fam='National Park'; nm=f['name']; nm.names=[r for r in nm.names if r.nameID not in (1,2,3,4,6,16,17,21,22,25)]
    legacy=(fam,n) if n in('Regular','Bold') else (fam+' '+n,'Regular')
    def put(i,v): nm.setName(v,i,3,1,0x409)
    put(1,legacy[0]); put(2,legacy[1]); put(3,f'Moosek {fam} {n}'); put(4,f'{fam} {n}'.replace(' Regular','')); put(6,f'NationalPark-{n}')
    if legacy[0]!=fam: put(16,fam); put(17,n)
    f['OS/2'].usWeightClass=w; sel=f['OS/2'].fsSelection & ~(1|32|64); f['OS/2'].fsSelection=sel|(32 if n=='Bold' else 64 if n=='Regular' else 0); f['head'].macStyle=1 if n=='Bold' else 0
    for t in ('STAT','fvar','avar','gvar','HVAR','MVAR','DSIG'): 
        if t in f: del f[t]
    f.save(f'{out}/NationalPark-{n}.ttf'); print(n, len(f.getGlyphOrder()), f['hhea'].ascent, f['hhea'].descent, f['OS/2'].sTypoLineGap, f['head'].unitsPerEm, f['OS/2'].usWinAscent, f['OS/2'].usWinDescent)
