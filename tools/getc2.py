# -*- coding: utf-8 -*-
import io, zipfile
from lxml import etree
P = r"B:\Unity\Rouge-GDD-v0.9.8.docx"
W = "{http://schemas.openxmlformats.org/wordprocessingml/2006/main}"
z = zipfile.ZipFile(P)
out=[]
if "word/comments.xml" in z.namelist():
    root = etree.fromstring(z.read("word/comments.xml"))
    for c in root.iter(W+"comment"):
        out.append(f"[id={c.get(W+'id')}] {c.get(W+'author')} {c.get(W+'date')}\n  " + "".join(t.text or "" for t in c.iter(W+"t")))
io.open(r"B:\Unity\Rouge\tools\comments2.txt","w",encoding="utf-8").write("\n\n".join(out))
print("comments:", len(out))
