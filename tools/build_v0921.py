# -*- coding: utf-8 -*-
import zipfile, shutil, os, re
from lxml import etree
from docx import Document

SRC=r"B:\Unity\Rouge-GDD-v0.9.20.docx"
DST=r"B:\Unity\Rouge-GDD-v0.9.21.docx"
W="http://schemas.openxmlformats.org/wordprocessingml/2006/main"
W15="http://schemas.microsoft.com/office/word/2012/wordml"

d=Document(SRC)
ps=d.paragraphs

def settext(p, new):
    if not p.runs:
        p.add_run(new); return
    p.runs[0].text=new
    for r in p.runs[1:]: r.text=""

settext(ps[112], "定位：跨局战力层，挂在佣兵个体上。上游是局内战斗：击杀敌人时立即获得经验。下游是局内战斗。等级和技能直接影响角色的初始战斗力，同时影响玩家的初始决策。与 3.3 局内 build 并列，3.3 提供单局的临时战力，本节提供跨局的起始强度。")

settext(ps[113], "设计目的：让玩家对一个具体角色产生投入感。经验、等级、技能都沉淀在这个佣兵身上，玩家会为了保住他而改变打法，练得越久，死亡越疼。同时给出一条不受随机性影响的成长线：即使这一局什么都没搜到，击杀换来的经验也实实在在地留了下来，玩家每一局都比上一局强一点。技能树则让同一个角色可以被玩成不同的样子。")

settext(ps[118], "经验累积到阈值即升级，升级提升该佣兵的基础数值，并给予技能点；等级上限由技能树决定。")
settext(ps[119], "每次升级获得技能点，技能点用于解锁该角色的技能树；解锁不可撤回。")
settext(ps[120], "疯狂死亡与篡夺死亡不会清零该佣兵的养成进度。")
settext(ps[124], "佣兵处于疯狂死亡或篡夺死亡状态时不能出战，但等级与技能保留。")
settext(ps[127], "技能树完全解锁后即为满级，无法再提高等级。")
settext(ps[128], "落地相关内容：经验曲线、每级提升的数值幅度、每级获得的技能点数量、技能树的节点数与解锁成本。")

# 版本
for t in d.tables:
    for r in t.rows:
        if r.cells[0].text.strip()=="文档版本":
            settext(r.cells[1].paragraphs[0], "v0.9.21（草稿）")
vt=None
for t in d.tables:
    if t.rows and t.rows[0].cells[0].text.strip()=="版本":
        vt=t
if vt is not None:
    from docx.shared import Pt
    newrow = vt.add_row()
    vals=["v0.9.21","2026-11-01","3.4 佣兵养成按 6 条批注修订：技能点制、满级定义、措辞去口语化、设计目的补角色养成",""]
    for i,v in enumerate(vals):
        if i < len(newrow.cells):
            newrow.cells[i].paragraphs[0].add_run(v)

tmp=DST+".tmp"
d.save(tmp)

# 清除批注 0-5
with zipfile.ZipFile(tmp) as z:
    names=z.namelist()
    data={n:z.read(n) for n in names}

DROP={"0","1","2","3","4","5"}
root=etree.fromstring(data["word/comments.xml"])
paras=set()
for c in list(root):
    cid=c.get("{%s}id"%W)
    if cid in DROP:
        for k,v in c.attrib.items():
            if k.endswith("}paraId"): paras.add(v)
        root.remove(c)
data["word/comments.xml"]=etree.tostring(root, xml_declaration=True, encoding="UTF-8", standalone=True)

if "word/commentsExtended.xml" in data and paras:
    r2=etree.fromstring(data["word/commentsExtended.xml"])
    for e in list(r2):
        pid=e.get("{%s}paraId"%W15)
        if pid in paras: r2.remove(e)
    data["word/commentsExtended.xml"]=etree.tostring(r2, xml_declaration=True, encoding="UTF-8", standalone=True)

doc=etree.fromstring(data["word/document.xml"])
removed=0
for tag in ("commentRangeStart","commentRangeEnd"):
    for e in doc.findall(".//{%s}%s"%(W,tag)):
        if e.get("{%s}id"%W) in DROP:
            e.getparent().remove(e); removed+=1
for ref in doc.findall(".//{%s}commentReference"%W):
    if ref.get("{%s}id"%W) in DROP:
        run=ref.getparent()
        run.getparent().remove(run); removed+=1
data["word/document.xml"]=etree.tostring(doc, xml_declaration=True, encoding="UTF-8", standalone=True)

with zipfile.ZipFile(DST,"w",zipfile.ZIP_DEFLATED) as z:
    for n in names:
        z.writestr(n, data[n])
os.remove(tmp)
print("saved", DST, "removed_nodes", removed)
