# -*- coding: utf-8 -*-
import io, re
from copy import deepcopy
from docx import Document
from docx.table import Table
from docx.text.paragraph import Paragraph

SRC = r"B:\Unity\Rouge-GDD-v0.8.2.docx"
DST = r"B:\Unity\Rouge-GDD-v0.9.docx"
d = Document(SRC)
body = d.element.body
B = list(body.iterchildren())

def para(el):
    return Paragraph(el, d)

def set_para(el, text):
    p = para(el)
    rs = p.runs
    if rs:
        rs[0].text = text
        for r in rs[1:]:
            r._element.getparent().remove(r._element)
    else:
        p.add_run(text)
    return el

def set_cell(cell, text):
    p = cell.paragraphs[0]
    for extra in cell.paragraphs[1:]:
        extra._element.getparent().remove(extra._element)
    rs = p.runs
    if rs:
        rs[0].text = text
        for r in rs[1:]:
            r._element.getparent().remove(r._element)
    else:
        p.add_run(text)

def build_table(tpl_el, rows):
    el = deepcopy(tpl_el)
    t = Table(el, d)
    trs = list(t._tbl.tr_lst)
    row_tpl = deepcopy(trs[1])
    for tr in trs[1:]:
        t._tbl.remove(tr)
    for left, right in rows:
        t._tbl.append(deepcopy(row_tpl))
        r = t.rows[-1]
        set_cell(r.cells[0], left)
        set_cell(r.cells[1], right)
    return el

# ---- templates ----
h1_tpl  = deepcopy(B[53])
h3_tpl  = deepcopy(B[56])
h2_tpl  = deepcopy(B[87])
norm_tpl= deepcopy(B[55])
bul_tpl = deepcopy(B[104])
tbl_tpl = deepcopy(B[57])
cap_tpl = deepcopy(B[60])
cmp_tpl = deepcopy(B[61])
anchor  = B[54]
num_h1  = B[73]
toc_anchor = B[13]
ver_tbl = Table(B[116], d)

SECS = [
 ("3.1　搜刮", [
  ("目的（服务哪条支柱）", "支柱一「贪婪」——容器里的东西要花时间才能拿到，时间就是风险。"),
  ("玩家体验目标", "「这个箱子值不值得停下来开？」"),
  ("输入（什么触发）", "靠近容器按交互键，读条开启。"),
  ("输出（系统怎么变）", "读条完成后产出物品，物品进入背包。"),
  ("边界情况", "读条期间移动会中断；开过的容器不能再开；守卫越强的容器，产出越好。"),
  ("失败状态", "若玩家路过容器一律不开，说明产出不足以覆盖时间成本；若一律开，说明时间成本太轻。"),
  ("仍待你定", "容器种类与数量、各类容器的读条时长、读条是否会被攻击打断"),
 ]),
 ("3.2　背包", [
  ("目的（服务哪条支柱）", "支柱一「贪婪」——空间有限，拿了这件就放不下那件。"),
  ("玩家体验目标", "「这格东西值不值得占掉我的空间？」"),
  ("输入（什么触发）", "获得物品时自动入包；无空格时弹出替换界面。"),
  ("输出（系统怎么变）", "背包格数固定，满了必须替换或放弃。"),
  ("边界情况", "大件占多格；道具 build 占格，腐化赐福与腐化技能不占格；丢弃后不可回收。"),
  ("失败状态", "若玩家全程不做取舍，说明格子给多了。"),
  ("仍待你定", "背包初始格数与上限、单件物品的占格规则、丢弃是否可在本局内回收"),
 ]),
 ("3.3　局内肉鸽 build", [
  ("目的（服务哪条支柱）", "支柱二「成长渴望」——本局战力由本局拿到的东西决定，带不出去。"),
  ("玩家体验目标", "「这次我凑出了什么组合？」"),
  ("输入（什么触发）", "进入战场时从赐福中选一个；局内搜刮拾取道具。"),
  ("输出（系统怎么变）", "build 分两类：道具 build 占背包格；腐化赐福与腐化技能不占格。build 只在本局有效，撤离或死亡后不保留。"),
  ("边界情况", "邪神赐福更强，代价是腐化上升；正神赐福更稳，但不解决眼前的战力缺口。拿一件道具 build 就挤掉一件可卖的物资。"),
  ("失败状态", "若玩家只认一条来源（只捡不选，或只选不捡），说明两条来源没有形成互补。"),
  ("仍待你定", "赐福的选项数量与刷新规则、道具 build 是否可替换、单局 build 件数上限"),
 ]),
 ("3.4　理智与腐化（含灵视）", [
  ("目的（服务哪条支柱）", "支柱一与支柱二共用的代价层——想变强，就得离污染更近。"),
  ("玩家体验目标", "「这个技能能救我，但我还付得起这个代价吗？」"),
  ("输入（什么触发）", "收集污染道具、击杀污染敌人、使用污染技能：理智下降、腐化上升。阅读禁忌文本、目睹诡异事件、进入污染深处、使用污染技能：灵视上升。"),
  ("输出（系统怎么变）", "理智归零触发疯狂；腐化满触发篡夺；灵视只升不降。三者均为佣兵个人属性，跨该佣兵的多次下潜累积，不跨佣兵继承。"),
  ("边界情况", "灵视越高，理智掉得越快；灵视越高，能看见的隐藏内容越多（污染区域、隐藏容器、敌人的弱点与意图）。疗养院恢复理智、降低腐化，但不降低灵视。"),
  ("失败状态", "若玩家分不清理智与灵视的区别，说明两者的表现没有做出差异。"),
  ("仍待你定", "灵视的收益边界（只给「看得见」，还是也给「用得上」）、灵视是否永久只升不降、理智过低时的具体负面状态"),
 ]),
 ("3.5　撤离机制", [
  ("目的（服务哪条支柱）", "支柱三「死亡压力」——把「我已经赢了」变成「我还没走成」。撤离点是本局唯一的正向出口，走成了才结算。"),
  ("玩家体验目标", "「现在走能全带走，但要站着等读条；走快点只能带走一半。」"),
  ("输入（什么触发）", "进入撤离点范围，按住交互键启动撤离。"),
  ("输出（系统怎么变）", "撤离完成后，背包内的物品转化为据点资产，本局结束。"),
  ("边界情况", "两种撤离点并存。常规撤离点需要读条，读条期间敌人会来；快速撤离点无需读条，立刻撤离，但只能带走背包中的一部分，超出部分丢失。"),
  ("失败状态", "若任何一种撤离点既没有风险也没有代价，撤离就不产生决策，支柱三失效。"),
  ("仍待你定", "无。撤离点数量、读条时长、快速撤离点能带走多少，均属数值，写入配置表，不进本文档。"),
 ]),
 ("3.6　死亡机制", [
  ("目的（服务哪条支柱）", "支柱三「死亡压力」——三种结束方式，三种不同的失去。"),
  ("玩家体验目标", "「这次输了，我失去的是什么？」"),
  ("输入（什么触发）", "血量归零 / 理智归零 / 腐化满。"),
  ("输出（系统怎么变）", "血量归零为真死亡：佣兵永久失去，本局背包内物品全部丢失，该佣兵的经验、等级、技能全部清零。理智归零为疯狂：本局结束，佣兵可救回，救回后进疗养院。腐化满为篡夺：本局结束，佣兵可救回，救回后进疗养院。"),
  ("边界情况", "三种结束方式按先触发者计；疯狂与篡夺不清零经验、等级、技能；救回需要救援事件，救不回来等同于真死亡。"),
  ("失败状态", "若玩家觉得三种死法没有区别，说明失去的东西没有分层。"),
  ("仍待你定", "救援事件的形式与触发条件、救回的成功率、救不回来时背包物品是否保留"),
 ]),
]

new_els = []
for title, rows in SECS:
    new_els.append(set_para(deepcopy(h3_tpl), title))
    new_els.append(build_table(tbl_tpl, rows))
    if title.startswith("3.5"):
        new_els.append(set_para(deepcopy(cap_tpl), "两种撤离点的分工"))
        new_els.append(deepcopy(cmp_tpl))

CH4 = []
CH4.append(set_para(deepcopy(h1_tpl), "4. 据点与经营"))
CH4.append(set_para(deepcopy(norm_tpl), "据点经营是局外循环。它承担两件事：把上一局的收获变成下一局的开局条件；管理佣兵这条线。"))
CH4.append(set_para(deepcopy(h2_tpl), "4.1　佣兵"))
CH4.append(set_para(deepcopy(norm_tpl), "佣兵是玩家控制的角色，在据点招募。佣兵的职业与属性随机，这是肉鸽的一部分。"))
CH4.append(build_table(tbl_tpl, [
 ("招募", "在据点公会招募，职业与属性随机"),
 ("持有", "不限制数量"),
 ("死亡", "真死亡后永久失去，需重新招募；疯狂与篡夺可救回"),
 ("个人属性", "理智、腐化、灵视、经验、等级、技能均挂在佣兵个人身上，不跨佣兵继承"),
 ("仍待你定", "招募成本、职业种类、属性随机范围、新佣兵从几级开始"),
]))
CH4.append(set_para(deepcopy(h2_tpl), "4.2　疗养院"))
CH4.append(set_para(deepcopy(norm_tpl), "疗养院处理疯狂与篡夺之后的佣兵。"))
CH4.append(build_table(tbl_tpl, [
 ("作用", "恢复理智、降低腐化"),
 ("不作用", "不降低灵视"),
 ("触发", "疯狂或篡夺之后，佣兵被救回时进入疗养院"),
 ("仍待你定", "疗养成本、每次恢复量、是否占用时间"),
]))
CH4.append(set_para(deepcopy(h2_tpl), "4.3　待定"))
CH4.append(set_para(deepcopy(norm_tpl), "据点还需要以下功能，目前均未定。"))
for t in ["仓库：容量规则、与背包的关系",
          "商店：卖什么、买什么、价格如何随进度变化",
          "工作台：升级哪些东西、升级消耗什么",
          "据点其他设施：是否还有"]:
    CH4.append(set_para(deepcopy(bul_tpl), t))

# ---- delete old 3.1-3.7 (blocks 55..72) ----
for el in B[55:73]:
    body.remove(el)

# ---- insert new sections after anchor ----
cur = anchor
for el in new_els:
    cur.addnext(el)
    cur = el
# ---- insert chapter 4 before old "4. 数值与调参表" ----
for el in CH4:
    num_h1.addprevious(el)

# ---- renumber H1 ----
H1MAP = {
 "4. 数值与调参表": "5. 数值与调参表",
 "5. 经济系统：产出与消耗": "6. 经济系统：产出与消耗",
 "6. 系统交互矩阵": "7. 系统交互矩阵",
 "7. Demo 内容控制": "8. Demo 内容控制",
 "8. 已知风险与未解决问题": "9. 已知风险与未解决问题",
 "9. 附录 A：参考作品拆解": "10. 附录 A：参考作品拆解",
 "10. 附录 B：版本记录": "11. 附录 B：版本记录",
}
for p in d.paragraphs:
    if p.style.name == "Heading 1" and p.text in H1MAP:
        set_para(p._p, H1MAP[p.text])
# ---- renumber H2 7.x -> 8.x ----
for p in d.paragraphs:
    if p.style.name == "Heading 2" and p.text.startswith("7."):
        set_para(p._p, "8." + p.text[2:])

# ---- TOC ----
TOCMAP = {
 "4  数值与调参表": "5  数值与调参表",
 "5  经济系统：产出与消耗": "6  经济系统：产出与消耗",
 "6  系统交互矩阵": "7  系统交互矩阵",
 "7  Demo 内容控制": "8  Demo 内容控制",
 "8  已知风险与未解决问题": "9  已知风险与未解决问题",
 "9  附录 A：参考作品拆解": "10  附录 A：参考作品拆解",
 "10  附录 B：版本记录": "11  附录 B：版本记录",
}
for p in d.paragraphs:
    if p.style.name == "Normal" and p.text in TOCMAP:
        set_para(p._p, TOCMAP[p.text])
toc_new = set_para(deepcopy(toc_anchor), "4  据点与经营")
toc_anchor.addnext(toc_new)

# ---- cross refs ----
for p in d.paragraphs:
    if "必须在第八节写出处理方案" in p.text:
        set_para(p._p, p.text.replace("必须在第八节", "必须在第九节"))
    if "7.3 说明为什么砍" in p.text:
        set_para(p._p, p.text.replace("7.3 说明为什么砍", "8.3 说明为什么砍"))

# ---- cover version ----
for p in d.paragraphs:
    if "v0.8.2" in p.text:
        set_para(p._p, p.text.replace("v0.8.2", "v0.9"))
for t in d.tables:
    for row in t.rows:
        for c in row.cells:
            if "v0.8.2" in c.text:
                set_cell(c, c.text.replace("v0.8.2", "v0.9"))

# ---- version record ----
trs = list(ver_tbl._tbl.tr_lst)
row_tpl = deepcopy(trs[-1])
ver_tbl._tbl.append(deepcopy(row_tpl))
r = ver_tbl.rows[-1]
for i, v in enumerate(["v0.9", "2026-10-28", "§3 重划为六节机制，新增第 4 章据点与经营", "佣兵移出核心机制；死亡机制独立成节；原 §4–§10 顺延为 §5–§11"]):
    set_cell(r.cells[i], v)

# ---- status table ----
st = None
for t in d.tables:
    if len(t.columns) == 3 and t.rows[0].cells[0].text.strip() == "章节":
        st = t
ROWS = [
 ("项目大概（引子）", "已定稿", "三张实机截图待补（Demo 完成后）"),
 ("0 一页纸摘要", "我起草 · 待你改", "游戏名、目标玩家"),
 ("1 设计支柱", "已定稿", "—"),
 ("2 核心循环", "已定稿 · 待试玩验证", "段数与时长是结构假设，要靠试玩校准"),
 ("3 核心机制规格", "已定稿 · 待你审", "3.4 灵视两条细则、3.6 救援事件形式待你定"),
 ("4 据点与经营", "部分定稿", "仓库、商店、工作台未定"),
 ("5 数值与调参表", "占位值", "除单局时长外全是占位，等 Demo 校准"),
 ("6 经济系统", "占位值", "产出与消耗的具体量级"),
 ("7 系统交互矩阵", "我起草 · 待你改", "「会打架」格子的处理方案"),
 ("8 Demo 内容控制", "已定稿 · 待你审", "三档边界与「加回来的条件」需你确认"),
 ("9 已知风险", "我起草 · 待你改", "—"),
 ("10 附录 A", "我起草 · 待你改", "参考作品选哪几个由你定"),
 ("11 附录 B", "已定稿", "—"),
]
trs = list(st._tbl.tr_lst)
row_tpl = deepcopy(trs[-1])
for tr in trs[1:]:
    st._tbl.remove(tr)
for row in ROWS:
    st._tbl.append(deepcopy(row_tpl))
    rr = st.rows[-1]
    for i, v in enumerate(row):
        set_cell(rr.cells[i], v)

d.save(DST)
print("saved", DST)
