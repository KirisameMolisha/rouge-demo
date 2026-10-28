from docx import Document
P=r"B:\Unity\Rouge-GDD-v0.8.1.docx"
d=Document(P); n=0
for p in d.paragraphs:
    if p.style.name.startswith("Heading"):
        p.paragraph_format.keep_with_next=True
        p.paragraph_format.keep_together=True
        n+=1
d.save(P); print("headings",n)
