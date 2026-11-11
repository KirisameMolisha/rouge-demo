from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.24.docx")
ps=d.paragraphs
out=[f"{i}: {ps[i].text}" for i in range(122,129) if i<len(ps)]
open(r"B:\Unity\Rouge\tools\b24.txt","w",encoding="utf-8").write("\n".join(out))
print("ok")
