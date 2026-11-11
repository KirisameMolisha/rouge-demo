# -*- coding: utf-8 -*-
import copy, zipfile, shutil
from docx import Document
from docx.text.paragraph import Paragraph
from docx.oxml.ns import qn
from docx.oxml import OxmlElement
W="http://schemas.openxmlformats.org/wordprocessingml/2006/main"
NS={"w":W}
SRC=r"B:\Unity\Rouge-GDD-v0.9.26.docx"
DST=r"B:\Unity\Rouge-GDD-v0.9.27.docx"
d=Document(SRC); ps=d.paragraphs
def settext(p,new):
    if not p.runs: p.add_run(new); return
    p.runs[0].text=new
    for r in p.runs[1:]: r.text=""

NEW={
"定位：局内战力层":"定位：肉鸽 build 系统，是养成系统的局内部分。生命周期为本局局内，撤离或死亡后清空。产出端依赖搜刮与特殊事件，消耗端是战斗。它与 3.4 佣兵养成并列，后者是养成系统的跨局部分，生命周期直到佣兵真实死亡为止。",
"作用：玩家通过控制佣兵":"作用：玩家通过控制佣兵参与战斗获取经验、提升等级并选择技能，在局外积累佣兵的跨局战力，实现跨局的属性成长，从而改变后续下潜的起始强度与策略选择。",
"定位：挂载在佣兵个体上":"定位：佣兵养成是一个跨局的养成模块，是养成系统的一部分，生命周期直到佣兵真实死亡为止。上游是通过局内战斗获取经验升级：击杀敌人时立即获得经验，通过获取经验提高等级。下游是对局内战斗造成的影响：等级和技能直接影响角色的起始数值与可用技能，同时影响玩家的初始决策。在养成系统中与局内肉鸽 build 并列，肉鸽 build 系统提供单局的临时战力，佣兵养成提供跨局的起始强度。",
}
done=[]
for p in ps:
    t=p.text.strip()
    for k,v in NEW.items():
        if t.startswith(k):
            settext(p,v); done.append(k); break

# 边界情况 -> 部分边界情况（全文）
n=0
for p in ps:
    if p.text.strip()=="边界情况":
        settext(p,"部分边界情况"); n+=1
done.append(f"部分边界情况 x{n}")

# 第 3 章正文改宋体、去粗体
def song(run):
    run.font.name="宋体"
    rPr=run._element.get_or_add_rPr()
    rf=rPr.find(qn("w:rFonts"))
    if rf is None:
        rf=OxmlElement("w:rFonts"); rPr.insert(0,rf)
    rf.set(qn("w:ascii"),"宋体"); rf.set(qn("w:hAnsi"),"宋体"); rf.set(qn("w:eastAsia"),"宋体")
    run.font.bold=False

start=end=None
for i,p in enumerate(ps):
    t=p.text.strip()
    if t.startswith("3. 核心机制规格") and p.style.name.startswith("Heading"): start=i
    if start is not None and i>start and t.startswith("4. 据点与经营") and p.style.name.startswith("Heading"):
        end=i; break
cnt=0
if start is not None and end is not None:
    for p in ps[start:end]:
        if p.style.name.startswith("Heading"): continue
        for r in p.runs:
            song(r); cnt+=1
done.append(f"宋体run x{cnt} (range {start}-{end})")

for t in d.tables:
    for r in t.rows:
        if r.cells[0].text.strip()=="文档版本":
            settext(r.cells[1].paragraphs[0], "v0.9.27（草稿）")
d.save(DST)
print("applied:", done)

KILL={"0","1","2","3","4"}
tmp=DST+".tmp"
zin=zipfile.ZipFile(DST); zout=zipfile.ZipFile(tmp,"w",zipfile.ZIP_DEFLATED)
for item in zin.infolist():
    data=zin.read(item.filename)
    if item.filename=="word/document.xml":
        root=etree.fromstring(data) if False else None
        from lxml import etree
        root=etree.fromstring(data)
        for tag in ("commentRangeStart","commentRangeEnd"):
            for e in list(root.iter("{%s}%s"%(W,tag))):
                if e.get("{%s}id"%W) in KILL: e.getparent().remove(e)
        for e in list(root.iter("{%s}commentReference"%W)):
            if e.get("{%s}id"%W) in KILL:
                r=e.getparent()
                if r is not None and r.getparent() is not None: r.getparent().remove(r)
        from lxml import etree as ET
        data=ET.tostring(root, xml_declaration=True, encoding="UTF-8", standalone=True)
    elif item.filename=="word/comments.xml":
        from lxml import etree
        root=etree.fromstring(data)
        for c in list(root.findall("w:comment",NS)):
            if c.get("{%s}id"%W) in KILL: root.remove(c)
        data=etree.tostring(root, xml_declaration=True, encoding="UTF-8", standalone=True)
    zout.writestr(item, data)
zin.close(); zout.close(); shutil.move(tmp,DST)
from lxml import etree
z=zipfile.ZipFile(DST)
com=etree.fromstring(z.read("word/comments.xml"))
print("left ids", [c.get("{%s}id"%W) for c in com.findall("w:comment",NS)])
