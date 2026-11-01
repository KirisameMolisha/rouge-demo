from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.20.docx")
ps=d.paragraphs
out=[]
cur=False
for i,p in enumerate(ps):
    t=p.text.strip()
    if p.style.name.startswith("Heading"): cur=t.startswith("3.4")
    if cur: out.append(f"{i:3d} [{p.style.name}] {p.text}")
out.append("=== 填写状态表 ===")
for t in d.tables:
    if t.rows and "填写状态" in t.rows[0].cells[0].text:
        for r in t.rows:
            out.append(" | ".join(c.text.strip()[:60] for c in r.cells))
out.append("=== 含 3.3 的表行 ===")
for t in d.tables:
    for r in t.rows:
        row=" | ".join(c.text.strip()[:70] for c in r.cells)
        if "3.3" in row or "已定稿" in row:
            out.append(row)
open(r"B:\Unity\Rouge\tools\s34.txt","w",encoding="utf-8").write("\n".join(out))
print("ok")


