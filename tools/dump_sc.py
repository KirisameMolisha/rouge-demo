# -*- coding: utf-8 -*-
import io
from docx import Document
d=Document(r"B:\Unity\Rouge-腐化与理智.docx")
out=[]
for p in d.paragraphs:
    t=p.text.strip()
    if t: out.append(f"[{p.style.name}] {t}")
for ti,t in enumerate(d.tables):
    out.append(f"=== TABLE {ti} ===")
    for r in t.rows:
        out.append(" | ".join(c.text.strip().replace("\n","/") for c in r.cells))
io.open(r"B:\Unity\Rouge\tools\san_corrupt_dump.txt","w",encoding="utf-8").write("\n".join(out))
print(len(out))
