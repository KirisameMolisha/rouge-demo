from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.9.docx")
for p in d.paragraphs:
    t=p.text.strip()
    if t.startswith("成长渴望") or t.startswith("背包是玩家在局内") or t.startswith("通过格数"):
        print("-", t[:110])
for tb in d.tables:
    if tb.rows[0].cells[0].text.strip()=="版本":
        print("VER ROWS:", len(tb.rows), "|", tb.rows[-1].cells[0].text, tb.rows[-1].cells[1].text)
