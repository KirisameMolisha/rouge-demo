from docx import Document
f=r"B:\Unity\Rouge-GDD-v0.9.26.docx"
d=Document(f)
for p in d.paragraphs:
    if p.text.strip().startswith("每次升级获得技能点"):
        p.runs[0].text="技能点用于解锁该角色的技能树，解锁不可撤回。"
        for r in p.runs[1:]: r.text=""
        print("dedup rule3")
d.save(f)
d2=Document(f)
print("--- TOC ---")
for i,p in enumerate(d2.paragraphs[:24]):
    if p.text.strip(): print(i, p.text.strip()[:40])
