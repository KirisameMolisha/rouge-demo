# -*- coding: utf-8 -*-
import io
from docx import Document
d = Document(r"B:\Unity\Rouge-GDD-v0.9.1.docx")
out=[]
for pi,p in enumerate(d.paragraphs):
    t=p.text
    if any(k in t for k in ["三条支柱","三根支柱","三支柱","三条","支柱是取舍"]):
        out.append(f"P{pi}: {t[:110]}")
for ti,t in enumerate(d.tables):
    for ri,r in enumerate(t.rows):
        for c in r.cells:
            if any(k in c.text for k in ["三条支柱","三根支柱"]):
                out.append(f"T{ti} r{ri}: {c.text[:110]}")
out.append("=== 设计支柱表 ===")
for ti,t in enumerate(d.tables):
    if len(t.columns)==4 and t.rows[0].cells[0].text.strip()=="支柱":
        for r in t.rows:
            out.append("  | " + " || ".join(c.text[:40] for c in r.cells))
out.append("=== 决策点清单 ===")
for ti,t in enumerate(d.tables):
    if len(t.columns)==4 and t.rows[0].cells[0].text.strip()=="决策":
        for r in t.rows:
            out.append("  | " + " || ".join(c.text[:40] for c in r.cells))
io.open(r"B:\Unity\Rouge\tools\pillar_scan.txt","w",encoding="utf-8").write("\n".join(out))
print(len(out))
