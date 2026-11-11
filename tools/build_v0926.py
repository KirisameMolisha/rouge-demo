# -*- coding: utf-8 -*-
import copy
from docx import Document
from docx.text.paragraph import Paragraph
from docx.oxml.ns import qn
SRC=r"B:\Unity\Rouge-GDD-v0.9.25.docx"
DST=r"B:\Unity\Rouge-GDD-v0.9.26.docx"
d=Document(SRC); ps=d.paragraphs
def settext(p,new):
    if not p.runs: p.add_run(new); return
    p.runs[0].text=new
    for r in p.runs[1:]: r.text=""

# 1) 规则 2 去掉上限句
for p in ps:
    if p.text.strip().startswith("经验累积到阈值即升级"):
        settext(p,"经验累积到阈值即升级，每级都会提升该佣兵的基础数值，并给予一点技能点。")
        break

# 2) 边界情况插入「等级上限」，放在溢出经验之前
anchor=None
for p in ps:
    if p.text.strip().startswith("满级后继续获得的经验"):
        anchor=p; break
if anchor is not None:
    np=copy.deepcopy(anchor._p); anchor._p.addprevious(np)
    settext(Paragraph(np, anchor._parent),
      "等级有固定上限，与是否使用技能点无关：累计获得的技能点总数刚好等于解锁全部技能树所需的总点数，攒着技能点不花也不能突破上限。")

# 3) 提取版本表
vt=None
for t in d.tables:
    if t.rows and t.rows[0].cells[0].text.strip()=="版本":
        vt=t; break
rows=[]
if vt is not None:
    for r in vt.rows[1:]:
        cells=[c.text.strip() for c in r.cells]
        rows.append(cells[:3])

# 4) 删除附录 B 整节（H1 到「提交前自查清单」之前）
body=d.element.body
els=list(body)
start=None
for i,el in enumerate(els):
    if el.tag.endswith("}p"):
        txt="".join(t.text or "" for t in el.iter(qn("w:t")))
        if txt.strip().startswith("11. 附录 B") or txt.strip().startswith("附录 B：版本记录"):
            start=i; break
end=None
if start is not None:
    for j in range(start+1, len(els)):
        el=els[j]
        if el.tag.endswith("}p"):
            txt="".join(t.text or "" for t in el.iter(qn("w:t")))
            if txt.strip().startswith("提交前自查清单"):
                end=j; break
if start is not None and end is not None:
    for el in els[start:end]:
        body.remove(el)
    print("removed appendix B:", end-start, "elements")

# 5) 删除目录里的附录 B 行
for p in list(d.paragraphs):
    if "附录 B" in p.text:
        p._p.getparent().remove(p._p)
        print("removed TOC line")

# 6) 封面版本
for t in d.tables:
    for r in t.rows:
        if r.cells[0].text.strip()=="文档版本":
            settext(r.cells[1].paragraphs[0], "v0.9.26（草稿）")
d.save(DST)
print("saved")

# 7) 外部版本记录
head="| 版本 | 日期 | 改动 |\n|---|---|---|\n"
lines=[ "| %s | %s | %s |" % (c[0], c[1], (c[2] if len(c)>2 else "").replace("|","/")) for c in rows]
txt=("# 《Rouge》GDD 版本记录\n\n"
     "本文件独立于 GDD 正文维护。GDD 正文不再包含附录 B。\n\n"
     + head + "\n".join(lines) + "\n")
open(r"B:\Unity\Rouge-版本记录.md","w",encoding="utf-8").write(txt)
print("rows:", len(rows))
