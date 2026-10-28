from docx import Document
from docx.oxml.ns import qn
P=r"B:\Unity\Rouge-GDD-v0.8.1.docx"
d=Document(P)
def cell_set(c,text):
    p=c.paragraphs[0]
    rs=p.runs
    if not rs: p.add_run(text)
    else:
        rs[0].text=text
        for r in rs[1:]: r._r.getparent().remove(r._r)
    for e in c.paragraphs[1:]: e._p.getparent().remove(e._p)
done=False
for t in d.tables:
    for row in t.rows:
        for c in row.cells:
            if c.text.strip().startswith("第 5–7 节描述的形态"):
                cell_set(c,"第 2、3、5 节描述的形态：3 段结构、理智与腐化、赐福、据点四个设施、多资源经济")
                done=True
d.save(P)
print("fixed" if done else "not found")
