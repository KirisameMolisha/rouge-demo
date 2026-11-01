# -*- coding: utf-8 -*-
import io
from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.13.docx")
out=[]
for i,p in enumerate(d.paragraphs):
    t=p.text.strip()
    if any(k in t for k in ("理智","腐化","灵视","疯狂","篡夺")):
        out.append(f"{i:3d} [{p.style.name}] {t}")
for ti,t in enumerate(d.tables):
    for r in t.rows:
        line=" | ".join(c.text.strip().replace("\n","/") for c in r.cells)
        if any(k in line for k in ("理智","腐化","灵视","疯狂","篡夺")):
            out.append(f"T{ti} | {line[:200]}")
io.open(r"B:\Unity\Rouge\tools\san_scan.txt","w",encoding="utf-8").write("\n".join(out))
print(len(out))
