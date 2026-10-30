# -*- coding: utf-8 -*-
from docx import Document
P = r"B:\Unity\Rouge-GDD-v0.9.8.docx"
d = Document(P)
n = 0
for p in d.paragraphs:
    if p.text.strip() in ("系统规则", "系统边界", "边界情况") and len(p.runs) == 1:
        p.paragraph_format.keep_with_next = True
        n += 1
d.save(P)
print("keepNext set on", n)
