# -*- coding: utf-8 -*-
import io
from docx import Document
from docx.oxml.ns import qn
d=Document(r"B:\Unity\Rouge-GDD-v0.9.4.docx")
out=[]
for i,p in enumerate(d.paragraphs):
    t=p.text.strip()
    if not t: continue
    pPr=p._p.pPr
    kn = pPr is not None and pPr.find(qn("w:keepNext")) is not None
    kl = pPr is not None and pPr.find(qn("w:keepLines")) is not None
    if t.startswith("3.") or "仍待你定" in t[:6] or "失败状态" in t[:6] or "【" in t[:2]:
        out.append(f"{i:3d} {p.style.name:10s} keepNext={kn} keepLines={kl} | {t[:50]}")
io.open(r"B:\Unity\Rouge\tools\keep.txt","w",encoding="utf-8").write("\n".join(out))
print(len(out))
