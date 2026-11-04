# -*- coding: utf-8 -*-
import zipfile
from lxml import etree
W="http://schemas.openxmlformats.org/wordprocessingml/2006/main"
NS={"w":W}
z=zipfile.ZipFile(r"B:\Unity\Rouge-GDD-v0.9.23.docx")
com=etree.fromstring(z.read("word/comments.xml"))
doc=etree.fromstring(z.read("word/document.xml"))
bodies={}
for c in com.findall("w:comment",NS):
    cid=c.get("{%s}id"%W)
    txt="".join(t.text or "" for t in c.iter("{%s}t"%W))
    bodies[cid]=txt
body=doc.find("w:body",NS)
rows=[]
for pi,p in enumerate(body.findall("w:p",NS)):
    ids=[e.get("{%s}id"%W) for e in p.iter("{%s}commentRangeStart"%W)]
    ptxt="".join(t.text or "" for t in p.iter("{%s}t"%W))
    if ids:
        rows.append(f"p{pi} ids={ids} | {ptxt[:70]}")
out=["=== bodies ==="]
for k in sorted(bodies,key=lambda x:int(x)):
    out.append(f"id={k}: {bodies[k]}")
out.append("=== anchors ===")
out+=rows
open(r"B:\Unity\Rouge\tools\v0923c.txt","w",encoding="utf-8").write("\n".join(out))
print("ok")
