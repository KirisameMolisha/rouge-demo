# -*- coding: utf-8 -*-
import zipfile
from lxml import etree
W="http://schemas.openxmlformats.org/wordprocessingml/2006/main"
NS={"w":W}
import glob,os
f=r"B:\Unity\Rouge-GDD-v0.9.26.docx"
z=zipfile.ZipFile(f)
names=[n for n in z.namelist() if "comment" in n.lower() or "people" in n.lower()]
print("parts:", names)
if "word/comments.xml" in names:
    com=etree.fromstring(z.read("word/comments.xml"))
    doc=etree.fromstring(z.read("word/document.xml"))
    body=doc.find("w:body",NS)
    rows=[]
    for pi,p in enumerate(body.findall("w:p",NS)):
        ids=[e.get("{%s}id"%W) for e in p.iter("{%s}commentRangeStart"%W)]
        refs=[e.get("{%s}id"%W) for e in p.iter("{%s}commentReference"%W)]
        ptxt="".join(t.text or "" for t in p.iter("{%s}t"%W))
        if ids or refs: rows.append(f"p{pi} start={ids} ref={refs} | {ptxt[:90]}")
    out=[]
    for c in com.findall("w:comment",NS):
        cid=c.get("{%s}id"%W); dt=c.get("{%s}date"%W)
        txt="".join(t.text or "" for t in c.iter("{%s}t"%W))
        out.append(f"id={cid} {dt}\n  {txt}")
    out.append("=== anchors ===")
    out+=rows
    open(r"B:\Unity\Rouge\tools\c26.txt","w",encoding="utf-8").write("\n".join(out))
    print("written", len(com.findall("w:comment",NS)))
