from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.26.docx")
ps=d.paragraphs
out=[]
s=None
for i,p in enumerate(ps):
    if p.text.strip().startswith("3.4"): s=i; break
for i in range(s, s+16):
    if i<len(ps): out.append(f"{i}: {ps[i].text}")
open(r"B:\Unity\Rouge\tools\chk26.txt","w",encoding="utf-8").write("\n".join(out))
print("ok")
