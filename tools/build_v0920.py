# -*- coding: utf-8 -*-
import copy, zipfile, shutil
from docx import Document
import lxml.etree as etree

SRC=r"B:\Unity\Rouge-GDD-v0.9.19.docx"
DST=r"B:\Unity\Rouge-GDD-v0.9.20.docx"
d=Document(SRC)
ps=d.paragraphs
log=[]
# 1) 改名
for p in ps:
    if p.style.name.startswith("Heading") and p.text.strip()=="3.4　永久成长":
        p.runs[0].text="3.4　佣兵养成"
        for r in p.runs[1:]: r.text=""
        log.append("heading renamed")
    elif p.text.strip().startswith("定位：") and "3.4 永久成长并列" in p.text:
        p.runs[0].text="定位："
        p.runs[1].text="局内战力层，生命周期为本局局内，撤离或死亡后清空。产出端依赖搜刮与特殊事件，消耗端是战斗。它与 3.4 佣兵养成并列，后者的生命周期直到佣兵真实死亡为止。"
        for r in p.runs[2:]: r.text=""
        log.append("3.3 交叉引用已改")

ps=d.paragraphs
def hi(pref):
    for i,p in enumerate(ps):
        if p.style.name.startswith("Heading") and p.text.strip().startswith(pref): return i
    return -1
a,b=hi("3.4"),hi("3.5")
def idx(pref):
    for i in range(a,b):
        if ps[i].text.strip().startswith(pref): return i
    return -1
def setlb(p,label,body):
    p.runs[0].text=label
    if len(p.runs)<2: p.add_run("")
    p.runs[1].text=body
    for r in p.runs[2:]: r.text=""
    for j,r in enumerate(p.runs): r.bold=(j==0)

setlb(ps[idx("作用：")],"作用：","玩家通过控制佣兵参与战斗获取经验、提升等级并选择技能，在局外积累佣兵的永久战力，实现跨局的永久属性成长，从而改变后续下潜的起始强度与策略选择。")
setlb(ps[idx("定位：")],"定位：","跨局战力层，挂在佣兵个体上。上游是局内战斗：击杀敌人时立即获得经验。下游也是局内战斗：等级与技能决定该佣兵下一次下潜的起始强度。与 3.3 局内 build 并列，3.3 提供单局的临时战力，本节提供跨局的起始强度。")
for i in range(a,b):
    if ps[i].text.strip().startswith("经验累积到阈值即升级"):
        ps[i].runs[0].text="经验累积到阈值即升级，升级提升该佣兵的基础数值；等级有上限。"
        for r in ps[i].runs[1:]: r.text=""
        log.append("规则2 加等级上限")
        break

for t in d.tables:
    for row in t.rows:
        if row.cells[0].text.strip()=="文档版本":
            pr=row.cells[1].paragraphs[0]; pr.runs[0].text="v0.9.20（草稿）"
            for r in pr.runs[1:]: r.text=""
    if len(t.columns)==4 and t.rows[0].cells[0].text.strip()=="版本":
        new_tr=copy.deepcopy(t.rows[-1]._tr); t.rows[-1]._tr.addnext(new_tr)
        cells=t.rows[-1].cells
        vals=["v0.9.20","2026-11-01","3.4 更名为佣兵养成；作用换为用户原文；定位改为击杀即得经验、下游为局内战斗；规则补等级上限","按 7 条批注修订"]
        for i,v in enumerate(vals):
            for extra in cells[i].paragraphs[1:]: extra._p.getparent().remove(extra._p)
            pr=cells[i].paragraphs[0]; pr.runs[0].text=v
            for r in pr.runs[1:]: r.text=""
d.save(DST)

DROP={str(i) for i in range(0,7)}
W='{http://schemas.openxmlformats.org/wordprocessingml/2006/main}'
tmp=DST+".tmp"
zin=zipfile.ZipFile(DST); zout=zipfile.ZipFile(tmp,"w",zipfile.ZIP_DEFLATED)
for item in zin.infolist():
    data=zin.read(item.filename)
    if item.filename=="word/document.xml":
        root=etree.fromstring(data)
        for tag in ("commentRangeStart","commentRangeEnd"):
            for el in list(root.iter(W+tag)):
                if el.get(W+"id") in DROP: el.getparent().remove(el)
        for ref in list(root.iter(W+"commentReference")):
            if ref.get(W+"id") in DROP:
                run=ref.getparent(); run.getparent().remove(run)
        data=etree.tostring(root,xml_declaration=True,encoding="UTF-8",standalone=True)
    elif item.filename=="word/comments.xml":
        root=etree.fromstring(data)
        for c in list(root.findall(W+"comment")):
            if c.get(W+"id") in DROP: root.remove(c)
        data=etree.tostring(root,xml_declaration=True,encoding="UTF-8",standalone=True)
    elif item.filename=="word/commentsExtended.xml":
        root=etree.fromstring(data)
        for c in list(root):
            if c.get(W+"id") in DROP: root.remove(c)
        data=etree.tostring(root,xml_declaration=True,encoding="UTF-8",standalone=True)
    zout.writestr(item,data)
zout.close(); zin.close(); shutil.move(tmp,DST)
print(" | ".join(log))
