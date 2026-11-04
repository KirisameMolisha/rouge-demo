# -*- coding: utf-8 -*-
import zipfile, shutil, re, os
from docx import Document
from lxml import etree
W="http://schemas.openxmlformats.org/wordprocessingml/2006/main"
NS={"w":W}
SRC=r"B:\Unity\Rouge-GDD-v0.9.22.docx"
DST=r"B:\Unity\Rouge-GDD-v0.9.23.docx"
d=Document(SRC); ps=d.paragraphs
def settext(p,new):
    if not p.runs: p.add_run(new); return
    p.runs[0].text=new
    for r in p.runs[1:]: r.text=""
n=0
for p in ps:
    t=p.text.strip()
    if t.startswith("经验累积到阈值即升级"):
        settext(p,"经验累积到阈值即升级，升级提升该佣兵的基础数值，并给予技能点；等级上限与技能树所需技能点对应，满级时技能树刚好全部解锁。"); n+=1
    elif t.startswith("佣兵真死亡后，其已解锁技能不继承给新佣兵"):
        p._p.getparent().remove(p._p); n+=1
for t in d.tables:
    for r in t.rows:
        if r.cells[0].text.strip()=="文档版本":
            settext(r.cells[1].paragraphs[0], "v0.9.23（草稿）")
for t in d.tables:
    if t.rows and t.rows[0].cells[0].text.strip()=="版本":
        row=t.add_row()
        for i,v in enumerate(["v0.9.23","2026-11-04","3.4 等级上限改为与技能树对应；删除过于明显的边界情况",""]):
            if i<len(row.cells): row.cells[i].paragraphs[0].add_run(v)
d.save(DST)
print("edited", n)

# 移除已解决的批注 0/1/2，保留 3-8
tmp=DST+".tmp"
zin=zipfile.ZipFile(DST); zout=zipfile.ZipFile(tmp,"w",zipfile.ZIP_DEFLATED)
KILL={"0","1","2"}
for item in zin.infolist():
    data=zin.read(item.filename)
    if item.filename=="word/document.xml":
        root=etree.fromstring(data)
        for tag in ("commentRangeStart","commentRangeEnd"):
            for e in root.iter("{%s}%s"%(W,tag)):
                if e.get("{%s}id"%W) in KILL: e.getparent().remove(e)
        for e in list(root.iter("{%s}commentReference"%W)):
            if e.get("{%s}id"%W) in KILL:
                r=e.getparent()
                (r.getparent() if r is not None else None).remove(r) if r is not None else None
        data=etree.tostring(root, xml_declaration=True, encoding="UTF-8", standalone=True)
    elif item.filename=="word/comments.xml":
        root=etree.fromstring(data)
        for c in list(root.findall("w:comment",NS)):
            if c.get("{%s}id"%W) in KILL: root.remove(c)
        data=etree.tostring(root, xml_declaration=True, encoding="UTF-8", standalone=True)
    zout.writestr(item, data)
zin.close(); zout.close()
shutil.move(tmp, DST)
z=zipfile.ZipFile(DST)
com=etree.fromstring(z.read("word/comments.xml"))
print("left ids", [c.get("{%s}id"%W) for c in com.findall("w:comment",NS)])
