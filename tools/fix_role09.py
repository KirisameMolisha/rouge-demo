# -*- coding: utf-8 -*-
from docx import Document
d = Document(r"B:\Unity\Rouge-GDD-v0.9.docx")
def set_cell(cell, text):
    p = cell.paragraphs[0]
    for extra in cell.paragraphs[1:]:
        extra._element.getparent().remove(extra._element)
    rs = p.runs
    if rs:
        rs[0].text = text
        for r in rs[1:]:
            r._element.getparent().remove(r._element)
    else:
        p.add_run(text)
FIX = {
 "据点设施（仓库·商店·疗养院·工作台）、角色等级与技能": "据点设施（仓库·商店·疗养院·工作台）、佣兵的等级与技能",
 "仓库物资、据点进度、角色等级与技能": "仓库物资、据点进度、佣兵的等级与技能（该佣兵死亡即失去）",
}
n=0
for t in d.tables:
    for r in t.rows:
        for c in r.cells:
            if c.text.strip() in FIX:
                set_cell(c, FIX[c.text.strip()]); n+=1
d.save(r"B:\Unity\Rouge-GDD-v0.9.docx")
print("fixed", n)
