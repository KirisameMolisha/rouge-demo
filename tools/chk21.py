from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.21.docx")
ps=d.paragraphs
out=[f"{i}: {ps[i].text}" for i in range(110,130)]
open(r"B:\Unity\Rouge\tools\chk21.txt","w",encoding="utf-8").write("\n".join(out))
print("ok")
