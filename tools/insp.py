import io
from docx import Document
from docx.oxml.ns import qn
d=Document(r"B:\Unity\Rouge-GDD-v0.6.docx")
ps=d.paragraphs
out=[]
for i,p in enumerate(ps[:12]):
    brs=[b.get(qn("w:type")) for b in p._p.iter(qn("w:br"))]
    out.append(f"{i:3d} style={p.style.name:12s} text={p.text[:40]!r} brs={brs}")
io.open(r"B:\Unity\Rouge\tools\pg.txt","w",encoding="utf-8").write("\n".join(out))
print("ok")
