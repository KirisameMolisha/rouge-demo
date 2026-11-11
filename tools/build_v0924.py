# -*- coding: utf-8 -*-
import copy, zipfile, shutil
from docx import Document
from lxml import etree
W="http://schemas.openxmlformats.org/wordprocessingml/2006/main"
NS={"w":W}
SRC=r"B:\Unity\Rouge-GDD-v0.9.23.docx"
DST=r"B:\Unity\Rouge-GDD-v0.9.24.docx"
d=Document(SRC); ps=d.paragraphs
def settext(p,new):
    if not p.runs: p.add_run(new); return
    p.runs[0].text=new
    for r in p.runs[1:]: r.text=""

NEW={
"定位：跨局战力层":"定位：挂在佣兵个体上的跨局数值养成。上游是局内战斗：击杀敌人时立即获得经验。下游同样是局内战斗：等级和技能直接影响角色的初始战斗力，同时影响玩家的初始决策。与 3.3 局内肉鸽 build 并列，3.3 提供单局的临时战力，本节提供跨局的起始强度。",
"设计目的：建立跨局投入":"设计目的：建立跨局养成，让数值成长改变玩家的策略边界、扩大玩家可行动的范围。通过引导玩家在养成上投入资源，使玩家对佣兵死亡产生可感知的沉没成本；原本无法通过的区域与无法击败的敌人变为可行选项，玩家因此获得新的深入与回撤判断依据。",
"经验累积到阈值即升级":"经验累积到阈值即升级，每级都会提升该佣兵的基础数值，并给予一点技能点；等级上限由技能树决定，技能树全部解锁即为满级。",
"作用：腐化是佣兵":"作用：腐化是佣兵被污染侵蚀的程度，是腐化类技能与腐化赐福强度的重要来源。玩家通过接受腐化赐福、使用腐化技能、拾取污染物品、击杀污染敌人来积累腐化；腐化积累到一定阈值后可以解锁腐化技能；腐化越高，腐化类技能与腐化赐福越强。",
"定位：局内 build 的代价轴":"定位：腐化类 build 的代价轴。上游是 3.3 局内肉鸽 build——腐化赐福与腐化技能都从那里来；下游是 3.8 死亡机制——腐化满触发篡夺。本机制不负责赐福与技能的产出规则（归 3.3），也不负责篡夺的结算（归 3.8）。",
"设计目的：让变强有代价":"设计目的：让变强有代价，并让玩家在变强的同时面对死亡压力，做出最优策略。玩家每提升一分战力，就离篡夺近一步；腐化越高，可用的手段越强，可承受的余地越小，玩家因此必须在某个点上停下来。",
}
done=[]
for p in ps:
    t=p.text.strip()
    for k,v in NEW.items():
        if t.startswith(k):
            settext(p,v); done.append(k); break
# 删除重复的满级边界情况
for p in list(ps):
    if p.text.strip().startswith("技能树完全解锁后即为满级"):
        p._p.getparent().remove(p._p); done.append("DEL:满级边界")
# 在「同时持有多个佣兵时，经验互不转移。」后插入溢出经验边界
tgt=None
for p in ps:
    if p.text.strip().startswith("同时持有多个佣兵时"):
        tgt=p; break
if tgt is not None:
    newp=copy.deepcopy(tgt._p)
    tgt._p.addnext(newp)
    from docx.text.paragraph import Paragraph
    np=Paragraph(newp, tgt._parent)
    settext(np,"满级后继续获得的经验会保存下来，不会丢弃。")
    done.append("INS:溢出经验")
for t in d.tables:
    for r in t.rows:
        if r.cells[0].text.strip()=="文档版本":
            settext(r.cells[1].paragraphs[0], "v0.9.24（草稿）")
for t in d.tables:
    if t.rows and t.rows[0].cells[0].text.strip()=="版本":
        row=t.add_row()
        for i,v in enumerate(["v0.9.24","2026-11-12","3.4/3.5 按 14 条批注修订；3.4 补溢出经验边界",""]):
            if i<len(row.cells): row.cells[i].paragraphs[0].add_run(v)
d.save(DST)
print("applied:", done)

# 清除全部批注
tmp=DST+".tmp"
zin=zipfile.ZipFile(DST); zout=zipfile.ZipFile(tmp,"w",zipfile.ZIP_DEFLATED)
for item in zin.infolist():
    if "comments" in item.filename.lower() or "people" in item.filename.lower():
        continue
    data=zin.read(item.filename)
    if item.filename=="word/document.xml":
        root=etree.fromstring(data)
        for tag in ("commentRangeStart","commentRangeEnd"):
            for e in list(root.iter("{%s}%s"%(W,tag))): e.getparent().remove(e)
        for e in list(root.iter("{%s}commentReference"%W)):
            r=e.getparent()
            if r is not None and r.getparent() is not None: r.getparent().remove(r)
        data=etree.tostring(root, xml_declaration=True, encoding="UTF-8", standalone=True)
    elif item.filename=="word/_rels/document.xml.rels":
        root=etree.fromstring(data)
        for rel in list(root):
            if "comments" in (rel.get("Target") or "").lower() or "people" in (rel.get("Target") or "").lower():
                root.remove(rel)
        data=etree.tostring(root, xml_declaration=True, encoding="UTF-8", standalone=True)
    elif item.filename=="[Content_Types].xml":
        root=etree.fromstring(data)
        for o in list(root):
            if "comments" in (o.get("PartName") or "").lower() or "people" in (o.get("PartName") or "").lower():
                root.remove(o)
        data=etree.tostring(root, xml_declaration=True, encoding="UTF-8", standalone=True)
    zout.writestr(item, data)
zin.close(); zout.close(); shutil.move(tmp,DST)
z=zipfile.ZipFile(DST)
print("parts left:", [n for n in z.namelist() if "comment" in n.lower() or "people" in n.lower()])
