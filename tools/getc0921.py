# -*- coding: utf-8 -*-
import zipfile, re
from lxml import etree
W="http://schemas.openxmlformats.org/wordprocessingml/2006/main"
NS={"w":W}
f=r"B:\Unity\Rouge-GDD-v0.9.21.docx"
z=zipfile.ZipFile(f)
doc=etree.fromstring(z.read("word/document.xml"))
com=etree.fromstring(z.read("word/comments.xml"))

# comment bodies
bodies={}
for c in com.findall("w:comment", NS):
    cid=c.get("{%s}id"%W)
    author=c.get("{%s}author"%W) or ""
    date=c.get("{%s}date"%W) or ""
    txt="".join(t.text or "" for t in c.iter("{%s}t"%W))
    bodies[cid]=(author,date,txt)

# anchors: walk in document order
anchors={}
cur=None; buf=[]
for el in doc.iter():
    tag=etree.QName(el).localname
    if tag=="commentRangeStart":
        cur=el.get("{%s}id"%W); buf=[]
    elif tag=="commentRangeEnd":
        if cur is not None:
            anchors[cur]="".join(buf)
        cur=None; buf=[]
    elif tag=="t" and cur is not None:
        buf.append(el.text or "")

out=[]
for cid in sorted(bodies, key=lambda x:int(x)):
    a,d,t=bodies[cid]
    out.append(f"=== id={cid}  {a}  {d}\n[锚点] {anchors.get(cid,'(未找到)')}\n[批注] {t}\n")
open(r"B:\Unity\Rouge\tools\comments0921.txt","w",encoding="utf-8").write("\n".join(out))
print("count", len(bodies))
