from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.20.docx")
ps=d.paragraphs
out=[];cur=False
for i,p in enumerate(ps):
    t=p.text.strip()
    if p.style.name.startswith("Heading"):
        cur=t.startswith("3.4")
    if cur: out.append(f"{i:3d} [{p.style.name}] {p.text}")
open(r"B:\Unity\Rouge\tools\d34.txt","w",encoding="utf-8").write("\n".join(out))
print("ok")
