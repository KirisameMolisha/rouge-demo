# -*- coding: utf-8 -*-
import io
from docx import Document
from docx.table import Table
from docx.text.paragraph import Paragraph
d=Document(r"B:\Unity\Rouge-GDD-v0.8.1.docx")
out=[]
for i,ch in enumerate(d.element.body.iterchildren()):
    tag=ch.tag.split("}")[1]
    if tag=="p":
        p=Paragraph(ch,d)
        if p.text.strip() or p.style.name.startswith("Heading"):
            out.append(f"{i:3d} [{p.style.name}] {p.text}")
    elif tag=="tbl":
        t=Table(ch,d)
        out.append(f"{i:3d} <TABLE {len(t.rows)}x{len(t.columns)}>")
        for r in t.rows:
            out.append("      | "+" || ".join(c.text.replace("\n"," ") for c in r.cells))
io.open(r"B:\Unity\Rouge\tools\v081.txt","w",encoding="utf-8").write("\n".join(out))
print("lines",len(out))
