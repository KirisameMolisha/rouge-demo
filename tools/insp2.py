import io
from docx import Document
from docx.oxml.ns import qn
d=Document(r"B:\Unity\Rouge-GDD-v0.6.docx")
body=d.element.body
lines=[]
idx=0
for child in body.iterchildren():
    tag=child.tag.split("}")[1]
    if tag=="p":
        txt="".join(n.text or "" for n in child.iter(qn("w:t")))
        brs=[b.get(qn("w:type")) for b in child.iter(qn("w:br"))]
        if brs or "项目大概" in txt or "一页纸摘要" in txt:
            lines.append(f"p#{idx:3d} brs={brs} text={txt[:50]!r}")
        idx+=1
    elif tag=="tbl":
        # check page break inside table
        n=len(list(child.iter(qn("w:br"))))
        if n: lines.append(f"tbl after p#{idx} has {n} br")
io.open(r"B:\Unity\Rouge\tools\pg2.txt","w",encoding="utf-8").write("\n".join(lines))
print(len(lines))
