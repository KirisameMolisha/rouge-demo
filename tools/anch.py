# -*- coding: utf-8 -*-
import io, zipfile
from lxml import etree
P = r"B:\Unity\Rouge-GDD-v0.9.8.docx"
W = "{http://schemas.openxmlformats.org/wordprocessingml/2006/main}"
z = zipfile.ZipFile(P)
root = etree.fromstring(z.read("word/document.xml"))
body = root.find(W+"body")

# 逐段收集文本，标记 commentRangeStart/End
res = {}
cur = {}
def walk(el, buf):
    tag = el.tag
    if tag == W+"commentRangeStart":
        cid = el.get(W+"id"); cur[cid] = []; res.setdefault(cid, [])
    elif tag == W+"commentRangeEnd":
        cid = el.get(W+"id")
        if cid in cur:
            res[cid].append("".join(cur.pop(cid)))
    elif tag == W+"t":
        t = el.text or ""
        buf.append(t)
        for v in cur.values():
            v.append(t)
    for ch in el:
        walk(ch, buf)

for p in body.iter(W+"p"):
    walk(p, [])

out=[]
for cid in sorted(res, key=lambda x:int(x)):
    out.append(f"[id={cid}] 锚定文本: " + " | ".join(res[cid]))
io.open(r"B:\Unity\Rouge\tools\anchors.txt","w",encoding="utf-8").write("\n".join(out))
print("\n".join(out))
