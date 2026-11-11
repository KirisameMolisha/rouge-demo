from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.28.docx")
print([p.text for p in d.paragraphs if p.text.strip()=="边界情况（部分）"][:2], len([p for p in d.paragraphs if p.text.strip()=="边界情况（部分）"]))
