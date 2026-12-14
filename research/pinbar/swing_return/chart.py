from replay import *
from pathlib import Path
from shutil import copy2
import json
import zipfile
HERE=Path(__file__).parent
dest=Path('/mnt/c/rangebar_diagnostics/pinbar_review/swing_return')
dest.mkdir(exist_ok=True)
b,days=get('Z')
data=[]
for r in read(OUT/'examples.csv'):
    i=int(r['i']);j=int(r['exit_index'])
    assert b[i].time==r['day']+' '+r['time']
    assert b[j].time[11:]==r['exit_time']
    data.append(dict(**r,bars_data=[[v.time[11:],v.o/4,v.h/4,v.l/4,v.c/4,round(v.fast/4,3),round(v.slow/4,3)] for v in b[i-10:j+3]]))
assert len(data)==2
(OUT/'index.html').write_text((HERE/'review.html').read_text().replace('SIGNALS',json.dumps(data)))
for f in [OUT/'index.html',HERE/'README.md',OUT/'examples.csv',*OUT.glob('*wick*.csv'),*OUT.glob('*touch24*.csv')]:
    copy2(f,dest/f.name)
with zipfile.ZipFile(dest/'research.zip','w',zipfile.ZIP_DEFLATED) as z:
    for f in [*HERE.glob('*.py'),HERE/'README.md',HERE/'review.html',*OUT.glob('*.csv'),OUT/'index.html',HERE.parent/'balance/prepare.py',HERE.parent/'study.py']:
        z.write(f,f.relative_to(D.parents[1]))
