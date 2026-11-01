import zipfile, re
from lxml import etree
NS={'w':'http://schemas.openxmlformats.org/wordprocessingml/2006/main'}
f=r"B:\Unity\Rouge-GDD-v0.9.15.docx"
z=zipfile.ZipFile(f)
print([n for n in z.namelist() if 'comment' in n or 'people' in n])
x=etree.fromstring(z.read('word/comments.xml'))
out=[]
for c in x.findall('w:comment',NS):
    cid=c.get('{%s}id'%NS['w']); au=c.get('{%s}author'%NS['w']); dt=c.get('{%s}date'%NS['w'])
    txt=''.join(t.text or '' for t in c.iter('{%s}t'%NS['w']))
    out.append(f"[{cid}] {au} {dt}\n    {txt}")
print("\n".join(out))
