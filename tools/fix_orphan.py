# -*- coding: utf-8 -*-
from docx import Document

P = r"B:\Unity\Rouge-GDD-v0.6.docx"
d = Document(P)
ps = d.paragraphs
for i, p in enumerate(ps):
    t = p.text.strip()
    if t.startswith("1. 趣味假设") or t.startswith("1.趣味假设"):
        p.paragraph_format.keep_with_next = True
        if i + 1 < len(ps):
            ps[i + 1].paragraph_format.keep_with_next = True
        print("marked:", t)
        break
d.save(P)
