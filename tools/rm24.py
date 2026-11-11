from docx import Document
f=r"B:\Unity\Rouge-GDD-v0.9.24.docx"
d=Document(f)
for p in list(d.paragraphs):
    if p.text.strip().startswith("同时持有多个佣兵时"):
        p._p.getparent().remove(p._p)
d.save(f)
d2=Document(f)
print([p.text for p in d2.paragraphs][123:128])
