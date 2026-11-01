from docx import Document
import io
d=Document(r"B:\Unity\Rouge-GDD-v0.9.15.docx")
ps=d.paragraphs
start=None
for i,p in enumerate(ps):
    t=p.text.strip()
    if t.startswith("3.3") and p.style.name.startswith("Heading"):
        start=i
    elif start is not None and t.startswith("3.4") and p.style.name.startswith("Heading"):
        end=i; break
out=[]
for i in range(start, end):
    p=ps[i]
    out.append(f"{i:3d} [{p.style.name}] {p.text}")
io.open(r"B:\Unity\Rouge\tools\sec33.txt","w",encoding="utf-8").write("\n".join(out))
print("ok")




