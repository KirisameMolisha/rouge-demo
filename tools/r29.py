import io
from docx import Document
from docx.oxml.ns import qn
d=Document(r"B:\Unity\Rouge-GDD-v0.9.29.docx")
body=d.element.body
out=[]
for pi,p in enumerate(d.paragraphs):
    txt=""
    hit=None
    for el in p._p.iter():
        if el.tag==qn("w:t"): txt+=el.text or ""
        if el.tag==qn("w:commentReference"):
            hit=(el.get(qn("w:id")), len(txt))
    if hit:
        out.append(f"para={pi} id={hit[0]} at_char={hit[1]} text={p.text!r}")
io.open(r"B:\Unity\Rouge\tools\ref29.txt","w",encoding="utf-8").write("\n".join(out))
print("ok")
