from docx import Document
P=r"B:\Unity\Rouge-GDD-v0.8.1.docx"
d=Document(P); n=0
for t in d.tables:
    rows=t.rows
    for r in rows[:-1]:
        for c in r.cells:
            for p in c.paragraphs:
                p.paragraph_format.keep_with_next=True
    n+=1
d.save(P); print("tables",n)
