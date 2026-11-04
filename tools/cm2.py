# -*- coding: utf-8 -*-
import zipfile
from lxml import etree
W="http://schemas.openxmlformats.org/wordprocessingml/2006/main"
NS={"w":W}
z=zipfile.ZipFile(r"B:\Unity\Rouge-GDD-v0.9.21.docx")
com=etree.fromstring(z.read("word/comments.xml"))
for c in com.findall("w:comment", NS):
    cid=c.get("{%s}id"%W)
    paras=["".join(t.text or "" for t in p.iter("{%s}t"%W)) for p in c.findall("w:p", NS)]
    print(f"--- id={cid}")
    for p in paras: print("   ", repr(p))
