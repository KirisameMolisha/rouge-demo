from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.16.docx")
n=0
for p in d.paragraphs:
    if p.text.strip().startswith("系统边界：") and "负责 build 来源" in p.text:
        for i,r in enumerate(p.runs):
            r.bold = (i == 0)
        n+=1
d.save(r"B:\Unity\Rouge-GDD-v0.9.16.docx")
print("fixed", n)
