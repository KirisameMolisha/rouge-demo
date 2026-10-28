from docx import Document
from docx.oxml.ns import qn
P=r"B:\Unity\Rouge-GDD-v0.8.1.docx"
d=Document(P); cleared=0; applied=0
for t in d.tables:
    for r in t.rows:
        for c in r.cells:
            for p in c.paragraphs:
                if p.paragraph_format.keep_with_next:
                    p.paragraph_format.keep_with_next=None; cleared+=1
    for r in t.rows[:2]:
        for c in r.cells:
            for p in c.paragraphs:
                p.paragraph_format.keep_with_next=True; applied+=1
d.save(P); print("cleared",cleared,"applied",applied)
