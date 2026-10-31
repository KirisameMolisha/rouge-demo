# -*- coding: utf-8 -*-
import io, zipfile, re
from lxml import etree
P = r"B:\Unity\Rouge-GDD-v0.9.8.docx"
z = zipfile.ZipFile(P)
names = [n for n in z.namelist() if "comment" in n.lower()]
print("parts:", names)
out=[]
if "word/comments.xml" in names:
    root = etree.fromstring(z.read("word/comments.xml"))
    W = "{http://schemas.openxmlformats.org/wordprocessingml/2006/main}"
    for c in root.iter(W+"comment"):
        cid = c.get(W+"id"); au = c.get(W+"author"); dt = c.get(W+"date")
        txt = "".join(t.text or "" for t in c.iter(W+"t"))
        out.append(f"[id={cid}] author={au} date={dt}\n  {txt}")
io.open(r"B:\Unity\Rouge\tools\comments.txt","w",encoding="utf-8").write("\n".join(out))
print("count", len(out))
