from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.25.docx")
ps=d.paragraphs
out=[]
for i,p in enumerate(ps):
    t=p.text.strip()
    if t.startswith("附录") or t.startswith("提交前自查") or t.startswith("附：填写状态") or "版本记录" in t:
        out.append(f"{i} [{p.style.name}] {t[:60]}")
out.append("--- total paragraphs: %d ---"%len(ps))
out.append("--- tables ---")
for ti,t in enumerate(d.tables):
    out.append(f"T{ti} {len(t.rows)}x{len(t.columns)} first={t.rows[0].cells[0].text.strip()[:20]}")
open(r"B:\Unity\Rouge\tools\struct25.txt","w",encoding="utf-8").write("\n".join(out))
print("ok")
