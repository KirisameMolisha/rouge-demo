# -*- coding: utf-8 -*-
import copy
from docx import Document
from docx.text.paragraph import Paragraph

SRC = r"B:\Unity\Rouge-GDD-v0.9.10.docx"
DST = r"B:\Unity\Rouge-GDD-v0.9.11.docx"
d = Document(SRC)

ps = d.paragraphs
def idx_head(prefix):
    for i,p in enumerate(ps):
        if p.style.name.startswith("Heading") and p.text.strip().startswith(prefix):
            return i
    return -1

s33 = idx_head("3.3")
s34 = idx_head("3.4")
print("range", s33, s34)

def set_run(p, new):
    if not p.runs:
        p.add_run(new); return
    p.runs[0].text = new
    for r in p.runs[1:]:
        r.text = ""

def label_in(a,b,text):
    for i in range(a,b):
        if ps[i].text.strip() == text and not ps[i].style.name.startswith("Heading"):
            return i
    return -1

i_rules = label_in(s33, s34, "系统规则")
i_edge  = label_in(s33, s34, "边界情况")
i_land  = -1
for i in range(s33, s34):
    if ps[i].text.strip().startswith("落地相关内容"):
        i_land = i
print("labels", i_rules, i_edge, i_land)

rules = [
 "三类来源：搜刮拾取的道具（占背包格）、进入战场时接受的赐福（不占格）、腐化技能（不占格，使用时消耗理智）。",
 "道具类 build 在拾取时立即生效；丢弃后效果立即失效，物品落在原地可以重新拾取，离开该区域后消失。",
 "赐福在进入战场时提供，玩家可以拒绝；接受后不可丢弃，不占背包格，只在本局有效。",
 "赐福的数量与品质受灵视影响。",
 "腐化技能可以随时使用；每次使用消耗理智，并提高腐化值。不使用不产生任何代价。",
 "所有 build 只在本局有效。撤离时道具随背包带出并存入仓库，赐福与腐化技能随本局结束清空；死亡时全部清空。",
]
edges = [
 "背包已满时拾取道具类 build：无法放入背包，道具留在原地，玩家需要先腾出格位再回来拾取。",
 "道具类 build 被丢弃后重新拾取：效果重新生效，不重复叠加。",
 "理智不足时使用腐化技能：技能无法使用，不消耗理智、不提高腐化、不进入冷却。",
 "赐福被拒绝后：本局不再提供该赐福，也不补发其他赐福。",
]

tmpl = None
for p in ps:
    if p.style.name == "List Bullet" and p.text.strip():
        tmpl = copy.deepcopy(p._p); break

# 删除 i_rules+1 .. i_edge-1
for i in range(i_edge-1, i_rules, -1):
    el = ps[i]._p; el.getparent().remove(el)
# 删除 i_edge+1 .. i_land-1
for i in range(i_land-1, i_edge, -1):
    el = ps[i]._p; el.getparent().remove(el)

ps = d.paragraphs
def label_now(text):
    for p in ps:
        if p.text.strip() == text and not p.style.name.startswith("Heading"):
            # 取 3.3 之后的那一个
            idx = ps.index(p)
            if idx > s33:
                return p
    return None

def insert_after(lab, texts):
    anchor = lab._p
    for t in texts:
        newp = copy.deepcopy(tmpl)
        anchor.addnext(newp); anchor = newp
        par = Paragraph(newp, lab._parent)
        set_run(par, t)

insert_after(label_now("系统规则"), rules)
insert_after(label_now("边界情况"), edges)

for _i, _p in enumerate(d.paragraphs):
    if _i > s33 and _p.text.strip().startswith("落地相关内容"):
        set_run(_p, "落地相关内容：build 池规模、赐福出现频率与权重、同名道具的叠加或替换规则、腐化技能的理智消耗与腐化增量。")
        break

for t in d.tables:
    for row in t.rows:
        if row.cells[0].text.strip() == "文档版本":
            pr = row.cells[1].paragraphs[0]
            pr.runs[0].text = "v0.9.11（草稿）"
            for r in pr.runs[1:]:
                r.text = ""
    if len(t.columns) == 4 and t.rows[0].cells[0].text.strip() == "版本":
        new_tr = copy.deepcopy(t.rows[-1]._tr)
        t.rows[-1]._tr.addnext(new_tr)
        cells = t.rows[-1].cells
        vals = ["v0.9.11", "2026-10-31",
                "3.3 局内肉鸽 build 补全系统规则与边界情况；修正与 3.2 冲突的丢弃规则；删除该节失败状态",
                "该节此前只有四条占位规则"]
        for i, v in enumerate(vals):
            for extra in cells[i].paragraphs[1:]:
                extra._p.getparent().remove(extra._p)
            pr = cells[i].paragraphs[0]
            pr.runs[0].text = v
            for r in pr.runs[1:]:
                r.text = ""

d.save(DST)
print("saved")

