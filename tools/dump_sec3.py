import io
from docx import Document
from docx.table import Table
from docx.text.paragraph import Paragraph
d = Document(r"B:\Unity\Rouge-GDD-v0.8.2.docx")
body = d.element.body
out=[]
i=0
for ch in body.iterchildren():
    tag = ch.tag.split("}")[1]
    if 53 <= i <= 72:
        if tag=="p":
            p=Paragraph(ch,d); out.append(f"[{i}] P/{p.style.name}: {p.text}")
        elif tag=="tbl":
            t=Table(ch,d)
            out.append(f"[{i}] TABLE {len(t.rows)}x{len(t.columns)}")
            for r in t.rows:
                out.append("   | " + " || ".join(c.text.replace(chr(10)," / ") for c in r.cells))
    i+=1
io.open(r"B:\Unity\Rouge\tools\sec3_full.txt","w",encoding="utf-8").write("\n".join(out))
print("ok")
