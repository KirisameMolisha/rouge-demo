from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.26.docx")
print("tables:", len(d.tables))
for ti,t in enumerate(d.tables):
    print(ti, f"{len(t.rows)}x{len(t.columns)}", t.rows[0].cells[0].text.strip()[:20])
print("---")
for i,p in enumerate(d.paragraphs):
    if "附录" in p.text or "版本记录" in p.text or p.text.strip().startswith("提交前自查"):
        print(i, p.style.name, p.text[:50])
