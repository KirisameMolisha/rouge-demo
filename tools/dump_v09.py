import io
from docx import Document
from docx.table import Table
from docx.text.paragraph import Paragraph
d = Document(r"B:\Unity\Rouge-GDD-v0.9.docx")
body = d.element.body
out=[]
i=0
for ch in body.iterchildren():
    tag = ch.tag.split("}")[1]
    if tag=="p":
        p=Paragraph(ch,d); out.append(f"{i:4d} P/{p.style.name:14s}| {p.text[:70]}")
    elif tag=="tbl":
        t=Table(ch,d); out.append(f"{i:4d} T {len(t.rows)}x{len(t.columns)} | {t.rows[0].cells[0].text[:40]}")
    i+=1
io.open(r"B:\Unity\Rouge\tools\v09_blocks.txt","w",encoding="utf-8").write("\n".join(out))
print("blocks", i)
