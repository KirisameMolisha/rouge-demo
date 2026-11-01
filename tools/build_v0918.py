# -*- coding: utf-8 -*-
import copy
from docx import Document
SRC = r"B:\Unity\Rouge-GDD-v0.9.17.docx"
DST = r"B:\Unity\Rouge-GDD-v0.9.18.docx"
d = Document(SRC)
ps = d.paragraphs
def hi(pref):
    for i,p in enumerate(ps):
        if p.style.name.startswith("Heading") and p.text.strip().startswith(pref): return i
    return -1
a,b = hi("3.3"), hi("3.4")
log=[]
for i in range(a,b):
    t = ps[i].text.strip()
    if t.startswith("作用："):
        p = ps[i]
        p.runs[0].text = "作用："
        p.runs[1].text = "玩家在本局内获得构筑组件，通过接受/拒绝、拾取/丢弃、替换/保留，改变本局的战斗方式与战力上限。"
        for r in p.runs[2:]: r.text=""
        log.append("作用 已收紧")
    if t.startswith("道具类 build 被丢弃后重新拾取"):
        p = ps[i]
        p.runs[0].text = "道具类 build 被丢弃后重新拾取：效果重新生效，等级保留，不重复叠加。"
        for r in p.runs[1:]: r.text=""
        log.append("边界情况 补等级保留")
for t in d.tables:
    for row in t.rows:
        if row.cells[0].text.strip()=="文档版本":
            pr=row.cells[1].paragraphs[0]; pr.runs[0].text="v0.9.18（草稿）"
            for r in pr.runs[1:]: r.text=""
    if len(t.columns)==4 and t.rows[0].cells[0].text.strip()=="版本":
        new_tr=copy.deepcopy(t.rows[-1]._tr); t.rows[-1]._tr.addnext(new_tr)
        cells=t.rows[-1].cells
        vals=["v0.9.18","2026-11-01","3.3 作用收紧为动词链；补充融合 build 丢弃后等级保留","按用户批复修订"]
        for i,v in enumerate(vals):
            for extra in cells[i].paragraphs[1:]: extra._p.getparent().remove(extra._p)
            pr=cells[i].paragraphs[0]; pr.runs[0].text=v
            for r in pr.runs[1:]: r.text=""
d.save(DST)
print("\n".join(log))
