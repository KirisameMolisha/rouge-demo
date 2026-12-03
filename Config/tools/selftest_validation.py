#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""excel_to_json.py 的负向自测：证明「校验真的会拦人」。

做法：复制 Rouge_Config.xlsx 到临时目录，逐例人为注入一处错误，
调用 excel_to_json.main(["--check","--workbook",...])，断言
  - 退出码为 1；
  - 错误信息里出现预期的 Sheet 名与关键文案（Sheet + 行号 + 列名）。

用法：python selftest_validation.py [-v]
退出码：0 全部用例符合预期；1 有用例不符合预期。
"""

from __future__ import annotations

import contextlib
import importlib.util
import io
import shutil
import sys
from pathlib import Path

from openpyxl import load_workbook

HERE = Path(__file__).resolve().parent
XLSX = HERE.parent / "Rouge_Config.xlsx"

spec = importlib.util.spec_from_file_location("excel_to_json", HERE / "excel_to_json.py")
mod = importlib.util.module_from_spec(spec)
sys.path.insert(0, str(HERE))
spec.loader.exec_module(mod)

S = mod.S


# --------------------------------------------------------------------------- #
# 表格操作辅助
# --------------------------------------------------------------------------- #
def col_index(ws, key: str) -> int:
    for idx in range(1, ws.max_column + 1):
        if ws.cell(row=1, column=idx).value == key:
            return idx
    raise KeyError(f"{ws.title} 找不到列 {key}")


def row_index(ws, key: str, value: str) -> int:
    idx = col_index(ws, key)
    for line in range(4, ws.max_row + 1):
        if ws.cell(row=line, column=idx).value == value:
            return line
    raise KeyError(f"{ws.title} 找不到 {key}={value}")


def set_cell(ws, key: str, value, line: int) -> None:
    ws.cell(row=line, column=col_index(ws, key)).value = value


def first_data_row(ws) -> int:
    return 4


# --------------------------------------------------------------------------- #
# 用例定义：(名称, 期望退出码, 期望包含的关键文案, 变异函数)
# --------------------------------------------------------------------------- #
def case_clean(wb):
    pass


def case_bad_enum(wb):
    ws = wb[S.SHEET_ITEM]
    set_cell(ws, "category", "Weapon", row_index(ws, "id", "loot_gold_coin"))


def case_bad_ref(wb):
    ws = wb[S.SHEET_LOOT_DROP]
    line = row_index(ws, "itemId", "loot_gold_coin")
    set_cell(ws, "itemId", "phantom_item", line)


def case_missing_workshop_row(wb):
    ws = wb[S.SHEET_WORKSHOP]
    ws.delete_rows(row_index(ws, "upgradeId", "max_hp"), 1)


def case_dup_id(wb):
    ws = wb[S.SHEET_ITEM]
    line = row_index(ws, "id", "loot_heavy_relic")
    set_cell(ws, "id", "loot_gold_coin", line)


def case_source_line_out_of_range(wb):
    ws = wb[S.SHEET_CONST]
    set_cell(ws, "sourceLine", 999999, first_data_row(ws))


def case_tree_cycle(wb):
    ws = wb[S.SHEET_TREE]
    line = row_index(ws, "id", "u1")
    set_cell(ws, "prereq1", "u42", line)


def case_tree_bad_normalized(wb):
    ws = wb[S.SHEET_TREE]
    set_cell(ws, "normalizedX", 0.123456, row_index(ws, "id", "u3"))


def case_drop_table_empty(wb):
    ws = wb[S.SHEET_LOOT_DROP]
    asset = "Assets/ScriptableObjects/Loot/LootConfig_NormalChest.asset"
    idx = col_index(ws, "assetPath")
    while True:
        hits = [ln for ln in range(4, ws.max_row + 1)
                if ws.cell(row=ln, column=idx).value == asset]
        if not hits:
            break
        ws.delete_rows(hits[0], 1)


def case_bad_number(wb):
    ws = wb[S.SHEET_SKILL]
    set_cell(ws, "cooldown", "abc", first_data_row(ws))


def case_renamed_header(wb):
    ws = wb[S.SHEET_ITEM]
    ws.cell(row=1, column=1).value = "ID"


def case_zero_band_weight(wb):
    ws = wb[S.SHEET_BLESSING_POOL]
    idx = col_index(ws, "rowKind")
    line = next(ln for ln in range(4, ws.max_row + 1)
                if ws.cell(row=ln, column=idx).value == "band")
    for key in ("commonWeight", "rareWeight", "epicWeight"):
        set_cell(ws, key, 0, line)


def case_ui_dup_id(wb):
    ws = wb[S.SHEET_UI_TEXT]
    first = first_data_row(ws)
    id_col = col_index(ws, "id")
    set_cell(ws, "id", ws.cell(row=first, column=id_col).value, first + 1)


def case_ui_params_mismatch(wb):
    ws = wb[S.SHEET_UI_TEXT]
    set_cell(ws, "params", 3, row_index(ws, "id", "ui.hud.hp_format"))


def case_ui_text_empty(wb):
    ws = wb[S.SHEET_UI_TEXT]
    set_cell(ws, "text", "", row_index(ws, "id", "ui.common.confirm"))


def case_ui_bad_id(wb):
    ws = wb[S.SHEET_UI_TEXT]
    set_cell(ws, "id", "UI.HUD.Bad", first_data_row(ws))


def case_ui_unclosed_brace(wb):
    ws = wb[S.SHEET_UI_TEXT]
    set_cell(ws, "text", "生命：{0} / {1", row_index(ws, "id", "ui.hud.hp_format"))


def case_ui_enabled_not_bool(wb):
    ws = wb[S.SHEET_UI_TEXT]
    set_cell(ws, "enabled", "是", first_data_row(ws))


def case_ui_bad_category(wb):
    ws = wb[S.SHEET_UI_TEXT]
    set_cell(ws, "category", "Popup", first_data_row(ws))


def case_ui_placeholder_gap(wb):
    ws = wb[S.SHEET_UI_TEXT]
    line = row_index(ws, "id", "ui.hud.hp_format")
    set_cell(ws, "text", "生命：{0} / {2}", line)
    set_cell(ws, "params", 3, line)


CASES = [
    ("原样副本应通过", 0, None, case_clean),
    ("枚举不在白名单", 1, "[02_物品] 第 9 行 列「category」", case_bad_enum),
    ("掉落明细引用不存在的物品", 1, "引用目标不存在", case_bad_ref),
    ("工作台少一行", 1, "必须为 4 行", case_missing_workshop_row),
    ("物品 ID 重复", 1, "重复", case_dup_id),
    ("常量来源行号越界", 1, "超过文件行数", case_source_line_out_of_range),
    ("技能树成环", 1, "技能树存在环", case_tree_cycle),
    ("技能树归一化坐标不符", 1, "max(0,(refX-374)/2591)", case_tree_bad_normalized),
    ("容器没有掉落项", 1, "dropTable 不能为空", case_drop_table_empty),
    ("技能冷却填了文本", 1, "无法解析为数字", case_bad_number),
    ("第 1 行 key 被改名", 1, "禁止改 key", case_renamed_header),
    ("理智段权重全为 0", 1, "三段权重之和必须 > 0", case_zero_band_weight),
    ("UI 文案 ID 重复", 1, "重复", case_ui_dup_id),
    ("UI 文案 params 与占位符不符", 1, "与正文占位符个数", case_ui_params_mismatch),
    ("UI 文案正文为空", 1, "正文不能为空", case_ui_text_empty),
    ("UI 文案 ID 非小写点分", 1, "ID 格式非法", case_ui_bad_id),
    ("UI 文案花括号未闭合", 1, "未闭合的「{」", case_ui_unclosed_brace),
    ("UI 文案 enabled 非布尔", 1, "应为 TRUE / FALSE", case_ui_enabled_not_bool),
    ("UI 文案分类越界", 1, "枚举 UITextCategory 不允许", case_ui_bad_category),
    ("UI 文案占位符不连续", 1, "索引必须从 0 连续", case_ui_placeholder_gap),
]


def run_case(tmp_dir: Path, index: int, mutate) -> tuple[int, str]:
    path = tmp_dir / f"case_{index:02d}.xlsx"
    shutil.copyfile(XLSX, path)
    wb = load_workbook(path)
    mutate(wb)
    wb.save(path)

    buf_out, buf_err = io.StringIO(), io.StringIO()
    mod.ISSUES.clear()
    mod.WARNINGS.clear()
    with contextlib.redirect_stdout(buf_out), contextlib.redirect_stderr(buf_err):
        code = mod.main(["--check", "--workbook", str(path)])
    return code, buf_err.getvalue() + buf_out.getvalue()


def main(argv: list[str]) -> int:
    verbose = "-v" in argv or "--verbose" in argv
    if not XLSX.is_file():
        print(f"[FATAL] 找不到工作簿 {XLSX}", file=sys.stderr)
        return 2

    failures = 0
    tmp_dir = HERE / "_selftest_tmp"
    if tmp_dir.exists():
        shutil.rmtree(tmp_dir)
    tmp_dir.mkdir(parents=True)
    try:
        for index, (name, want_code, want_text, mutate) in enumerate(CASES, start=1):
            code, output = run_case(tmp_dir, index, mutate)
            ok = code == want_code and (want_text is None or want_text in output)
            mark = "PASS" if ok else "FAIL"
            if not ok:
                failures += 1
            print(f"[{mark}] {index:02d}. {name}  退出码={code}（期望 {want_code}）")
            if not ok or verbose:
                detail = [ln for ln in output.splitlines() if ln.strip().startswith(("✗", "! [", "["))
                          and "INFO" not in ln]
                for ln in detail[:6]:
                    print(f"        {ln.strip()}")
    finally:
        shutil.rmtree(tmp_dir, ignore_errors=True)

    total = len(CASES)
    print(f"\n自测结果：{total - failures}/{total} 通过")
    return 0 if failures == 0 else 1


if __name__ == "__main__":
    try:
        raise SystemExit(main(sys.argv[1:]))
    except SystemExit:
        raise
