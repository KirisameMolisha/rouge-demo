# -*- coding: utf-8 -*-
"""诊断未命中的替换：输出源码中相近的行。"""
import io, importlib.util, sys

spec = importlib.util.spec_from_file_location("pw", r"B:\Unity\Rouge\tools\patch_wording.py")
# 不执行 patch 逻辑，直接复制 PAIRS
src = io.open(r"B:\Unity\Rouge\tools\patch_wording.py", encoding="utf-8").read()
ns = {}
start = src.index("PAIRS = [")
end = src.index("]", src.index("San 作为区域解锁条件三节")) + 1
exec(src[start:end], ns)
PAIRS = ns["PAIRS"]

cur = io.open(r"B:\Unity\Rouge\tools\build_gdd_v2.py", encoding="utf-8").read()
lines = cur.split("\n")

out = []
for old, new in PAIRS:
    if old in cur:
        continue
    out.append("### MISS: " + old[:50])
    frags = [old[i:i+6] for i in range(0, max(1, len(old)-6), 6)]
    found = set()
    for i, ln in enumerate(lines):
        for fr in frags:
            if fr and fr in ln:
                if i not in found:
                    found.add(i)
                    out.append(f"  L{i+1}: {ln.strip()[:200]}")
                break
    if not found:
        out.append("  (no candidate line)")

io.open(r"B:\Unity\Rouge\tools\miss.txt", "w", encoding="utf-8").write("\n".join(out))
print("written, misses:", out.count("### MISS:"))
