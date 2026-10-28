# -*- coding: utf-8 -*-
import io
from docx import Document

d = Document(r"B:\Unity\Rouge-GDD-v0.9.3.docx")
out = []
out.append("=== 支柱表 ===")
for t in d.tables:
    if len(t.columns) == 3 and t.rows[0].cells[0].text.strip() == "支柱":
        for r in t.rows:
            out.append("  | " + " || ".join(c.text[:46] for c in r.cells))
out.append("")
out.append("=== 8x2 机制表 ===")
idx = 0
for t in d.tables:
    if len(t.columns) == 2 and t.rows[0].cells[0].text.strip() == "字段":
        idx += 1
        rows = [r.cells[0].text.strip() for r in t.rows[1:]]
        out.append(f"  表{idx}: {len(t.rows)-1} 行 -> {rows}")
out.append("")
out.append("=== 残留检查 ===")
bad = ["三条支柱", "三根支柱", "含灵视", "三者共同", "三种玩家动机"]
for b in bad:
    hits = 0
    for p in d.paragraphs:
        if b in p.text:
            hits += 1
    for t in d.tables:
        for r in t.rows:
            for c in r.cells:
                if b in c.text:
                    hits += 1
    out.append(f"  {b}: {hits}")
io.open(r"B:\Unity\Rouge\tools\v093_check.txt", "w", encoding="utf-8").write("\n".join(out))
print("ok")
