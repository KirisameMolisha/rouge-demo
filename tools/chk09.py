import io
from docx import Document
d = Document(r"B:\Unity\Rouge-GDD-v0.9.docx")
allt=[]
for p in d.paragraphs: allt.append(p.text)
for t in d.tables:
    for r in t.rows:
        for c in r.cells: allt.append(c.text)
blob="\n".join(allt)
for kw in ["v0.8.2","3.7","第八节","7.3 说明","精英怪","战斗与敌人分层","局外成长"]:
    print(kw, "->", blob.count(kw))
print("---version table---")
for t in d.tables:
    if len(t.columns)==4 and t.rows[0].cells[0].text.strip()=="版本":
        for r in t.rows[-3:]:
            print(" | ".join(c.text for c in r.cells))
