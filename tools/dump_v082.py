import io, sys
from docx import Document
from docx.table import Table
from docx.text.paragraph import Paragraph
d = Document(r"B:\Unity\Rouge-GDD-v0.8.2.docx")
body = d.element.body
lines=[]
i=0
for ch in body.iterchildren():
    tag = ch.tag.split("}")[1]
    if tag=="p":
        p=Paragraph(ch,d); lines.append(f"{i:4d} P  {p.style.name:12s} | {p.text[:80]}")
    elif tag=="tbl":
        t=Table(ch,d); lines.append(f"{i:4d} T  {len(t.rows)}x{len(t.columns)} | {t.rows[0].cells[0].text[:50]}")
    else:
        lines.append(f"{i:4d} {tag}")
    i+=1
io.open(r"B:\Unity\Rouge\tools\v082_blocks.txt","w",encoding="utf-8").write("\n".join(lines))
print("blocks", i)
