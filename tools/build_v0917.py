# -*- coding: utf-8 -*-
import copy
from docx import Document
from docx.text.paragraph import Paragraph

SRC = r"B:\Unity\Rouge-GDD-v0.9.16.docx"
DST = r"B:\Unity\Rouge-GDD-v0.9.17.docx"
d = Document(SRC)
ps = d.paragraphs
def hi(pref):
    for i,p in enumerate(ps):
        if p.style.name.startswith("Heading") and p.text.strip().startswith(pref): return i
    return -1
a,b = hi("3.3"), hi("3.4")

log=[]
for i in range(a,b):
    t = ps[i].text.strip()
    # Q4 删除追加句
    if t.startswith("设计目的：") and "面对死亡压力" in t:
        p = ps[i]
        new = p.text.replace("同时让玩家在变强的过程中面对死亡压力，做出最优策略。","").rstrip()
        p.runs[0].text = "设计目的："
        p.runs[1].text = new.split("：",1)[1] if "：" in new else new
        for r in p.runs[2:]: r.text=""
        log.append("设计目的 已删追加句")
    # Q5 灵视→理智
    if "灵视" in t:
        for r in ps[i].runs:
            if "灵视" in r.text:
                r.text = r.text.replace("灵视","理智")
        log.append("灵视→理智: "+t[:20])

# 重新取段
ps = d.paragraphs
a,b = hi("3.3"), hi("3.4")

# Q3 插入 build 等级/融合规则
ins_idx = -1
for i in range(a,b):
    if ps[i].text.strip().startswith("道具类 build 在拾取时立即生效"):
        ins_idx = i
if ins_idx > 0:
    newp = copy.deepcopy(ps[ins_idx]._p)
    ps[ins_idx]._p.addnext(newp)
    par = Paragraph(newp, ps[ins_idx]._parent)
    txt = "道具类 build 有等级。拾取与背包中已有的同名同等级 build 时，两者自动融合，升为高一级的同类 build，占用一个格位。"
    if par.runs:
        par.runs[0].text = txt
        for r in par.runs[1:]: r.text = ""
    log.append("插入 build 等级规则")

# Q3 边界情况补满级
ps = d.paragraphs
a,b = hi("3.3"), hi("3.4")
last_edge = -1
for i in range(a,b):
    if ps[i].style.name == "List Bullet" and i > 0 and ps[i-1].text.strip()=="边界情况" or (ps[i].style.name=="List Bullet" and i-1>a and any(ps[k].text.strip()=="边界情况" for k in range(a,i))):
        last_edge = i
if last_edge > 0:
    newp = copy.deepcopy(ps[last_edge]._p)
    ps[last_edge]._p.addnext(newp)
    par = Paragraph(newp, ps[last_edge]._parent)
    txt = "同名同等级 build 已达最高等级：不再融合，各自独立生效。"
    if par.runs:
        par.runs[0].text = txt
        for r in par.runs[1:]: r.text = ""
    log.append("插入满级边界")

# 落地相关内容
ps = d.paragraphs
a,b = hi("3.3"), hi("3.4")
for i in range(a,b):
    if ps[i].text.strip().startswith("落地相关内容"):
        p=ps[i]
        p.runs[0].text = "落地相关内容：build 池规模、build 等级上限与各等级的效果曲线、赐福出现频率与权重、腐化技能的代价、特殊事件的出现频率与产出权重。"
        for r in p.runs[1:]: r.text=""
        log.append("落地已更新")
        break

for t in d.tables:
    for row in t.rows:
        if row.cells[0].text.strip() == "文档版本":
            pr = row.cells[1].paragraphs[0]
            pr.runs[0].text = "v0.9.17（草稿）"
            for r in pr.runs[1:]: r.text=""
    if len(t.columns)==4 and t.rows[0].cells[0].text.strip()=="版本":
        new_tr = copy.deepcopy(t.rows[-1]._tr); t.rows[-1]._tr.addnext(new_tr)
        cells = t.rows[-1].cells
        vals=["v0.9.17","2026-11-01",
              "3.3 引入 build 等级与同名融合升级；删除设计目的末尾追加句；灵视改为理智",
              "按用户批复修订"]
        for i,v in enumerate(vals):
            for extra in cells[i].paragraphs[1:]:
                extra._p.getparent().remove(extra._p)
            pr=cells[i].paragraphs[0]; pr.runs[0].text=v
            for r in pr.runs[1:]: r.text=""
d.save(DST)
print("\n".join(log))
