from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.20.docx")
n=0
for p in d.paragraphs:
    t=p.text.strip()
    if t.startswith("经验只来自战斗"):
        p.runs[0].text="经验只来自击杀敌人，不来自搜刮。"
        for r in p.runs[1:]: r.text=""
        n+=1
    if t.startswith("负责经验、等级、技能解锁"):
        p.runs[0].text="负责经验、等级、技能解锁与佣兵个体上的跨局保留；不负责经验产出（敌人配置与击杀判定）、技能在战斗中的实际效果（3.3 与战斗）、腐化与理智的累积（3.5/3.6）、真死亡的判定与损失结算（3.8）、佣兵的招募与属性生成（4.1）。"
        for r in p.runs[1:]: r.text=""
        n+=1
d.save(r"B:\Unity\Rouge-GDD-v0.9.20.docx")
print("patched",n)
