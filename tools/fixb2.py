import copy
from docx import Document
from docx.text.paragraph import Paragraph
d=Document(r"B:\Unity\Rouge-GDD-v0.9.16.docx")
ps=d.paragraphs
def hi(prefix):
    for i,p in enumerate(ps):
        if p.style.name.startswith("Heading") and p.text.strip().startswith(prefix): return i
    return -1
a,b=hi("3.3"),hi("3.4")
fixed=0
for i in range(a,b):
    t=ps[i].text.strip()
    if t.startswith(("作用：","定位：","设计目的：")):
        for j,r in enumerate(ps[i].runs):
            r.bold = (j==0)
        fixed+=1
# 系统边界 拆成 标签行 + 正文行
for i in range(a,b):
    p=ps[i]
    if p.text.strip().startswith("系统边界："):
        body=p.text.split("：",1)[1]
        p.runs[0].text="系统边界"
        for r in p.runs[1:]: r.text=""
        p.runs[0].bold=True
        newp=copy.deepcopy(p._p)
        p._p.addnext(newp)
        par=Paragraph(newp,p._parent)
        par.runs[0].text=body
        par.runs[0].bold=False
        for r in par.runs[1:]: r.text=""
        fixed+=1
        break
d.save(r"B:\Unity\Rouge-GDD-v0.9.16.docx")
print("fixed",fixed)
