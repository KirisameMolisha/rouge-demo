# -*- coding: utf-8 -*-
import copy
from docx import Document
from docx.shared import Pt
from docx.oxml.ns import qn
from docx.text.paragraph import Paragraph
from docx.table import Table

SRC = r"B:\Unity\Rouge-GDD-v0.9.3.docx"
DST = r"B:\Unity\Rouge-GDD-v0.9.4.docx"
d = Document(SRC)
body = d.element.body

# ---- 模板段 ----
body_tmpl = None
bullet_tmpl = None
for p in d.paragraphs:
    if body_tmpl is None and p.style.name == "Normal" and p.text.startswith("据点经营是局外循环"):
        body_tmpl = p._p
    if bullet_tmpl is None and p.style.name == "List Bullet":
        bullet_tmpl = p._p
assert body_tmpl is not None and bullet_tmpl is not None


def mk(tmpl, label, text, bullet=False):
    el = copy.deepcopy(tmpl)
    for r in el.findall(qn("w:r")):
        el.remove(r)
    pPr = el.find(qn("w:pPr"))
    if pPr is not None:
        for tag in ("w:keepNext", "w:keepLines"):
            n = pPr.find(qn(tag))
            if n is not None:
                pPr.remove(n)
    p = Paragraph(el, d)
    if bullet:
        p.paragraph_format.space_after = Pt(2)
        p.paragraph_format.line_spacing = 1.25
    elif label in ("系统规则", "边界情况"):
        p.paragraph_format.space_before = Pt(14)
        p.paragraph_format.space_after = Pt(4)
    elif label in ("失败状态", "仍待你定"):
        p.paragraph_format.space_before = Pt(8)
    if label:
        r1 = p.add_run(label + ("：" if text else ""))
        r1.bold = True
        r1.font.name = "微软雅黑"
        r1._element.get_or_add_rPr().rFonts.set(qn("w:eastAsia"), "微软雅黑")
        r1.font.size = Pt(11)
    if text:
        r2 = p.add_run(text)
        r2.font.name = "微软雅黑"
        r2._element.get_or_add_rPr().rFonts.set(qn("w:eastAsia"), "微软雅黑")
        r2.font.size = Pt(11)
    return el


SEC = {}

SEC["3.1"] = dict(
    label="搜刮",
    zy="是局内唯一产出物资的系统。地图上的容器、敌人尸体、隐藏点，都要通过它变成玩家能带走的东西。",
    dw="位于循环的入口，上游是地图与敌人，下游是背包、build、撤离三处。没有它，后面所有系统都没有输入。",
    md="由珍稀道具引起收集欲望，把玩家往深处推。它要回答的不是「能给玩家什么」，而是「玩家愿意为它冒多大险」。",
    rules=[
        "容器分三档：普通容器即开即取；上锁容器需要撬锁器；隐藏容器需要压低理智或提高灵视才可见。",
        "开箱有读条，读条期间角色不能移动，也不能攻击。",
        "开箱产生声响，会吸引范围内的敌人。",
        "容器掉落按容器类型从掉落表随机，同一容器不重复刷新；敌人尸体的掉落是固定的。",
    ],
    edge=[
        "背包已满时开箱：箱子能开，物品看得见但拿不走，玩家需先丢再拿。",
        "容器在开箱过程中被破坏：读条中断，里面的东西掉在地上。",
        "玩家在开箱时被击杀：箱子状态重置，下次进入重新开始。",
    ],
    fail="玩家开始跳过容器。若试玩中出现「只打怪不开箱」，说明开箱的时间成本高于收益，应调整读条时长或提高单箱价值。",
    tbd="开箱时长、声响范围、容器类型与掉落表。",
)

SEC["3.2"] = dict(
    label="背包",
    zy="是局内所有物品的唯一存放处。搜刮到的物资、拾取到的 build 道具、路上买来的消耗品，全部装在这一个容器里，直到撤离或死亡。",
    dw="局内物资的容量约束层，位于搜刮与撤离之间，上游决定玩家能拿到什么，下游决定玩家能带走什么。它同时是「贪婪」与「取舍」两条支柱的落点：贪婪让玩家想拿，背包让玩家只能拿一部分。",
    md="让「拿」这个动作产生代价，逼玩家在物资与 build 之间做取舍，而不是无脑全部收入背包。",
    rules=[
        "容量按格计算，单件物品占 1–3 格，按价值密度分级。",
        "物资与 build 道具共用同一批格位。",
        "格位不足时无法拾取，物品留在容器里，不自动替换——允许替换玩家就会无脑捡，取舍消失。",
        "丢弃随时可做，丢出的物品直接消失，不可找回——允许反悔等于取消代价。",
        "撤离时超出上限的部分带不走，与装不下是同一套逻辑。",
    ],
    edge=[
        "背包已满时开箱：箱子能开，东西看得见但拿不走，玩家需先丢再拿，这一来一回的时间就是成本。",
        "容器被敌人破坏：里面的东西掉在地上，背包满的玩家只能看着。",
        "撤离读条期间整理背包：允许，但读条不暂停，整理的时间同样算在撤离风险里。",
    ],
    fail="玩家发现「什么都不带最安全」。若试玩中出现背包长期空着一半，说明物资价值密度没拉开，或死亡惩罚重到不值得冒险；此时改掉落表与价值曲线，不改背包。",
    tbd="初始格数、扩容方式、是否负重减速。",
)

SEC["3.3"] = dict(
    label="局内肉鸽 build",
    zy="提供本局内的战力成长。玩家这一局捡到的道具、接受的赐福、解锁的腐化技能，共同决定他这一局能打多强。",
    dw="局内战力层，只在本局有效，撤离或死亡后清空。产出端依赖搜刮，消耗端是战斗。它与 3.4 永久成长并列：一条管这一局，一条管这个佣兵。",
    md="为搜刮服务——玩家越强，能打过的敌人越强，能搜到的物品就越好。它要制造的不是「变强很爽」，而是「为了打到更好的东西，我必须先变强」。",
    rules=[
        "三类来源：搜刮拾取的道具（占背包格）、进入战场时接受的赐福（不占格）、腐化技能（不占格，使用时消耗理智）。",
        "道具类 build 一旦丢弃即消失，不能回收。",
        "赐福的数量与品质受灵视影响。",
        "腐化技能可以随时使用，每次使用同时提高腐化值。",
    ],
    edge=[
        "背包满时拾取 build 道具：需要先丢掉别的物品，build 与物资争同一批格位。",
        "同类道具重复获得：目前按叠加处理，是否改为替换待定。",
        "赐福与腐化技能在同一局内叠加生效，不互斥。",
    ],
    fail="build 不成型。玩家打不动精英与守关者，只能绕行，产出随之下降。这不是缺陷，是设计要的「打不过就别打」；但如果整局都拿不到可用的 build，说明掉落权重有问题。",
    tbd="build 池规模、赐福出现频率、同类道具的叠加规则。",
)

SEC["3.4"] = dict(
    label="永久成长",
    zy="提供跨局的战力积累。佣兵通过战斗获得经验，升级后提升基础数值并解锁技能，这些在局与局之间保留。",
    dw="跨局战力层，挂在佣兵个体上，真死亡即消失。与局内 build 并列构成两条成长线：一条决定这一局能打多强，一条决定这个佣兵能走多远。",
    md="让死亡有真正的沉没成本。练得越久的佣兵，死了越疼，玩家才会在深处做决定时真的犹豫。",
    rules=[
        "经验只来自战斗，不来自搜刮。",
        "升级时玩家从若干技能中选择一个，选择不可撤回。",
        "疯狂与篡夺不清零，救回后等级与技能保留。",
        "真死亡时经验、等级、技能全部清零，佣兵不可挽回。",
        "不同佣兵各自独立计算，招募新佣兵从零开始。",
    ],
    edge=[
        "佣兵被扣住期间（疯狂或篡夺）不能出战，但等级技能保留。",
        "同时持有多个佣兵时，经验互不转移。",
        "佣兵真死亡后，其已解锁技能不继承给新佣兵。",
    ],
    fail="玩家不愿意练佣兵。若出现「只用初始佣兵、从不升级」的行为，说明死亡惩罚过重或升级收益太慢，应调整经验曲线，而不是取消永久死亡。",
    tbd="等级上限、经验曲线、技能树规模。",
)

SEC["3.5"] = dict(
    label="理智与腐化",
    zy="是挂在佣兵身上的两条状态条，记录这个佣兵被污染侵蚀到什么程度。两者都跨局累积，不随撤离或普通死亡清零。",
    dw="横跨搜刮、build、战斗三处的代价层，不属于任何单一玩法。它是「取舍」支柱在局内的主要落点：玩家每次变强，都要在这两条上付账。",
    md="为每一次变强标价，把「变强」和「安全」拆成两件事。没有这两条，玩家会一路拿到底；有了它们，玩家才需要在某个点上停下来。",
    rules=[
        "腐化上升的来源：使用腐化技能、拾取污染物品、击杀污染敌人。",
        "理智下降的来源：阅读禁忌文本、目睹诡异事件、进入污染深处。",
        "腐化满触发篡夺，理智归零触发疯狂，两者都在本局结束时结算。",
        "疗养院可以恢复理智、可以降低腐化，但腐化难以清干净。",
        "两条状态都跨局保留，只有真死亡才清零。",
    ],
    edge=[
        "同一局内同时触发疯狂与篡夺：以先触发的为准，另一条不再结算。",
        "佣兵被扣住期间，其理智与腐化不随时间恢复，必须进入疗养院。",
        "撤离成功后状态保留，不会因为「安全回来」而自动回复。",
    ],
    fail="玩家一律绕开污染。若出现「从不使用腐化技能、从不进污染区」，说明代价高于收益，应提高污染物的价值或降低腐化增速。",
    tbd="上限、每次变动量、阈值、理智过低的具体负面状态。",
)

SEC["3.6"] = dict(
    label="灵视",
    zy="记录这个佣兵「看见过多少」。灵视越高，地图上能看见的敌人、区域、可搜刮内容与事件越多。",
    dw="挂在佣兵身上的第三条状态，只增不减。上游是理智的消耗，下游是搜刮、战斗、事件三处的可见性。它和理智是同一笔交易的两端：理智是付出的，灵视是换来的。",
    md="让玩家愿意用承受力换内容。看得越多越容易疯，但能看到的东西也越多——这样「压理智」才是一个选择，而不是纯粹的损失。",
    rules=[
        "只增不减，疗养院也不降低。",
        "提升来源与理智下降的来源相同：阅读禁忌文本、目睹诡异事件、进入污染深处、使用污染技能。",
        "每名佣兵独立计算，不跨佣兵继承。",
        "灵视影响可见内容，不影响内容本身的强度。",
    ],
    edge=[
        "灵视提高后，之前看不见的隐藏容器与区域会显形，但不会重新刷新已清空的容器。",
        "灵视高的佣兵进入新地图时，初始可见范围更大。",
        "真死亡后灵视清零，与经验等级一同丢失。",
    ],
    fail="灵视本身不会导致失败。它唯一的副作用是加快理智消耗，而这属于 3.5 的结算范围。",
    tbd="灵视是否加速理智下降；收益只给「看得见」，还是也给「用得上」（如看穿赐福真实效果、识别污染装备风险）；是否影响赐福的可见性。",
)

SEC["3.7"] = dict(
    label="撤离机制",
    zy="是局内循环的主动终止方式。玩家进入撤离点并完成读条，本局结束，背包里的东西进入结算，变成据点里的资产。",
    dw="位于搜刮与结算之间，是收益兑现的唯一出口。它与 3.8 死亡机制并列：一个主动结束，一个被动结束，共同定义这一局可能以什么方式收场。",
    md="让玩家在最后一刻仍然可能失去。拿到了不等于带走了，收益在撤离完成之前一直是悬着的。",
    rules=[
        "两种撤离点：常规撤离点读条更长，可以带走全部背包内容；快速撤离点立刻脱身，但只能带走一部分。",
        "读条期间角色可以移动，但离开范围会中断读条。",
        "读条期间会刷新敌人，强度高于该区域平时的配置。",
        "撤离成功后，背包内容全部进入仓库，本局结束。",
    ],
    edge=[
        "读条期间被击杀：按死亡机制结算，已获得的物品按死亡规则处理。",
        "读条被打断：可以重新开始读条，但刷新出的敌人不会消失。",
        "快速撤离点带走哪一部分：按价值从高到低结算，还是由玩家自选，待定。",
    ],
    fail="玩家一律走快速撤离点。若出现「从不使用常规撤离点」，说明读条风险高于全带走的收益，应调整敌人强度或提高常规点的价值上限。",
    tbd="撤离点数量、读条时长、快速撤离点能带走多少、带走部分的选取方式。",
)

SEC["3.8"] = dict(
    label="死亡机制",
    zy="定义这一局可能以什么方式结束，以及结束后玩家手里还剩什么。三种结束方式——真死亡、疯狂、篡夺——对应三种不同的损失范围。",
    dw="局内循环的被动终止条件，与 3.7 撤离并列。它是全文档唯一一处定义损失范围的地方，其他章节提到「死亡」都指回这里。",
    md="让不同的失败有不同的重量。如果所有失败都一样疼，玩家就不需要判断自己离哪种最近；有了轻重之分，「我还能不能再深入一段」才成为一个需要计算的问题。",
    rules=[
        "血量归零为真死亡：佣兵不可挽回，经验、等级、技能、灵视全部清零，背包内容全部丢失。",
        "理智归零为疯狂：本局结束，佣兵被扣住，背包内容丢失，但等级技能保留，可在疗养院救回。",
        "腐化满为篡夺：本局结束，佣兵被扣住，背包内容丢失，等级技能保留，可在疗养院救回。",
        "疯狂与篡夺之后，佣兵被扣住期间不能出战，玩家可以招募新佣兵继续游玩。",
        "救回后佣兵进入疗养院，恢复需要消耗资源与时间。",
    ],
    edge=[
        "血量与理智同时归零：以真死亡结算，因为它是更重的一种。",
        "佣兵被扣住期间再次触发疯狂或篡夺：不叠加，等待疗养院处理。",
        "所有佣兵都被扣住时无法出战，只能等待或招募，这属于资源管理的一部分，不做兜底。",
    ],
    fail="真死亡是硬结算，不提供撤销、读档或任何形式的挽回。",
    tbd="救回事件的形式与触发条件、疗养院恢复的消耗与时长。",
)

# ---- 逐节替换 ----
heads = {}
for i, el in enumerate(list(body)):
    if el.tag.endswith("}p"):
        p = Paragraph(el, d)
        if p.style.name == "Heading 3":
            t = p.text.strip()
            for k in SEC:
                if t.startswith(k):
                    heads[k] = el

for k in ["3.1", "3.2", "3.3", "3.4", "3.5", "3.6", "3.7", "3.8"]:
    h = heads[k]
    s = SEC[k]
    nxt = h.getnext()
    if nxt is not None and nxt.tag.endswith("}tbl"):
        body.remove(nxt)
    cur = h
    for label, key in [("作用", "zy"), ("定位", "dw"), ("目的", "md")]:
        e = mk(body_tmpl, label, s[key])
        cur.addnext(e)
        cur = e
    e = mk(body_tmpl, "系统规则", None)
    cur.addnext(e)
    cur = e
    for item in s["rules"]:
        e = mk(bullet_tmpl, None, item, bullet=True)
        cur.addnext(e)
        cur = e
    e = mk(body_tmpl, "边界情况", None)
    cur.addnext(e)
    cur = e
    for item in s["edge"]:
        e = mk(bullet_tmpl, None, item, bullet=True)
        cur.addnext(e)
        cur = e
    e = mk(body_tmpl, "失败状态", s["fail"])
    cur.addnext(e)
    cur = e
    e = mk(body_tmpl, "仍待你定", s["tbd"])
    cur.addnext(e)
    cur = e

# ---- 3.7 撤离点对照表归位（放到「边界情况」之前） ----
cap = None
for el in list(body):
    if el.tag.endswith("}p") and Paragraph(el, d).text.strip() == "两种撤离点的分工":
        cap = el
        break
if cap is not None:
    tbl = cap.getnext()
    body.remove(cap)
    body.remove(tbl)
    node = heads["3.7"].getnext()
    while node is not None:
        if node.tag.endswith("}p") and Paragraph(node, d).text.strip() == "边界情况":
            node.addprevious(cap)
            node.addprevious(tbl)
            break
        node = node.getnext()

# ---- 目录条目同步 ----
for p in d.paragraphs:
    if p.text.strip().startswith("3  核心机制规格"):
        p.runs[0].text = "3  核心机制"
        for r in p.runs[1:]:
            r.text = ""
        break

# ---- 在 H1「3. 核心机制」后插入格式说明 ----
for el in list(body):
    if el.tag.endswith("}p"):
        p = Paragraph(el, d)
        if p.style.name == "Heading 1" and p.text.strip().startswith("3."):
            note = mk(body_tmpl, None,
                      "【说明】每个机制按七项分点写：作用、定位、目的、系统规则、边界情况、失败状态、仍待你定。"
                      "作用说明它是什么，定位说明它站在系统的哪个位置、与谁相连，目的说明它要让玩家产生什么行为；"
                      "后四项是最容易被追问的部分——边界、失败与待定，缺一项就说明这个机制还没想完。")
            el.addnext(note)
            break

# ---- 封面与版本记录 ----
for t in d.tables:
    for row in t.rows:
        c0 = row.cells[0].text.strip()
        if c0 == "文档版本":
            row.cells[1].paragraphs[0].runs[0].text = "v0.9.4（草稿）"
            for r in row.cells[1].paragraphs[0].runs[1:]:
                r.text = ""
    if len(t.columns) == 4 and t.rows[0].cells[0].text.strip() == "版本":
        new_tr = copy.deepcopy(t.rows[-1]._tr)
        t.rows[-1]._tr.addnext(new_tr)
        cells = t.rows[-1].cells
        vals = ["v0.9.4", "2026-10-28",
                "核心机制八节由表格改为分点式（作用/定位/目的/系统规则/边界情况/失败状态/仍待你定），补因果与具体场景",
                "表格只装得下规则，讲不了为什么"]
        for i, v in enumerate(vals):
            for extra in cells[i].paragraphs[1:]:
                extra._p.getparent().remove(extra._p)
            pr = cells[i].paragraphs[0]
            pr.runs[0].text = v
            for r in pr.runs[1:]:
                r.text = ""

d.save(DST)
print("saved", DST)
print("blocks", len(list(d.element.body)))
