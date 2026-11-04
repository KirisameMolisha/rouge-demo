# -*- coding: utf-8 -*-
import zipfile
from lxml import etree
W="http://schemas.openxmlformats.org/wordprocessingml/2006/main"
NS={"w":W}
z=zipfile.ZipFile(r"B:\Unity\Rouge-GDD-v0.9.21.docx")
doc=etree.fromstring(z.read("word/document.xml"))
body=doc.find("w:body",NS)
rows=[]
for pi,p in enumerate(body.findall("w:p",NS)):
    ptxt="".join(t.text or "" for t in p.iter("{%s}t"%W))
    ids=[e.get("{%s}id"%W) for e in p.iter("{%s}commentRangeStart"%W)]
    ids2=[e.get("{%s}id"%W) for e in p.iter("{%s}commentReference"%W)]
    if ids or ids2:
        rows.append(f"p{pi} start={ids} ref={ids2}\n    {ptxt[:90]}")
open(r"B:\Unity\Rouge\tools\cpos.txt","w",encoding="utf-8").write("\n".join(rows))
print("ok", len(rows))
