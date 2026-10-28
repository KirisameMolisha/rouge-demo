from docx import Document
P=r"B:\Unity\Rouge-GDD-v0.8.2.docx"
d=Document(P); n=0
for p in d.paragraphs:
    if p.text.strip()=="两种撤离点的分工":
        p.paragraph_format.keep_with_next=True; n+=1
for t in d.tables:
    if len(t.columns)==3 and t.rows[0].cells[1].text.strip()=="常规撤离点":
        for r in t.rows[:2]:
            for c in r.cells:
                for p in c.paragraphs: p.paragraph_format.keep_with_next=True
        n+=1
d.save(P); print("keep",n)
