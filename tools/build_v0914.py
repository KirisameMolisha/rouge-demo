# -*- coding: utf-8 -*-
import copy, io
from docx import Document
from docx.text.paragraph import Paragraph

SRC = r"B:\Unity\Rouge-GDD-v0.9.13.docx"
DST = r"B:\Unity\Rouge-GDD-v0.9.14.docx"
d = Document(SRC)
ps = d.paragraphs

def idx_head(prefix):
    for i,p in enumerate(ps):
        if p.style.name.startswith("Heading") and p.text.strip().startswith(prefix):
            return i
    return -1
a = idx_head("3.5"); b = idx_head("3.6")
print("range", a, b)

# 暂存被摘出的理智相关条目
staged = [ps[i].text for i in range(a,b) if "理智" in ps[i].text]
io.open(r"B:\Unity\Rouge\tools\staged_lizhi.txt","w",encoding="utf-8").write("\n".join(staged))
print("staged lines:", len(staged))

# 模板
tpl_p = None; tpl_b = None
for p in ps:
    if tpl_p is None and p.style.name == "Normal" and p.text.strip().startswith("作用："):
        tpl_p = copy.deepcopy(p._p)
    if tpl_b is None and p.style.name == "List Bullet" and p.text.strip():
        tpl_b = copy.deepcopy(p._p)
    if tpl_p is not None and tpl_b is not None: break

# 删除 3.5 标题之后到 3.6 之前的所有段落
for i in range(b-1, a, -1):
    el = ps[i]._p; el.getparent().remove(el)

def set_run(p, new):
    if not p.runs:
        p.add_run(new); return
    p.runs[0].text = new
    for r in p.runs[1:]:
        r.text = ""

head = ps[a]
anchor = head._p
from docx.text.run import Run
def add(style_tpl, text, split=False):
    global anchor
    newp = copy.deepcopy(style_tpl)
    anchor.addnext(newp); anchor = newp
    par = Paragraph(newp, head._parent)
    set_run(par, text)
    if split and "：" in text:
        lab, body = text.split("：", 1)
        par.runs[0].text = lab + "："
        newr = copy.deepcopy(par.runs[0]._r)
        par.runs[0]._r.addnext(newr)
        r2 = Run(newr, par)
        r2.text = body
        r2.bold = False

add(tpl_p, split=True, text="作用：腐化是佣兵被污染侵蚀的程度，决定这个佣兵的战力上限。玩家通过接受腐化赐福、使用腐化技能、拾取污染物品、击杀污染敌人来积累腐化；腐化越高，腐化类技能与腐化赐福越强。")
add(tpl_p, split=True, text="定位：局内 build 的代价轴。上游是 3.3 局内肉鸽 build——腐化赐福与腐化技能都从那里来；下游是 3.8 死亡机制——腐化满触发篡夺。它不负责赐福与技能的产出规则（归 3.3），也不负责篡夺的结算（归 3.8）。")
add(tpl_p, split=True, text="设计目的：让变强有代价。玩家每提升一分战力，就离篡夺近一步；积累得越多，越需要在某个点上停下来。")
add(tpl_p, "系统规则")
for t in [
 "腐化上升的来源：接受腐化赐福、使用腐化技能、拾取污染物品、击杀污染敌人。",
 "腐化值越高，腐化类技能与腐化赐福的效果越强。",
 "腐化达到上限时触发篡夺，本局结束，具体结算归 3.8。",
 "腐化跨局保留，只有真死亡才清零。",
 "疗养院可以降低腐化，但降幅有限，腐化难以清干净。",
 "佣兵被扣住期间，腐化不随时间下降，必须进入疗养院。",
]:
    add(tpl_b, t)
add(tpl_p, "边界情况")
for t in [
 "腐化达到上限后继续获得腐化：数值停在上限，不再叠加。",
 "撤离成功后腐化保留，不会因为「安全回来」而自动下降。",
 "疗养院降低腐化后，腐化类技能与赐福的强度同步下降，不会保留原有强度。",
]:
    add(tpl_b, t)
add(tpl_p, split=True, text="失败状态：玩家一律绕开污染。若出现「从不接受腐化赐福、从不使用腐化技能、从不进污染区」，说明代价高于收益，应提高污染物的价值或降低腐化增速。")
add(tpl_p, split=True, text="落地相关内容：上限、每次变动量、阈值、腐化值对技能与赐福的伤害倍率曲线、疗养院的降腐化成本。")

# 标题改名
set_run(head, "3.5　腐化")

# 三处措辞
def sub_cell(old, new):
    hit = 0
    for t in d.tables:
        for r in t.rows:
            for c in r.cells:
                for p in c.paragraphs:
                    if old in p.text:
                        for run in p.runs:
                            if old in run.text:
                                run.text = run.text.replace(old, new); hit += 1; break
    return hit

print("sub1", sub_cell("变强的代价由两条进度条表示", "腐化换战力，理智换视野"))
print("sub2", sub_cell("不降低灵视", "不提供任何战斗增益"))
print("sub3", sub_cell("理智与腐化两条轴认知负担重", "理智与腐化容易被混为一谈"))
print("sub4", sub_cell("两个条容易记混，表现层若做不出差异就是灾难", "两条都挂在佣兵身上、都由污染行为推动，玩家可能分不清哪条管什么"))

# 版本
for t in d.tables:
    for row in t.rows:
        if row.cells[0].text.strip() == "文档版本":
            pr = row.cells[1].paragraphs[0]
            pr.runs[0].text = "v0.9.14（草稿）"
            for r in pr.runs[1:]: r.text = ""
    if len(t.columns) == 4 and t.rows[0].cells[0].text.strip() == "版本":
        new_tr = copy.deepcopy(t.rows[-1]._tr)
        t.rows[-1]._tr.addnext(new_tr)
        cells = t.rows[-1].cells
        vals = ["v0.9.14", "2026-11-01",
                "3.5 拆为「腐化」独占；理智内容暂存待 3.6 重写；摘要特色机制、疗养院不作用、风险表措辞同步",
                "两条轴职能重划：腐化管战力，理智管信息"]
        for i, v in enumerate(vals):
            for extra in cells[i].paragraphs[1:]:
                extra._p.getparent().remove(extra._p)
            pr = cells[i].paragraphs[0]
            pr.runs[0].text = v
            for r in pr.runs[1:]: r.text = ""

d.save(DST)
print("saved")

