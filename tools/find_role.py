# -*- coding: utf-8 -*-
import io
from docx import Document
d = Document(r"B:\Unity\Rouge-GDD-v0.9.docx")
out=[]
for ti,t in enumerate(d.tables):
    for ri,r in enumerate(t.rows):
        for ci,c in enumerate(r.cells):
            if "角色" in c.text:
                out.append(f"T{ti} r{ri}c{ci}: {c.text[:90]}")
for pi,p in enumerate(d.paragraphs):
    if "角色" in p.text:
        out.append(f"P{pi}: {p.text[:90]}")
io.open(r"B:\Unity\Rouge\tools\role_hits.txt","w",encoding="utf-8").write("\n".join(out))
print(len(out))
