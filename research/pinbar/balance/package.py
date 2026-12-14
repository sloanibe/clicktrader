from prepare import ROOT, D, HERE, DATA, source
from shutil import copy2
from zipfile import ZipFile, ZIP_DEFLATED
import re

dest=DATA.parent/'pinbar_review'/'mesz26_balance'
dest.mkdir(exist_ok=True)
for p in D.iterdir():
    if p.is_file():copy2(p,dest/p.name)
for ref in re.findall('href="([^"]+)"',(dest/'index.html').read_text()):
    assert ref.startswith('https://') or (dest/ref).is_file()
archive=dest/'MESZ26_balance.zip'
with ZipFile(archive,'w',ZIP_DEFLATED) as z:
    for f in D.iterdir():
        if f.is_file():z.write(f,f.name)
    for f in [source,HERE.parent/'study.py',*HERE.glob('*.py'),HERE/'README.md',HERE/'template.html']:
        z.write(f,'source/'+str(f.relative_to(ROOT)))
with ZipFile(archive) as z:
    assert z.testzip() is None
    print(len(z.namelist()),'files verified',archive)
