from docx import Document
f=r"B:\Unity\Rouge-GDD-v0.9.24.docx"
d=Document(f); n=0
for p in d.paragraphs:
    t=p.text.strip()
    if t.startswith("佣兵被扣住期间"):
        p.runs[0].text="佣兵处于疯狂死亡或篡夺死亡状态期间，腐化不随时间下降，必须进入疗养院。"
        for r in p.runs[1:]: r.text=""
        n+=1
d.save(f)
print("fixed",n)
