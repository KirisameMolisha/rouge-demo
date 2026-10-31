# -*- coding: utf-8 -*-
import zipfile, re, io
from lxml import etree
P = r"B:\Unity\Rouge-GDD-v0.9.12.docx"
W = "{http://schemas.openxmlformats.org/wordprocessingml/2006/main}"
z = zipfile.ZipFile(P)
names = z.namelist()
out=[]
out.append("PARTS: " + ", ".join(n for n in names if "comment" in n.lower() or "people" in n.lower()))
if "word/comments.xml" in names:
    root = etree.fromstring(z.read("word/comments.xml"))
    for c in root.iter(W+"comment"):
        cid=c.get(W+"id"); au=c.get(W+"author"); dt=c.get(W+"date")
        txt="".join(t.text or "" for t in c.iter(W+"t"))
        out.append(f"--- id={cid} author={au} date={dt}\n{txt}")
else:
    out.append("NO comments.xml")
# anchors: paragraphs containing commentRangeStart/End
doc = etree.fromstring(z.read("word/document.xml"))
body = doc.find(W+"body")
paras = body.findall(W+"p")
for i,p in enumerate(paras):
    ids=[e.get(W+"id") for e in p.iter(W+"commentRangeStart")]
    refs=[e.get(W+"id") for e in p.iter(W+"commentReference")]
    if ids or refs:
        txt="".join(t.text or "" for t in p.iter(W+"t"))
        out.append(f"ANCHOR p{i} ids={ids} refs={refs} text={txt[:120]!r}")
io.open(r"B:\Unity\Rouge\tools\comments_now.txt","w",encoding="utf-8").write("\n".join(out))
print("done")

