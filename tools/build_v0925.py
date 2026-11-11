# -*- coding: utf-8 -*-
import copy, zipfile, shutil
from docx import Document
from docx.text.paragraph import Paragraph
from lxml import etree
W="http://schemas.openxmlformats.org/wordprocessingml/2006/main"
NS={"w":W}
SRC=r"B:\Unity\_归档\0.9.x\Rouge-GDD-v0.9.23.docx"
DST=r"B:\Unity\Rouge-GDD-v0.9.25.docx"
d=Document(SRC); ps=d.paragraphs
def settext(p,new):
    if not p.runs: p.add_run(new); return
    p.runs[0].text=new
    for r in p.runs[1:]: r.text=""

NEW={
"定位：跨局战力层":"定位：挂在佣兵个体上的跨局数值养成。上游是局内战斗：击杀敌人时立即获得经验，通过获取经验提高等级。下游同样是局内战斗：等级和技能直接影响角色的初始战斗力，同时影响玩家的初始决策。与 3.3 局内肉鸽 build 并列，3.3 提供单局的临时战力，本节提供跨局的起始强度。",
"设计目的：建立跨局投入":"设计目的：建立跨局养成，让数值成长改变玩家的策略边界、扩大玩家可行动的范围。通过引导玩家在养成上投入资源，使玩家对佣兵死亡产生可感知的沉没成本；原本无法通过的区域与无法击败的敌人变为可行选项，玩家因此获得新的深入与回撤判断依据。",
"经验累积到阈值即升级":"经验累积到阈值即升级，每级都会提升该佣兵的基础数值，并给予一点技能点；等级有固定上限，与是否使用技能点无关，累计获得的技能点总数刚好等于解锁全部技能树所需的总点数。",
}
done=[]
for p in ps:
    t=p.text.strip()
    for k,v in NEW.items():
        if t.startswith(k):
            settext(p,v); done.append(k); break
for p in list(ps):
    s=p.text.strip()
    if s.startswith("技能树完全解锁后即为满级") or s.startswith("同时持有多个佣兵时"):
        p._p.getparent().remove(p._p); done.append("DEL:"+s[:12])
tgt=None
for p in ps:
    if p.text.strip().startswith("佣兵处于疯狂死亡或篡夺死亡状态时不能出战"):
        tgt=p; break
if tgt is not None:
    newp=copy.deepcopy(tgt._p); tgt._p.addnext(newp)
    settext(Paragraph(newp, tgt._parent), "满级后继续获得的经验会保存下来，不会丢弃。")
    done.append("INS:溢出经验")
for t in d.tables:
    for r in t.rows:
        if r.cells[0].text.strip()=="文档版本":
            settext(r.cells[1].paragraphs[0], "v0.9.25（草稿）")
for t in d.tables:
    if t.rows and t.rows[0].cells[0].text.strip()=="版本":
        row=t.add_row()
        for i,v in enumerate(["v0.9.25","2026-11-12","3.4 按 8 条批注修订；3.5 未改动",""]):
            if i<len(row.cells): row.cells[i].paragraphs[0].add_run(v)
d.save(DST)
print("applied:", done)

KILL={"0","1","2","3","4","5","6","7"}
tmp=DST+".tmp"
zin=zipfile.ZipFile(DST); zout=zipfile.ZipFile(tmp,"w",zipfile.ZIP_DEFLATED)
for item in zin.infolist():
    data=zin.read(item.filename)
    if item.filename=="word/document.xml":
        root=etree.fromstring(data)
        for tag in ("commentRangeStart","commentRangeEnd"):
            for e in list(root.iter("{%s}%s"%(W,tag))):
                if e.get("{%s}id"%W) in KILL: e.getparent().remove(e)
        for e in list(root.iter("{%s}commentReference"%W)):
            if e.get("{%s}id"%W) in KILL:
                r=e.getparent()
                if r is not None and r.getparent() is not None: r.getparent().remove(r)
        data=etree.tostring(root, xml_declaration=True, encoding="UTF-8", standalone=True)
    elif item.filename=="word/comments.xml":
        root=etree.fromstring(data)
        for c in list(root.findall("w:comment",NS)):
            if c.get("{%s}id"%W) in KILL: root.remove(c)
        data=etree.tostring(root, xml_declaration=True, encoding="UTF-8", standalone=True)
    zout.writestr(item, data)
zin.close(); zout.close(); shutil.move(tmp,DST)
z=zipfile.ZipFile(DST)
com=etree.fromstring(z.read("word/comments.xml"))
print("left ids", [c.get("{%s}id"%W) for c in com.findall("w:comment",NS)])
