from docx import Document
import io
d=Document(r"B:\Unity\Rouge-GDD-v0.9.18.docx")
out=[]
for i,p in enumerate(d.paragraphs):
    if p.style.name.startswith("Heading"):
        out.append(f"{i:3d} [{p.style.name}] {p.text}")
out.append("---3.3---")
cur=False
for i,p in enumerate(d.paragraphs):
    if p.style.name.startswith("Heading") and p.text.strip().startswith("3.3"): cur=True
    elif p.style.name.startswith("Heading") and p.text.strip().startswith("3.4"): cur=False
    if cur: out.append(f"{i:3d} [{p.style.name}] {p.text}")
open(r"B:\Unity\Rouge\tools\headings.txt","w",encoding="utf-8").write("\n".join(out))
print("ok")



