from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.25.docx")
ps=d.paragraphs
out=[]
start=None
for i,p in enumerate(ps):
    if p.text.strip().startswith("3.4"): start=i; break
for i in range(start, start+22):
    if i<len(ps): out.append(f"{i}: {ps[i].text}")
open(r"B:\Unity\Rouge\tools\chk25.txt","w",encoding="utf-8").write("\n".join(out))
print("ok")
