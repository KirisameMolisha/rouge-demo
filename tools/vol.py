from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.20.docx")
ps=d.paragraphs
# 按 H1/H2/H3 切段，统计字数
cur=None; acc={}; order=[]
for p in ps:
    t=p.text.strip()
    if p.style.name.startswith("Heading"):
        cur=t; order.append(cur); acc[cur]=0
        continue
    if cur: acc[cur]+=len(t)
out=[]
for k in order:
    out.append(f"{acc.get(k,0):6d}  {k}")
open(r"B:\Unity\Rouge\tools\vol.txt","w",encoding="utf-8").write("\n".join(out))
print("ok")
