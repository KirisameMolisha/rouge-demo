import zipfile
from lxml import etree
W='{http://schemas.openxmlformats.org/wordprocessingml/2006/main}'
NS={'w':'http://schemas.openxmlformats.org/wordprocessingml/2006/main'}
f=r"B:\Unity\Rouge-GDD-v0.9.20.docx"
z=zipfile.ZipFile(f)
cm=etree.fromstring(z.read('word/comments.xml'))
doc=etree.fromstring(z.read('word/document.xml'))
body=doc.find('w:body',NS)

anchors={}
open_ids=[]
# 按文档顺序遍历所有节点
for el in body.iter():
    if el.tag==W+'commentRangeStart':
        open_ids.append(el.get(W+'id'))
    elif el.tag==W+'commentRangeEnd':
        cid=el.get(W+'id')
        if cid in open_ids: open_ids.remove(cid)
    elif el.tag==W+'t':
        for cid in open_ids:
            anchors[cid]=anchors.get(cid,'')+(el.text or '')

lines=[]
for c in cm.findall('w:comment',NS):
    cid=c.get(W+'id'); dt=c.get(W+'date')
    txt=''.join(t.text or '' for t in c.iter(W+'t'))
    lines.append(f"[{cid}] {dt}\n批注: {txt}\n锚点: {anchors.get(cid,'(空)')}\n")
open(r"B:\Unity\Rouge\tools\comments_now.txt","w",encoding="utf-8").write("\n".join(lines))
print("ok")



