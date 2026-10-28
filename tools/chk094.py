# -*- coding: utf-8 -*-
import io
from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.4.docx")
out=[]
for i,p in enumerate(d.paragraphs):
    t=p.text.strip()
    if not t: continue
    if any(k in t for k in ["一张表","七项","表格","3.1","3.2","3.3","3.4","3.5","3.6","3.7","3.8","核心机制"]):
        out.append(f"{i:3d} {p.style.name:10s} | {t[:80]}")
out.append("--- tables ---")
for ti,t in enumerate(d.tables):
    hdr=" / ".join(c.text.strip()[:12] for c in t.rows[0].cells)
    out.append(f"T{ti} {len(t.rows)}x{len(t.columns)} | {hdr}")
    if ti in (0,):
        for r in t.rows:
            out.append("   " + " || ".join(c.text.strip()[:30] for c in r.cells))
    if len(t.columns)==4 and t.rows[0].cells[0].text.strip()=="版本":
        for r in t.rows[-2:]:
            out.append("   VR " + " || ".join(c.text.strip()[:40] for c in r.cells))
io.open(r"B:\Unity\Rouge\tools\check094.txt","w",encoding="utf-8").write("\n".join(out))
print("ok", len(out))
