from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.21.docx")
out=[]
for p in d.paragraphs:
    t=p.text.strip()
    if t.startswith("设计目的"):
        out.append(f"{len(t)}字 | {t}")
open(r"B:\Unity\Rouge\tools\mudi.txt","w",encoding="utf-8").write("\n\n".join(out))
print("ok")
