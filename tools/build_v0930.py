# -*- coding: utf-8 -*-
from docx import Document
from docx.oxml.ns import qn
SRC=r"B:\Unity\Rouge-GDD-v0.9.29.docx"
DST=r"B:\Unity\Rouge-GDD-v0.9.30.docx"
d=Document(SRC)
def setfont(run,name,bold=None):
    run.font.name=name
    rPr=run._element.get_or_add_rPr()
    rf=rPr.find(qn("w:rFonts"))
    if rf is None:
        from docx.oxml import OxmlElement
        rf=OxmlElement("w:rFonts"); rPr.insert(0,rf)
    for a in ("w:ascii","w:hAnsi","w:eastAsia"):
        rf.set(qn(a),name)
    if bold is not None: run.font.bold=bold
# pass 1: 宋体/黑体 -> 微软雅黑, 取消粗体
n1=0
for p in d.paragraphs:
    for r in p.runs:
        if r.font.name in ("宋体","黑体"):
            setfont(r,"微软雅黑",False); n1+=1
# pass 2: 标签加粗
INLINE=("作用：","定位：","设计目的：","落地相关内容：")
STANDALONE=("系统边界","系统规则","边界情况（部分）","失败状态")
n2=0
for p in d.paragraphs:
    t=p.text.strip()
    if any(t.startswith(k) for k in INLINE):
        if p.runs:
            setfont(p.runs[0],"微软雅黑",True); n2+=1
    elif t in STANDALONE:
        for r in p.runs: setfont(r,"微软雅黑",True)
        n2+=1
for t in d.tables:
    for row in t.rows:
        if row.cells[0].text.strip()=="文档版本":
            row.cells[1].paragraphs[0].runs[0].text="v0.9.30（草稿）"
            for x in row.cells[1].paragraphs[0].runs[1:]: x.text=""
d.save(DST)
print("reverted",n1,"bolded",n2)
