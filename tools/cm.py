import zipfile
for f in [r"B:\Unity\Rouge-GDD-v0.9.21.docx"]:
    z=zipfile.ZipFile(f)
    names=[n for n in z.namelist() if "comment" in n.lower() or "people" in n.lower()]
    print(f, "parts:", names)
    for n in names:
        print("  ", n, z.getinfo(n).file_size)
