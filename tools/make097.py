import io
p = r"B:\Unity\Rouge\tools\build_v097.py"
s = io.open(p, encoding="utf-8").read()
s = s.replace('if t.startswith("3.1"):', 'if t.startswith("3.2"):')
s = s.replace('elif t.startswith("3.2"):', 'elif t.startswith("3.3"):')

new = '''# ---- 重写 3.2 背包 ----
ZY = "玩家通过背包管理本局携带的全部物品。搜刮到的物资、拾取的 build 道具、消耗品都装在这一个容器里；玩家在背包里决定留什么、丢什么、先腾出哪一格。"
DW = ("局内所有物品的唯一存放处，位于搜刮与撤离之间。上游是搜刮——它决定能拿到什么；以及局内肉鸽 build——道具类 build 占格。"
      "下游是撤离——它决定能带走什么；以及死亡结算——它决定会失去什么。")
MD = ("让玩家在有限容量下持续做取舍，产生保管压力：玩家想拿的东西总是多于能拿的，每一次拾取都要挤掉另一件。"
      "这份压力与搜刮引起的收集欲望形成对冲，并随携带量上升而放大，最终在撤离或死亡时释放。")
RULES = [
    "容量按格计算，单件物品占 1–3 格，按价值密度分级。",
    "物资与 build 道具共用同一批格位，没有独立的 build 槽。",
    "消耗品可堆叠，同类堆叠占一格，有堆叠上限；装备与道具类 build 不堆叠，每件各占自己的格。",
    "格位不足时无法拾取，物品留在容器里；玩家需要先丢弃物品腾出空间，再回来拾取。",
    "丢弃随时可做，丢出的物品直接消失，不可找回。",
    "占用格数越多，移动速度越低；满载时速度最低。减速不阻止移动，也不阻止拾取。",
]
EDGE = [
    "背包已满时开箱：箱子能开，物品看得见但拿不走；玩家需要先丢弃物品腾出空间，再回来拾取。",
    "容器被敌人破坏时背包已满：掉在地上的物品同样拿不走，且会在短时间内消失。",
    "一次拾取多件物品时背包被占满：按拾取顺序逐件判定，放不下的留在原地。",
    "死亡时背包内的全部物品随角色失去，见 3.6 死亡机制。",
]
LAND = "初始格数、格位扩容方式、单件物品的占格数、堆叠上限、负重减速的档位与数值。"

cur = h31
for label, txt in [("作用", ZY), ("定位", DW), ("目的", MD)]:
    e = mk(body_tmpl, label, txt)
    cur.addnext(e)
    cur = e
e = mk(body_tmpl, "系统规则", None)
cur.addnext(e)
cur = e
for it in RULES:
    e = mk(bullet_tmpl, None, it, bullet=True)
    cur.addnext(e)
    cur = e
e = mk(body_tmpl, "边界情况", None)
cur.addnext(e)
cur = e
for it in EDGE:
    e = mk(bullet_tmpl, None, it, bullet=True)
    cur.addnext(e)
    cur = e
e = mk(body_tmpl, "落地相关内容", LAND)
cur.addnext(e)
cur = e

'''
start = s.index("# ---- 重写 3.1 ----")
end = s.index("# ---- 全文档")
s = s[:start] + new + s[end:]
io.open(p, "w", encoding="utf-8").write(s)
print("patched")
