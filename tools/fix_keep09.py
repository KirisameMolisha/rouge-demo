# -*- coding: utf-8 -*-
from docx import Document
d = Document(r"B:\Unity\Rouge-GDD-v0.9.docx")
n=0
for t in d.tables:
    for ri, r in enumerate(t.rows):
        for c in r.cells:
            for p in c.paragraphs:
                p.paragraph_format.keep_with_next = (ri <= 1)
        n+=1
d.save(r"B:\Unity\Rouge-GDD-v0.9.docx")
print("rows touched", n)
