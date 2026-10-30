import io
from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.7.docx")
out=[]
for p in d.paragraphs:
    s=p.style.name; t=p.text.strip()
    if s in ("Heading 1","Heading 2","Heading 3") and t:
        out.append(f"{s:10s} {t}")
io.open(r"B:\Unity\Rouge\tools\h097.txt","w",encoding="utf-8").write("\n".join(out))
print(len(out))
