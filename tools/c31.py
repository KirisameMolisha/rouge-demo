from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.16.docx")
ps=d.paragraphs
out=[]
for i in range(47,90):
    p=ps[i]
    if p.text.strip().startswith(("3.1","3.2","作用：","定位：","设计目的：","系统边界：")):
        out.append(f"{i:3d} [{p.style.name}] {p.text[:80]}")
open(r"B:\Unity\Rouge\tools\chk31b.txt","w",encoding="utf-8").write("\n".join(out))
print("ok")
