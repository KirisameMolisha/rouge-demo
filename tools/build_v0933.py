# -*- coding: utf-8 -*-
import zipfile, re
from docx import Document
from docx.shared import Pt
SRC=r"B:\Unity\Rouge-GDD-v0.9.32.docx"
DST=r"B:\Unity\Rouge-GDD-v0.9.33.docx"
d=Document(SRC)
def set2(p,label,body):
    rs=p.runs
    rs[0].text=label
    if len(rs)>1:
        rs[1].text=body
        for r in rs[2:]: r.text=""
    else: p.add_run(body)
ZY=("腐化是佣兵被污染侵蚀的程度，是提升战力的重要来源之一。"
    "玩家通过接受腐化赐福、使用腐化技能、拾取污染物品、击杀污染敌人来积累腐化。"
    "腐化越高，腐化类技能与腐化赐福越强；腐化值累积到一定比例时，解锁新的腐化技能。")
DW=("腐化是死亡压力支柱在机制上的具体落地，用于平衡玩家提升战力与养成投入的行为。"
    "它没有上游系统，只有数值的产出与消费：产出见系统规则第 1 条；"
    "消费端是腐化类 build 的强度，以及 3.8 死亡机制的篡夺结算。"
    "腐化不负责腐化赐福与腐化技能的产出规则（归 3.3）。")
c={"zy":0,"dw":0,"del":0,"font":0}
ps=d.paragraphs
i35=[k for k,p in enumerate(ps) if p.text.strip().startswith("3.5")][0]
i36=[k for k,p in enumerate(ps) if p.text.strip().startswith("3.6")][0]
for k,p in enumerate(ps):
    t=p.text.strip()
    if t.startswith("作用：") and "腐化是佣兵被污染侵蚀" in t:
        set2(p,"作用：",ZY); c["zy"]+=1
    elif t.startswith("定位：") and "腐化类 build 的代价轴" in t:
        set2(p,"定位：",DW); c["dw"]+=1
    elif t.startswith("失败状态：") and i35<k<i36:
        p._element.getparent().remove(p._element); c["del"]+=1
for p in d.paragraphs:
    for r in p.runs:
        if r.font.size and abs(r.font.size.pt-11.0)<0.01:
            r.font.size=Pt(10.5); c["font"]+=1
for tb in d.tables:
    for row in tb.rows:
        if row.cells[0].text.strip()=="文档版本":
            row.cells[1].paragraphs[0].runs[0].text="v0.9.33（草稿）"
            for x in row.cells[1].paragraphs[0].runs[1:]: x.text=""
d.save(DST)
print(c)
zin=zipfile.ZipFile(DST); items={n:zin.read(n) for n in zin.namelist()}; zin.close()
doc=items["word/document.xml"].decode("utf-8")
doc=re.sub(r'<w:commentRangeStart w:id="\d+"/>',"",doc)
doc=re.sub(r'<w:commentRangeEnd w:id="\d+"/>',"",doc)
doc=re.sub(r'<w:r>(?:(?!</w:r>).)*?<w:commentReference w:id="\d+"/>(?:(?!</w:r>).)*?</w:r>',"",doc,flags=re.S)
items["word/document.xml"]=doc.encode("utf-8")
for n in list(items):
    if "comment" in n.lower(): del items[n]
if "word/_rels/document.xml.rels" in items:
    rl=items["word/_rels/document.xml.rels"].decode("utf-8")
    rl=re.sub(r'<Relationship [^>]*Target="[^"]*comments[^"]*"[^>]*/>',"",rl)
    items["word/_rels/document.xml.rels"]=rl.encode("utf-8")
if "[Content_Types].xml" in items:
    ct=items["[Content_Types].xml"].decode("utf-8")
    ct=re.sub(r'<Override [^>]*PartName="/word/comments[^"]*"[^>]*/>',"",ct)
    items["[Content_Types].xml"]=ct.encode("utf-8")
with zipfile.ZipFile(DST,"w",zipfile.ZIP_DEFLATED) as z:
    for n,b in items.items(): z.writestr(n,b)
print("ok")
