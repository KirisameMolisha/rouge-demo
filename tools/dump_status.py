import io
from docx import Document
from docx.table import Table
d = Document(r"B:\Unity\Rouge-GDD-v0.8.2.docx")
out=[]
for ti,t in enumerate(d.tables):
    if len(t.columns)==3 and len(t.rows)>=12:
        out.append(f"TABLE#{ti} {len(t.rows)}x{len(t.columns)}")
        for r in t.rows:
            out.append("  | " + " || ".join(c.text.replace(chr(10)," / ") for c in r.cells))
io.open(r"B:\Unity\Rouge\tools\status_tbl.txt","w",encoding="utf-8").write("\n".join(out))
print("tables", len(d.tables))
