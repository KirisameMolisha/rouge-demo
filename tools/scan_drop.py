from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.9.docx")
for i,p in enumerate(d.paragraphs):
    t=p.text.strip()
    if "掉落" in t or "丢失" in t or "散落" in t:
        print(i, "|", p.style.name, "|", t[:160])
print("=== tables ===")
for ti,tb in enumerate(d.tables):
    for ri,row in enumerate(tb.rows):
        line=" || ".join(c.text.strip() for c in row.cells)
        if "掉落" in line or "丢失" in line:
            print(f"T{ti} r{ri} |", line[:160])
