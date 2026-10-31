from docx import Document
import io
d=Document(r"B:\Unity\Rouge-GDD-v0.9.11.docx")
ps=d.paragraphs
out=[]
cur=None
for i,p in enumerate(ps):
    t=p.text.strip()
    if p.style.name.startswith("Heading") and t.startswith("3."):
        cur=t
    if cur in ("3.1　搜刮","3.1 搜刮","3.2　背包","3.2 背包"):
        out.append(f"{i:3d} [{p.style.name}] {p.text[:90]}")
io.open(r"B:\Unity\Rouge\tools\chk31.txt","w",encoding="utf-8").write("\n".join(out))
print("ok")
