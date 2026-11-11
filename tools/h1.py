from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.27.docx")
for i,p in enumerate(d.paragraphs):
    if p.style.name.startswith("Heading"):
        print(i, p.style.name, repr(p.text[:30]))
