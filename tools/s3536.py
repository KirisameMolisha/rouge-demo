from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.16.docx")
ps=d.paragraphs
out=[];cur=False
for i,p in enumerate(ps):
    t=p.text.strip()
    if p.style.name.startswith("Heading"):
        cur = t.startswith("3.5") or t.startswith("3.6")
    if cur: out.append(f"{i:3d} [{p.style.name}] {p.text}")
# 全文灵视命中
hits=[(i,p.text[:60]) for i,p in enumerate(ps) if "灵视" in p.text]
out.append("--- 灵视命中 %d ---"%len(hits))
for i,t in hits: out.append(f"{i:3d} {t}")
open(r"B:\Unity\Rouge\tools\s3536.txt","w",encoding="utf-8").write("\n".join(out))
print("ok", len(hits))
