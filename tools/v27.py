from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.27.docx")
ps=d.paragraphs
out=[]
for i in (90,110,111):
    out.append(f"{i}: {ps[i].text}")
open(r"B:\Unity\Rouge\tools\v27.txt","w",encoding="utf-8").write("\n\n".join(out))
print("ok")
