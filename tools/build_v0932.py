# -*- coding: utf-8 -*-
import zipfile, re
from docx import Document
SRC=r"B:\Unity\Rouge-GDD-v0.9.31.docx"
DST=r"B:\Unity\Rouge-GDD-v0.9.32.docx"
d=Document(SRC)
def set2(p,label,body):
    rs=p.runs
    rs[0].text=label
    if len(rs)>1:
        rs[1].text=body
        for r in rs[2:]: r.text=""
    else: p.add_run(body)
ZY=("腐化是佣兵被污染侵蚀的程度，是提升战力的重要来源之一；真正决定战力上限的是局内肉鸽 build 与局外成长。"
    "玩家通过接受腐化赐福、使用腐化技能、拾取污染物品、击杀污染敌人来积累腐化。"
    "腐化越高，腐化类技能与腐化赐福越强；腐化值累积到一定比例时，解锁新的腐化技能。")
DW=("腐化类 build 的代价轴。上游是 3.3 局内肉鸽 build——腐化赐福与腐化技能都从那里来；"
    "下游是 3.8 死亡机制——腐化满触发篡夺。"
    "腐化不负责赐福与技能的产出规则（归 3.3），也不负责篡夺的结算（归 3.8）。")
MD=("让玩家在变强的同时面对死亡压力，并据此做出最优策略。"
    "腐化把「战力提升」与「离篡夺更近」绑在同一根数值上，使变强不再是单纯的正收益，"
    "而是一个需要判断「还能不能再往前一步」的决策点；积累得越多，越需要在某个点上主动停下来。")
c={"zy":0,"dw":0,"md":0}
for p in d.paragraphs:
    t=p.text.strip()
    if t.startswith("作用：") and "腐化是佣兵被污染侵蚀" in t:
        set2(p,"作用：",ZY); c["zy"]+=1
    elif t.startswith("定位：") and "局内 build 的代价轴" in t:
        set2(p,"定位：",DW); c["dw"]+=1
    elif t.startswith("设计目的：") and "让变强有代价" in t:
        set2(p,"设计目的：",MD); c["md"]+=1
for tb in d.tables:
    for row in tb.rows:
        if row.cells[0].text.strip()=="文档版本":
            row.cells[1].paragraphs[0].runs[0].text="v0.9.32（草稿）"
            for x in row.cells[1].paragraphs[0].runs[1:]: x.text=""
d.save(DST)
print(c)
# 清除批注 2-7
zin=zipfile.ZipFile(DST); items={n:zin.read(n) for n in zin.namelist()}; zin.close()
doc=items["word/document.xml"].decode("utf-8")
for cid in "234567":
    doc=re.sub(r'<w:commentRangeStart w:id="%s"/>'%cid,"",doc)
    doc=re.sub(r'<w:commentRangeEnd w:id="%s"/>'%cid,"",doc)
    doc=re.sub(r'<w:r>(?:(?!</w:r>).)*?<w:commentReference w:id="%s"/>(?:(?!</w:r>).)*?</w:r>'%cid,"",doc,flags=re.S)
items["word/document.xml"]=doc.encode("utf-8")
if "word/comments.xml" in items:
    cc=items["word/comments.xml"].decode("utf-8")
    for cid in "234567":
        cc=re.sub(r'<w:comment [^>]*w:id="%s".*?</w:comment>'%cid,"",cc,flags=re.S)
    items["word/comments.xml"]=cc.encode("utf-8")
with zipfile.ZipFile(DST,"w",zipfile.ZIP_DEFLATED) as z:
    for n,b in items.items(): z.writestr(n,b)
print("cleared 2-7")
