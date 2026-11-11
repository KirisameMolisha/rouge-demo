import zipfile,re
z=zipfile.ZipFile(r"B:\Unity\Rouge-GDD-v0.9.31.docx")
c=z.read("word/comments.xml").decode("utf-8")
ids=re.findall(r'<w:comment [^>]*w:id="(\d+)"',c)
print("remaining comment ids:",ids)
