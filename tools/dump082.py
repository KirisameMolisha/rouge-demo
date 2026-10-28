from docx import Document
from docx.oxml.ns import qn
from docx.text.paragraph import Paragraph
from docx.table import Table
d=Document(r"B:\Unity\Rouge-GDD-v0.8.2.docx")
out=[]
for e in d.element.body.iterchildren():
    if e.tag==qn("w:p"):
        p=Paragraph(e,d); t=p.text.strip()
        if t: out.append(f"[{p.style.name}] {t}")
    elif e.tag==qn("w:tbl"):
        t=Table(e,d); out.append(f"<TABLE {len(t.rows)}x{len(t.columns)}>")
        for r in t.rows:
            out.append("  | "+" || ".join(c.text.strip().replace("\n"," ") for c in r.cells))
open(r"B:\Unity\Rouge\tools\v082.txt","w",encoding="utf-8").write("\n".join(out))
print(len(out))
