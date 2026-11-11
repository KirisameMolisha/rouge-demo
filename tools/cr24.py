# -*- coding: utf-8 -*-
import zipfile
from lxml import etree
W="http://schemas.openxmlformats.org/wordprocessingml/2006/main"
NS={"w":W}
z=zipfile.ZipFile(r"B:\Unity\Rouge-GDD-v0.9.24.docx")
doc=etree.fromstring(z.read("word/document.xml"))
body=doc.find("w:body",NS)
for pi,p in enumerate(body.findall("w:p",NS)):
    refs=[e.get("{%s}id"%W) for e in p.iter("{%s}commentReference"%W)]
    if refs:
        print(pi, refs, "|", "".join(t.text or "" for t in p.iter("{%s}t"%W))[:100])
