import re,sys,io
src,out=sys.argv[1],sys.argv[2]
names=dict(Play='fill/play-fill',Pause='fill/pause-fill',Next='fill/skip-forward-fill',Previous='fill/skip-back-fill',Shuffle='bold/shuffle-bold',Repeat='bold/repeat-bold',RepeatOnce='bold/repeat-once-bold',
 Lyrics='bold/microphone-stage-bold',Queue='bold/queue-bold',Search='bold/magnifying-glass-bold',Gear='bold/gear-six-bold',Close='bold/x-bold',Minimize='regular/minus',Maximize='regular/square',CloseWindow='regular/x',Restore='regular/copy',
 VolumeHigh='fill/speaker-high-fill',VolumeLow='fill/speaker-low-fill',VolumeOff='fill/speaker-x-fill',More='bold/dots-three-bold',Plus='bold/plus-bold',Edit='bold/pencil-simple-bold',Folder='bold/folder-open-bold',Trash='bold/trash-bold',
 Back='bold/arrow-left-bold',Right='bold/caret-right-bold',Down='bold/caret-down-bold',Up='bold/caret-up-bold',Check='bold/check-bold',Warning='bold/warning-circle-bold',Notes='fill/music-notes-fill',Image='bold/image-bold',Expand='bold/arrows-out-bold',Shrink='bold/arrows-in-bold',Mini='bold/picture-in-picture-bold',
 Cloud='bold/cloud-arrow-down-bold',Undo='bold/arrow-counter-clockwise-bold',Playlist='bold/playlist-bold',Fix='bold/wrench-bold',Next1='bold/arrow-bend-down-right-bold',Options='bold/sliders-horizontal-bold',Moon='fill/moon-fill',
 Equalizer='bold/faders-bold',Heart='bold/heart-bold',HeartFull='fill/heart-fill',Filter='bold/funnel-bold',Crossfade='bold/intersect-bold')
def norm(d):
    # numeri e comandi separati in modo esplicito: il lettore di WPF è meno tollerante di quello SVG
    t=re.findall(r'[A-Za-z]|[-+]?(?:\d*\.\d+|\d+\.?)(?:[eE][-+]?\d+)?',d); res=[]; cmd=None; k=0
    i=0
    while i<len(t):
        if t[i].isalpha() and t[i] not in 'eE': cmd=t[i]; k=0; res.append(cmd); i+=1; continue
        res.append(t[i]); k+=1; i+=1
    return re.sub(r'([A-Za-z]) ',r'\1',' '.join(res))
b=io.StringIO(); b.write('<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">\n    <!-- Phosphor Icons (MIT), riquadro 256x256. Generato da strumenti/icone.py -->\n')
for k,f in names.items():
    s=open(f'{src}/{f}.svg',encoding='utf-8').read(); ds=re.findall(r'<path d="([^"]+)"',s); assert ds and s.count('<path')==len(ds),f
    b.write(f'    <Geometry x:Key="Icon{k}">F1 {" ".join(norm(d) for d in ds)}</Geometry>\n')
b.write('</ResourceDictionary>\n'); open(out,'w',encoding='utf-8',newline='\n').write(b.getvalue()); print(len(names),'icone')
