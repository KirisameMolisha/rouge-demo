# -*- coding: utf-8 -*-
import io
from docx import Document
from docx.text.paragraph import Paragraph
from docx.table import Table
d=Document(r"B:\Unity\Rouge-GDD-v0.9.4.docx")
body=d.element.body
out=[]
ti=0
for i,el in enumerate(body):
    if el.tag.endswith("}p"):
        p=Paragraph(el,d)
        t=p.text.strip()
        if t: out.append(f"{i:3d} P {p.style.name[:9]:9s} {t[:60]}")
    elif el.tag.endswith("}tbl"):
        tb=Table(el,d)
        hdr=" / ".join(c.text.strip()[:10] for c in tb.rows[0].cells)
        out.append(f"{i:3d} T{ti} {len(tb.rows)}x{len(tb.columns)} {hdr[:60]}")
        ti+=1
io.open(r"B:\Unity\Rouge\tools\seq094.txt","w",encoding="utf-8").write("\n".join(out))
print("ok")
