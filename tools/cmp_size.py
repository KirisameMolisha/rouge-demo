import zipfile
for f in [r"B:\Unity\Rouge-GDD-v0.9.14.docx", r"B:\Unity\Rouge-GDD-v0.9.15.docx"]:
    z = zipfile.ZipFile(f)
    print("==", f.split("\\")[-1])
    tot = 0
    for i in z.infolist():
        if i.file_size > 3000:
            print("   %-40s %8d" % (i.filename, i.file_size))
        tot += i.file_size
    print("   TOTAL", tot, "parts", len(z.infolist()))
    from docx import Document
    d = Document(f)
    print("   paragraphs", len(d.paragraphs), "tables", len(d.tables), "images", len(d.inline_shapes))
