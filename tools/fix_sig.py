from docx import Document
P=r"B:\Unity\Rouge-GDD-v0.8.1.docx"
d=Document(P)
def cell_set(c,text):
    p=c.paragraphs[0]; rs=p.runs
    if not rs: p.add_run(text)
    else:
        rs[0].text=text
        for r in rs[1:]: r._r.getparent().remove(r._r)
    for e in c.paragraphs[1:]: e._p.getparent().remove(e._p)
n=0
for t in d.tables:
    for row in t.rows:
        for c in row.cells:
            if c.text.strip().startswith("B 档试玩中失败信号 A 消失"):
                cell_set(c,"B 档试玩中玩家稳定出现「贪到极限」的行为之后"); n+=1
d.save(P); print("fixed",n)
