from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.26.docx")
ps=d.paragraphs
out=[]
for i in range(85,126):
    if i<len(ps):
        p=ps[i]
        bold=[r.bold for r in p.runs][:4]
        font=[ (r.font.name) for r in p.runs][:3]
        out.append(f"{i} [{p.style.name}] b={bold} f={font} | {p.text}")
open(r"B:\Unity\Rouge\tools\d34.txt","w",encoding="utf-8").write("\n".join(out))
print("ok")
