import io
from docx import Document
from docx.oxml.ns import qn
from docx.table import Table
from docx.text.paragraph import Paragraph

d = Document(r"B:\Unity\Rouge-GDD-v0.8-用户修改意见版本.docx")
body = d.element.body
lines = []
for i, ch in enumerate(body.iterchildren()):
    if ch.tag == qn("w:p"):
        p = Paragraph(ch, d)
        t = p.text.strip()
        st = p.style.name
        if st.startswith("Heading") or t:
            lines.append(f"{i:3d} P  {st:10s} {t[:70]}")
    elif ch.tag == qn("w:tbl"):
        tb = Table(ch, d)
        first = tb.rows[0].cells[0].text.strip()[:30] if tb.rows else ""
        lines.append(f"{i:3d} T  {len(tb.rows)}x{len(tb.columns)}  head={first}")
io.open(r"B:\Unity\Rouge\tools\blocks_v08.txt","w",encoding="utf-8").write("\n".join(lines))
print("blocks", len(lines))
