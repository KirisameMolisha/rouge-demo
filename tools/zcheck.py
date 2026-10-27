import zipfile, re
P=r"B:\Unity\Rouge-GDD-v0.6.docx"
z=zipfile.ZipFile(P)
names=z.namelist()
print("has comments:", [n for n in names if "comment" in n.lower()])
doc=z.read("word/document.xml").decode("utf-8")
for pat in ["commentReference","commentRangeStart","w:ins ","w:del ","bookmarkStart","w:footnoteReference","w:sdt"]:
    print(pat, doc.count(pat))
