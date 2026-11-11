from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.24.docx")
ps=d.paragraphs
out=[]
for i,p in enumerate(ps):
    t=p.text.strip()
    if t.startswith("3.4") or t.startswith("3.5") or t.startswith("3.6"):
        out.append(f"--- {i}: {t}")
        for j in range(i+1, min(i+14, len(ps))):
            out.append(f"{j}: {ps[j].text}")
open(r"B:\Unity\Rouge\tools\chk24.txt","w",encoding="utf-8").write("\n".join(out))
print("ok")
