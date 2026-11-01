# -*- coding: utf-8 -*-
import copy, zipfile, shutil
from docx import Document
from docx.text.paragraph import Paragraph
import lxml.etree as etree

SRC = r"B:\Unity\Rouge-GDD-v0.9.15.docx"
DST = r"B:\Unity\Rouge-GDD-v0.9.16.docx"
d = Document(SRC)
ps = d.paragraphs

def head_idx(prefix):
    for i,p in enumerate(ps):
        if p.style.name.startswith("Heading") and p.text.strip().startswith(prefix):
            return i
    return -1
s33 = head_idx("3.3"); s34 = head_idx("3.4")
print("range", s33, s34)

def label_in(a,b,prefix):
    for i in range(a,b):
        if ps[i].text.strip().startswith(prefix):
            return i
    return -1

i_zy = label_in(s33,s34,"作用：")
i_dw = label_in(s33,s34,"定位：")
i_md = label_in(s33,s34,"设计目的：")
print("labels", i_zy, i_dw, i_md)

def set_label_body(p, label, body):
    rs = p.runs
    if len(rs) >= 2:
        rs[0].text = label; rs[1].text = body
        for r in rs[2:]: r.text = ""
    else:
        for r in list(rs):
            r._element.getparent().remove(r._element)
        r1 = p.add_run(label); r1.bold = True
        p.add_run(body)

set_label_body(ps[i_zy], "作用：",
 "玩家在本局内从容器、赐福、腐化技能、特殊事件获得构筑组件，通过接受/拒绝、拾取/丢弃、替换/保留，改变本局的战斗方式与战力上限。")
set_label_body(ps[i_dw], "定位：",
 "局内战力层，生命周期为本局局内，撤离或死亡后清空。产出端依赖搜刮与特殊事件，消耗端是战斗。它与 3.4 永久成长并列，后者的生命周期直到佣兵真实死亡为止。")
set_label_body(ps[i_md], "设计目的：",
 "通过随机性的肉鸽 build 为玩家提供战力提升，为成长渴望的设计支柱在局内提供一个落点。通过和战利品道具竞争格子的规则，引导玩家对未来收益和当下战斗能力做出取舍。通过提供多种 build 内容供玩家进行不同的 build 组合，获取不重复的随机性游戏乐趣与战斗快感。同时让玩家在变强的过程中面对死亡压力，做出最优策略。")

newp = copy.deepcopy(ps[i_md]._p)
ps[i_md]._p.addnext(newp)
par = Paragraph(newp, ps[i_md]._parent)
set_label_body(par, "系统边界：",
 "负责 build 来源的生效、失效、叠加、占格接口与局内生命周期；不负责掉落表与容器产出（3.1/地图）、背包容量与堆叠（3.2）、腐化值累积与强度倍率/篡夺（3.5）、灵视数值与可见性（3.6）、撤离结算（3.7）、死亡损失范围（3.8）、经济定价与仓库用途（4/6）。")

for t in d.tables:
    for row in t.rows:
        if row.cells[0].text.strip() == "文档版本":
            pr = row.cells[1].paragraphs[0]
            pr.runs[0].text = "v0.9.16（草稿）"
            for r in pr.runs[1:]: r.text = ""
    if len(t.columns) == 4 and t.rows[0].cells[0].text.strip() == "版本":
        new_tr = copy.deepcopy(t.rows[-1]._tr)
        t.rows[-1]._tr.addnext(new_tr)
        cells = t.rows[-1].cells
        vals = ["v0.9.16", "2026-11-01",
                "3.3 按批注重写作用与设计目的，新增系统边界；定位补入特殊事件",
                "设计目的不够，且与 3.1/3.2 的写法不统一"]
        for i, v in enumerate(vals):
            for extra in cells[i].paragraphs[1:]:
                extra._p.getparent().remove(extra._p)
            pr = cells[i].paragraphs[0]
            pr.runs[0].text = v
            for r in pr.runs[1:]: r.text = ""
d.save(DST)

DROP = {"0","1","2","3","4"}
W='{http://schemas.openxmlformats.org/wordprocessingml/2006/main}'
tmp = DST + ".tmp"
zin = zipfile.ZipFile(DST); zout = zipfile.ZipFile(tmp,"w",zipfile.ZIP_DEFLATED)
for item in zin.infolist():
    data = zin.read(item.filename)
    if item.filename == "word/document.xml":
        root = etree.fromstring(data)
        for tag in ("commentRangeStart","commentRangeEnd"):
            for el in list(root.iter(W+tag)):
                if el.get(W+"id") in DROP: el.getparent().remove(el)
        for ref in list(root.iter(W+"commentReference")):
            if ref.get(W+"id") in DROP:
                run = ref.getparent(); run.getparent().remove(run)
        data = etree.tostring(root, xml_declaration=True, encoding="UTF-8", standalone=True)
    elif item.filename == "word/comments.xml":
        root = etree.fromstring(data)
        for c in list(root.findall(W+"comment")):
            if c.get(W+"id") in DROP: root.remove(c)
        data = etree.tostring(root, xml_declaration=True, encoding="UTF-8", standalone=True)
    elif item.filename == "word/commentsExtended.xml":
        root = etree.fromstring(data)
        for c in list(root):
            if c.get(W+"id") in DROP: root.remove(c)
        data = etree.tostring(root, xml_declaration=True, encoding="UTF-8", standalone=True)
    zout.writestr(item, data)
zout.close(); zin.close()
shutil.move(tmp, DST)
print("saved")
