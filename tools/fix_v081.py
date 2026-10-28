# -*- coding: utf-8 -*-
"""v0.8.1 收尾修复：重复标题、缺失段落、残留引用、自查表重编号。"""
import io, os
from copy import deepcopy
from docx import Document
from docx.oxml.ns import qn
from docx.text.paragraph import Paragraph
from docx.table import Table

P = r"B:\Unity\Rouge-GDD-v0.8.1.docx"
doc = Document(P)
body = doc.element.body
log = []


def paras():
    return [Paragraph(e, doc) for e in body.iterchildren() if e.tag == qn("w:p")]


def tables():
    return [Table(e, doc) for e in body.iterchildren() if e.tag == qn("w:tbl")]


def set_text(p_el, text):
    p = Paragraph(p_el, doc)
    rs = p.runs
    if not rs:
        p.add_run(text); return
    rs[0].text = text
    for r in rs[1:]:
        r._r.getparent().remove(r._r)


def cell_set(c, text):
    p = c.paragraphs[0]
    set_text(p._p, text)
    for extra in c.paragraphs[1:]:
        extra._p.getparent().remove(extra._p)


# 1) 删除重复的「1.2　支柱的用法」（Normal 样式那条）
for p in paras():
    if p.text.strip() == "1.2　支柱的用法" and p.style.name == "Normal":
        p._p.getparent().remove(p._p)
        log.append("删除重复的 1.2 标题（Normal）")
        break

# 2) 补回「回避与战斗」段落
target = None
for p in paras():
    if p.text.startswith("死亡压力决定玩家最多敢走多深"):
        target = p; break
if target is not None:
    new = deepcopy(target._p)
    set_text(new, "回避与战斗是同一压力下的两种应对：打不过就绕开，绕不过就交战。")
    target._p.addnext(new)
    log.append("补回「回避与战斗」段")

# 3) 封面文档状态
cover = tables()[0]
for row in cover.rows:
    if row.cells[0].text.strip() == "文档状态":
        cell_set(row.cells[1], "0–2 节可读；3–7 节部分待定；附录可读")
        log.append("封面文档状态更新")

# 4) 决策点清单里「存不存」一行
for t in tables():
    try:
        if t.rows[0].cells[0].text.strip() == "决策" and t.rows[0].cells[1].text.strip() == "频率":
            for row in t.rows:
                if row.cells[0].text.strip() == "这件东西存不存":
                    cell_set(row.cells[0], "这件东西留不留")
                    cell_set(row.cells[1], "高")
                    cell_set(row.cells[2], "现在用，还是带回去卖")
                    cell_set(row.cells[3], "贪婪 / 成长")
                    log.append("决策点清单：存包行改为留不留")
            break
    except Exception:
        pass

# 5) 7.1 A 档描述：改章节号、去回收点
for p in paras():
    if p.text.startswith("第 5–7 节描述的形态"):
        set_text(p._p, "第 2、3、5 节描述的形态：3 段结构、理智与腐化、赐福、据点四个设施、多资源经济")
        log.append("7.1 A 档描述修正")
    elif p.text.strip() == "如果连 C 档都做不到——比如撤离读条无法在工期内实现——这个 Demo 就不再属于搜打撤。此时应修改第 0 节的一句话概念，使文档与可交付内容一致。":
        pass

# 6) 7.3 「3 段 + 回收点」行
for t in tables():
    try:
        if t.rows[0].cells[0].text.strip() == "系统" and t.rows[0].cells[1].text.strip() == "决定":
            for row in t.rows:
                if row.cells[0].text.strip() == "3 段 + 回收点":
                    cell_set(row.cells[0], "3 段纵深")
                    cell_set(row.cells[2], "Demo 的三段差别只在敌人配置与产出，先验证「要不要再往下走」这一层")
                    log.append("7.3 回收点行改写")
            break
    except Exception:
        pass

# 7) 自查清单第 5 条
for p in paras():
    if p.text.strip().startswith("试玩的失败信号是"):
        set_text(p._p, "验收标准是「具体行为」，还是「感觉」？")
        log.append("自查清单第 5 条改写")

# 8) 风险表里引用失败信号
for t in tables():
    try:
        if t.rows[0].cells[0].text.strip().startswith("风险"):
            for row in t.rows:
                if row.cells[2].text.strip() == "用失败信号 A / B 验证":
                    cell_set(row.cells[2], "用试玩中的具体行为验证")
                    log.append("风险表引用修正")
            break
    except Exception:
        pass

# 9) 附：填写状态 表重编号
st = None
for t in tables():
    try:
        if t.rows[0].cells[0].text.strip() == "章节" and t.rows[0].cells[1].text.strip() == "状态":
            st = t; break
    except Exception:
        pass
if st is not None:
    # 删除 12(10 试玩计划) / 5(3 目标玩家) / 3(1 趣味假设)
    for idx in (12, 5, 3):
        tr = st.rows[idx]._tr
        tr.getparent().remove(tr)
    rows = [
        ("项目大概（引子）", "已定稿", "三张实机截图待补（Demo 完成后）"),
        ("0 一页纸摘要", "我起草 · 待你改", "游戏名、目标玩家"),
        ("1 设计支柱", "已定稿", "—"),
        ("2 核心循环", "已定稿 · 待试玩验证", "段数与时长是结构假设，要靠试玩校准"),
        ("3 核心机制规格", "部分定稿", "3.1 搜刮背包、3.2 撤离未定；3.7 待你审"),
        ("4 数值与调参表", "占位值", "除单局时长外全是占位，等 Demo 校准"),
        ("5 经济系统", "占位值", "产出与消耗的具体量级"),
        ("6 系统交互矩阵", "我起草 · 待你改", "「会打架」格子的处理方案"),
        ("7 Demo 内容控制", "已定稿 · 待你审", "三档边界与「加回来的条件」需你确认"),
        ("8 已知风险", "我起草 · 待你改", "—"),
        ("9 附录 A", "我起草 · 待你改", "参考作品选哪几个由你定"),
        ("10 附录 B", "已定稿", "—"),
    ]
    for i, (a, b, c) in enumerate(rows, start=1):
        cell_set(st.rows[i].cells[0], a)
        cell_set(st.rows[i].cells[1], b)
        cell_set(st.rows[i].cells[2], c)
    log.append(f"填写状态表重编号为 {len(rows)} 行")

doc.save(P)
print("\n".join("- " + s for s in log))
print("bytes:", os.path.getsize(P))
