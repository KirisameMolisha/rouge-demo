import io
from docx import Document
from docx.table import Table
from docx.text.paragraph import Paragraph
from docx.oxml.ns import qn

d = Document(r"B:\Unity\Rouge-GDD-v0.6.docx")
body = d.element.body
out = []
def walk(parent_el):
    for child in parent_el.iterchildren():
        if child.tag == qn('w:p'):
            p = Paragraph(child, d)
            t = p.text.strip()
            st = p.style.name
            if st.startswith('Heading'):
                out.append(f"\n[{st}] {t}")
            elif t:
                out.append(t)
        elif child.tag == qn('w:tbl'):
            tb = Table(child, d)
            out.append(f"<TABLE {len(tb.rows)}x{len(tb.columns)}>")
            for r in tb.rows:
                cells = []
                seen = set()
                for c in r.cells:
                    if id(c._tc) in seen: continue
                    seen.add(id(c._tc))
                    cells.append(c.text.replace("\n"," / ").strip())
                out.append("  | " + " || ".join(cells))
            out.append("</TABLE>")
walk(body)
io.open(r"B:\Unity\Rouge\tools\v07.txt","w",encoding="utf-8").write("\n".join(out))
print("lines", len(out))
