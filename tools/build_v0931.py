# -*- coding: utf-8 -*-
import zipfile, shutil, re, os
from docx import Document
from docx.oxml.ns import qn
SRC=r"B:\Unity\Rouge-GDD-v0.9.30.docx"
DST=r"B:\Unity\Rouge-GDD-v0.9.31.docx"
d=Document(SRC)

def set2(p, label, body):
    rs=p.runs
    rs[0].text=label
    if len(rs)>1:
        rs[1].text=body
        for r in rs[2:]: r.text=""
    else:
        p.add_run(body)

NEW_ZY=("玩家通过控制佣兵参与战斗获取经验、提升等级并选择技能，积累佣兵的跨局战力，实现跨局的属性成长。"
        "玩家可以通过成长后的数值，改变后续下潜的起始强度与策略选择。")
NEW_DW=("佣兵养成是一个跨局的养成模块，是养成系统的一部分，生命周期直到佣兵真实死亡为止。"
        "上游是局内战斗获取的经验，下游是局内战斗的起始数值与可用技能；"
        "在养成系统中与局内肉鸽 build 并列，后者提供单局临时战力。")
NEW_BJ=("负责经验、等级、技能解锁与佣兵个体上的跨局保留；不负责经验产出（敌人配置与击杀判定）、"
        "技能的设计与数值配置及动画表现、腐化与理智的累积（3.5/3.6）、"
        "真死亡的判定与损失结算（3.8）、佣兵的招募与属性生成（4.1）。")
cnt={"zy":0,"dw":0,"bj":0,"mx":0}
for p in d.paragraphs:
    t=p.text.strip()
    if t.startswith("作用：") and "控制佣兵参与战斗" in t:
        set2(p,"作用：",NEW_ZY); cnt["zy"]+=1
    elif t.startswith("定位：") and "佣兵养成是一个跨局" in t:
        set2(p,"定位：",NEW_DW); cnt["dw"]+=1
    elif t.startswith("负责经验、等级、技能解锁"):
        set2(p,"",NEW_BJ); cnt["bj"]+=1
    elif t.startswith("满级后继续获得的经验"):
        set2(p,"","满级后击杀敌人不再获得经验。"); cnt["mx"]+=1
for tb in d.tables:
    for row in tb.rows:
        if row.cells[0].text.strip()=="文档版本":
            row.cells[1].paragraphs[0].runs[0].text="v0.9.31（草稿）"
            for x in row.cells[1].paragraphs[0].runs[1:]: x.text=""
d.save(DST)
print(cnt)

# 清除批注 0、1
KEEP={"2","3","4","5","6","7"}
zin=zipfile.ZipFile(DST)
items={n:zin.read(n) for n in zin.namelist()}
zin.close()
doc=items["word/document.xml"].decode("utf-8")
for cid in ("0","1"):
    doc=re.sub(r'<w:commentRangeStart w:id="%s"/>'%cid,"",doc)
    doc=re.sub(r'<w:commentRangeEnd w:id="%s"/>'%cid,"",doc)
    doc=re.sub(r'<w:r>(?:(?!</w:r>).)*?<w:commentReference w:id="%s"/>(?:(?!</w:r>).)*?</w:r>'%cid,"",doc,flags=re.S)
items["word/document.xml"]=doc.encode("utf-8")
if "word/comments.xml" in items:
    c=items["word/comments.xml"].decode("utf-8")
    for cid in ("0","1"):
        c=re.sub(r'<w:comment [^>]*w:id="%s".*?</w:comment>'%cid,"",c,flags=re.S)
    items["word/comments.xml"]=c.encode("utf-8")
with zipfile.ZipFile(DST,"w",zipfile.ZIP_DEFLATED) as z:
    for n,b in items.items(): z.writestr(n,b)
print("comments cleared")
