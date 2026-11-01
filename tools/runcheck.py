# -*- coding: utf-8 -*-
from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.14.docx")
for i,p in enumerate(d.paragraphs):
    t=p.text.strip()
    if t.startswith("作用：") and ("腐化是佣兵" in t or "提供跨局的战力" in t):
        print("---", i, t[:20])
        for j,r in enumerate(p.runs):
            print(f"  run{j} bold={r.bold} font={r.font.name} size={r.font.size} text={r.text[:30]!r}")
