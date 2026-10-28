# -*- coding: utf-8 -*-
import io
from docx import Document
from docx.table import Table
d = Document(r"B:\Unity\Rouge-GDD-v0.9.docx")
hits=[]
for ti,t in enumerate(d.tables):
    for ri,r in enumerate(t.rows):
        for ci,c in enumerate(r.cells):
            if "精英怪" in c.text:
                hits.append(f"T{ti} r{ri}c{ci}: {c.text[:120]}")
for pi,p in enumerate(d.paragraphs):
    if "精英怪" in p.text:
        hits.append(f"P{pi}/{p.style.name}: {p.text[:120]}")
io.open(r"B:\Unity\Rouge\tools\elite_hits.txt","w",encoding="utf-8").write("\n".join(hits))
print(len(hits))
