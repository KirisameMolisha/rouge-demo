from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.23.docx")
ps=d.paragraphs
out=[]
for i in range(108,132):
    if i<len(ps): out.append(f"{i}: {ps[i].text}")
open(r"B:\Unity\Rouge\tools\chk23.txt","w",encoding="utf-8").write("\n".join(out))
print("ok")
