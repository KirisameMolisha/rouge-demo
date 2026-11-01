# -*- coding: utf-8 -*-
import copy
from docx import Document
from docx.text.paragraph import Paragraph

SRC=r"B:\Unity\Rouge-GDD-v0.9.18.docx"
DST=r"B:\Unity\Rouge-GDD-v0.9.19.docx"
d=Document(SRC)
ps=d.paragraphs
def hi(p):
    for i,x in enumerate(ps):
        if x.style.name.startswith("Heading") and x.text.strip().startswith(p): return i
    return -1
a,b=hi("3.4"),hi("3.5")
log=[]
def idx(pref):
    for i in range(a,b):
        if ps[i].text.strip().startswith(pref): return i
    return -1

i_zy=idx("作用："); i_dw=idx("定位："); i_md=idx("设计目的：")
def setlb(p,label,body):
    p.runs[0].text=label
    if len(p.runs)<2:
        p.add_run("")
    p.runs[1].text=body
    for r in p.runs[2:]: r.text=""
    for j,r in enumerate(p.runs): r.bold=(j==0)

setlb(ps[i_zy],"作用：","玩家通过让佣兵参与战斗获得经验、升级并选择技能，把这一局的表现转化为下一局的开局强度。")
setlb(ps[i_dw],"定位：","跨局战力层，挂在佣兵个体上。上游是战斗——经验只在战斗结算中产生；下游是据点与下一局的开局强度。它与 3.3 局内 build 并列构成两条成长线：一条管这一局，一条管这个佣兵。")
setlb(ps[i_md],"设计目的：","让死亡有真正的沉没成本。练得越久的佣兵，死了越疼，玩家才会在深处做决定时真的犹豫。")

# 系统边界：两段式
lab=copy.deepcopy(ps[i_md]._p); ps[i_md]._p.addnext(lab)
pl=Paragraph(lab,ps[i_md]._parent); setlb(pl,"系统边界","")
bd=copy.deepcopy(lab); lab.addnext(bd)
pb=Paragraph(bd,ps[i_md]._parent); setlb(pb,"","负责经验、等级、技能解锁与佣兵个体上的跨局保留；不负责经验产出（战斗结算与敌人配置）、技能在战斗中的实际效果（3.3 与战斗）、腐化与理智的累积（3.5/3.6）、真死亡的判定与损失结算（3.8）、佣兵的招募与属性生成（4.1）。")

ps=d.paragraphs
a,b=hi("3.4"),hi("3.5")
def idx2(pref):
    for i in range(a,b):
        if ps[i].text.strip().startswith(pref): return i
    return -1
i_rule=idx2("系统规则"); i_edge=idx2("边界情况")
tmpl=None
for p in ps:
    if p.style.name=="List Bullet" and p.text.strip(): tmpl=copy.deepcopy(p._p); break

rules=[
 "经验只来自战斗，不来自搜刮。",
 "经验累积到阈值即升级，升级提升该佣兵的基础数值。",
 "每次升级，玩家从若干技能中选择一个；选择不可撤回。",
 "疯狂与篡夺不清零，救回后等级与技能保留。",
 "真死亡时经验、等级、技能全部清零，佣兵不可挽回。",
 "不同佣兵各自独立计算，经验不互通；招募新佣兵从零开始。",
]
edges=[
 "佣兵被扣住期间（疯狂或篡夺）不能出战，但等级与技能保留。",
 "同时持有多个佣兵时，经验互不转移。",
 "佣兵真死亡后，其已解锁技能不继承给新佣兵。",
 "可解锁技能已全部解锁后，升级不再提供选择，只提升基础数值。",
]
def repl(i_label,i_stop,texts):
    for k in range(i_stop-1,i_label,-1):
        ps[k]._p.getparent().remove(ps[k]._p)
    anchor=ps[i_label]._p
    for t in texts:
        np_=copy.deepcopy(tmpl); anchor.addnext(np_); anchor=np_
        par=Paragraph(np_,ps[i_label]._parent)
        par.runs[0].text=t
        for r in par.runs[1:]: r.text=""

# 重新取索引（插了段落）
ps=d.paragraphs
a,b=hi("3.4"),hi("3.5")
def idx3(pref):
    for i in range(a,b):
        if ps[i].text.strip().startswith(pref): return i
    return -1
i_rule=idx3("系统规则"); i_edge=idx3("边界情况"); i_fail=idx3("失败状态"); i_land=idx3("落地相关内容")
repl(i_rule,i_edge,rules)
ps=d.paragraphs; a,b=hi("3.4"),hi("3.5")
def idx4(pref):
    for i in range(a,b):
        if ps[i].text.strip().startswith(pref): return i
    return -1
i_edge=idx4("边界情况"); i_fail=idx4("失败状态"); i_land=idx4("落地相关内容")
repl(i_edge,i_fail,edges)
ps=d.paragraphs; a,b=hi("3.4"),hi("3.5")
for i in range(a,b):
    if ps[i].text.strip().startswith("失败状态"):
        ps[i]._p.getparent().remove(ps[i]._p); break
ps=d.paragraphs; a,b=hi("3.4"),hi("3.5")
for i in range(a,b):
    if ps[i].text.strip().startswith("落地相关内容"):
        ps[i].runs[0].text="落地相关内容：等级上限、经验曲线、每级提升的数值幅度、技能池规模与每次升级的可选数量。"
        for r in ps[i].runs[1:]: r.text=""
        break
for t in d.tables:
    for row in t.rows:
        if row.cells[0].text.strip()=="文档版本":
            pr=row.cells[1].paragraphs[0]; pr.runs[0].text="v0.9.19（草稿）"
            for r in pr.runs[1:]: r.text=""
    if len(t.columns)==4 and t.rows[0].cells[0].text.strip()=="版本":
        new_tr=copy.deepcopy(t.rows[-1]._tr); t.rows[-1]._tr.addnext(new_tr)
        cells=t.rows[-1].cells
        vals=["v0.9.19","2026-11-01","3.4 永久成长按七段式重写：补系统边界、规则扩至六条、边界情况四条、删除失败状态","原内容只有五条规则，缺系统边界，设计目的未展开"]
        for i,v in enumerate(vals):
            for extra in cells[i].paragraphs[1:]: extra._p.getparent().remove(extra._p)
            pr=cells[i].paragraphs[0]; pr.runs[0].text=v
            for r in pr.runs[1:]: r.text=""
    for row in t.rows:
        if row.cells[0].text.strip().startswith("3 核心机制"):
            c=row.cells[2].paragraphs[0]
            c.runs[0].text="3.1–3.3 已定稿；3.4 待你审；3.5–3.8 方向已定、细则待你拍"
            for r in c.runs[1:]: r.text=""
d.save(DST)
print("saved")

