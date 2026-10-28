from docx import Document
P=r"B:\Unity\Rouge-GDD-v0.8.1.docx"
d=Document(P); n=0
def fix(c):
    global n
    p=c.paragraphs[0]; t=p.text
    if "约20分钟分钟" in t:
        new=t.replace("约20分钟分钟","约 20 分钟")
        rs=p.runs
        if rs:
            rs[0].text=new
            for r in rs[1:]: r._r.getparent().remove(r._r)
        n+=1
for tb in d.tables:
    for row in tb.rows:
        for c in row.cells: fix(c)
d.save(P); print("typo fixed",n)
