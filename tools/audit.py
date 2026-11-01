from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.20.docx")
ps=d.paragraphs
out=[]
cur="(封面)"
counts={}
short={}
for i,p in enumerate(ps):
    t=p.text.strip()
    if p.style.name.startswith("Heading"):
        cur=t
        out.append(f"{i:3d} [{p.style.name}] {t}")
    if "灵视" in t:
        counts[cur]=counts.get(cur,0)+1
    if t in ("待写。","待写","待定。"):
        short[cur]=short.get(cur,0)+1
out.append("=== 灵视 分布 ===")
for k,v in counts.items(): out.append(f"{v}  {k}")
out.append("=== 待写/待定 分布 ===")
for k,v in short.items(): out.append(f"{v}  {k}")
open(r"B:\Unity\Rouge\tools\audit.txt","w",encoding="utf-8").write("\n".join(out))
print("ok")
