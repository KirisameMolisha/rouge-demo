from docx import Document
from docx.oxml.ns import qn
P=r"B:\Unity\Rouge-GDD-v0.8.2.docx"
d=Document(P)
def cell_set(c,text):
    p=c.paragraphs[0]; rs=p.runs
    if not rs: p.add_run(text)
    else:
        rs[0].text=text
        for r in rs[1:]: r._r.getparent().remove(r._r)
    for e in c.paragraphs[1:]: e._p.getparent().remove(e._p)
n=0
for p in d.paragraphs:
    if p.text.startswith("【本节现状】"):
        rs=p.runs
        rs[0].text="【本节现状】3.2–3.6 已定稿；3.1 只定了方向，细则待你拍；3.7 是原第 3 章的战斗内容，未经你确认，标记为待审。"
        for r in rs[1:]: r._r.getparent().remove(r._r)
        n+=1
for t in d.tables:
    for row in t.rows:
        if row.cells[0].text.strip().startswith("3 核心机制规格"):
            cell_set(row.cells[2],"3.1 搜刮背包未定；3.7 待你审"); n+=1
d.save(P)
# 校验对照表
d2=Document(P)
for t in d2.tables:
    if len(t.columns)==3 and t.rows[0].cells[1].text.strip()=="常规撤离点":
        print("rows",len(t.rows))
        for r in t.rows: print(" | ".join(c.text.strip() for c in r.cells))
print("edits",n)
