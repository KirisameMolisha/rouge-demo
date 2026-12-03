#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Rouge 配置表 -> JSON 导出器（M6 Wave 1）。

流程：
  1) 读取 Config/Rouge_Config.xlsx（17 Sheet，三行表头）；
  2) 逐 Sheet 做「表头一致性 -> 类型解析 -> 枚举白名单 -> 引用 -> 范围/语义」强校验；
  3) 校验通过后导出确定性 JSON（sort_keys=False / ensure_ascii=False / indent=2 / LF）
     到 Config/Generated/，并写 manifest.json（各表条数 + SHA256）。

用法：
  python excel_to_json.py              # 校验 + 导出
  python excel_to_json.py --check      # 只校验，不落盘
  python excel_to_json.py --verbose    # 额外打印每表前 2 行样例

退出码：0 成功；1 校验失败；2 环境/IO 错误。
"""

from __future__ import annotations

import hashlib
import json
import re
import sys
import traceback
from pathlib import Path

try:
    from openpyxl import load_workbook
except ImportError:  # pragma: no cover
    print("[FATAL] 缺少 openpyxl，请先用项目自带 Python 安装：pip install openpyxl", file=sys.stderr)
    raise SystemExit(2)

HERE = Path(__file__).resolve().parent
ROUGE = HERE.parent.parent if (HERE.parent.parent / "Assets").is_dir() else Path(r"B:\Unity\Rouge")
CONFIG = ROUGE / "Config"
XLSX = CONFIG / "Rouge_Config.xlsx"
OUT_DIR = CONFIG / "Generated"

sys.path.insert(0, str(HERE))
import config_schema as S  # noqa: E402

SCHEMA_VERSION = 1
TOL = 1e-6

# 14_UI文案：ID 必须是小写点分（至少两段），正文占位符最多 {0}..{3}。
UI_TEXT_ID_RE = re.compile(r"^[a-z][a-z0-9_]*(\.[a-z][a-z0-9_]*)+$")
UI_TEXT_MAX_PARAMS = 4

# --------------------------------------------------------------------------- #
# 问题收集
# --------------------------------------------------------------------------- #
ISSUES: list[tuple[str, int, str, str]] = []   # (sheet, line, column, message)
WARNINGS: list[tuple[str, int, str, str]] = []


def err(sheet: str, line: int, col: str, msg: str) -> None:
    ISSUES.append((sheet, line, col, msg))


def warn(sheet: str, line: int, col: str, msg: str) -> None:
    WARNINGS.append((sheet, line, col, msg))


# --------------------------------------------------------------------------- #
# 枚举白名单（来自 01_枚举对照 的单一源：config_schema.ENUMS）
# --------------------------------------------------------------------------- #
ENUM_MEMBERS: dict[str, list[str]] = {}
ENUM_BY_VALUE: dict[str, dict[int, str]] = {}
for _ename, _val, _member, _desc, _src in S.ENUMS:
    ENUM_MEMBERS.setdefault(_ename, [])
    if _member not in ENUM_MEMBERS[_ename]:
        ENUM_MEMBERS[_ename].append(_member)
    ENUM_BY_VALUE.setdefault(_ename, {})[_val] = _member


def enum_ok(enum_name: str, member: str) -> bool:
    return member in ENUM_MEMBERS.get(enum_name, [])


# --------------------------------------------------------------------------- #
# 类型解析
# --------------------------------------------------------------------------- #
class CellError(ValueError):
    """单元格解析失败；message 会带上 Sheet / 行 / 列。"""


def to_number(value) -> float | int:
    if isinstance(value, bool):
        raise CellError("填了布尔值，应为数字")
    if isinstance(value, (int, float)):
        return value
    if isinstance(value, str):
        s = value.strip().replace("，", ",")
        if not s:
            raise CellError("为空，应为数字")
        try:
            return int(s)
        except ValueError:
            pass
        try:
            return float(s)
        except ValueError:
            raise CellError(f"无法解析为数字（当前值 {value!r}）") from None
    raise CellError(f"无法解析为数字（当前值 {value!r}）")


def to_int(value) -> int:
    n = to_number(value)
    if isinstance(n, float):
        if abs(n - round(n)) > 1e-9:
            raise CellError(f"应为整数（当前值 {value!r}）")
        return int(round(n))
    return int(n)


def to_float(value) -> float:
    return float(to_number(value))


def to_bool(value) -> bool:
    if isinstance(value, bool):
        return value
    if isinstance(value, str):
        s = value.strip().upper()
        if s == "TRUE":
            return True
        if s == "FALSE":
            return False
    raise CellError(f"应为 TRUE / FALSE（当前值 {value!r}）")


def to_vector2(value) -> dict:
    if not isinstance(value, str):
        raise CellError(f"向量应写作 \"x,y\"（当前值 {value!r}）")
    parts = [p.strip() for p in value.replace("，", ",").split(",")]
    if len(parts) != 2 or not all(parts):
        raise CellError(f"向量应写作 \"x,y\"（当前值 {value!r}）")
    try:
        return {"x": float(parts[0]), "y": float(parts[1])}
    except ValueError:
        raise CellError(f"向量元素不是数字（当前值 {value!r}）") from None


def to_modifiers(value) -> list[dict]:
    if not isinstance(value, str):
        raise CellError(f"加成应写作 kind|flat|percent（当前值 {value!r}）")
    out: list[dict] = []
    for chunk in value.split(";"):
        chunk = chunk.strip()
        if not chunk:
            continue
        parts = [p.strip() for p in chunk.split("|")]
        if len(parts) != 3:
            raise CellError(f"加成段 {chunk!r} 应写作 kind|flat|percent")
        kind = parts[0]
        if not enum_ok("BuildStatKind", kind):
            raise CellError(f"加成类型 {kind!r} 不在 BuildStatKind 白名单（{'/'.join(ENUM_MEMBERS['BuildStatKind'])}）")
        try:
            flat = float(parts[1])
        except ValueError:
            raise CellError(f"加成段 {chunk!r} 的 flat 不是数字") from None
        try:
            percent = float(parts[2])
        except ValueError:
            raise CellError(f"加成段 {chunk!r} 的 percent 不是数字") from None
        out.append({"kind": kind, "flat": flat, "percent": percent})
    return out


def is_blank(value) -> bool:
    return value is None or (isinstance(value, str) and not value.strip())


def parse_cell(value, ctype: str, key: str, nullable: bool):
    """按表头类型把单元格值转成 JSON 友好的 Python 值。

    空值语义：string → ""；modifiers → []；其余必填列报错；
    标记了 |null（或 nullable=True）的列一律出 None。
    """
    base = ctype
    if base.endswith("|null"):
        base = base[: -len("|null")]
        nullable = True
    blank = is_blank(value)

    if base == "string":
        if blank:
            return None if nullable else ""
        return str(value)
    if base == "modifiers":
        if blank:
            return None if nullable else []
        return to_modifiers(value)
    if base == "raw":
        if blank:
            if nullable:
                return None
            raise CellError("不能为空")
        return value
    if blank:
        if nullable:
            return None
        raise CellError("不能为空")
    if base in ("int", "order"):
        return to_int(value)
    if base == "float":
        return to_float(value)
    if base == "bool":
        return to_bool(value)
    if base == "vector2":
        return to_vector2(value)
    if base.startswith("enum:"):
        name = base.split(":", 1)[1]
        member = str(value).strip()
        if not enum_ok(name, member):
            raise CellError(f"枚举 {name} 不允许 {member!r}（白名单：{'/'.join(ENUM_MEMBERS.get(name, []))}）")
        return member
    if base.startswith("ref:"):
        return str(value).strip()
    raise CellError(f"未知类型记号 {ctype!r}")


REQUIRED_STRINGS = {"id", "assetPath", "prefabPath", "poolAssetPath", "enemyId",
                    "displayName", "poolId", "upgradeId"}


class Row:
    __slots__ = ("sheet", "line", "data")

    def __init__(self, sheet: str, line: int, data: dict):
        self.sheet = sheet
        self.line = line
        self.data = data

    def get(self, key, default=None):
        return self.data.get(key, default)

    def __repr__(self) -> str:  # pragma: no cover
        return f"Row({self.sheet}#{self.line})"


# --------------------------------------------------------------------------- #
# 读取 + 表头校验
# --------------------------------------------------------------------------- #
def check_header(ws, cols, sheet: str) -> None:
    for idx, col in enumerate(cols, start=1):
        k = ws.cell(row=1, column=idx).value
        d = ws.cell(row=2, column=idx).value
        t = ws.cell(row=3, column=idx).value
        if is_blank(k):
            err(sheet, 1, col["key"], f"第 {idx} 列表头为空，应为 key={col['key']!r}")
        elif str(k).strip() != col["key"]:
            err(sheet, 1, col["key"], f"第 {idx} 列表头为 {str(k).strip()!r}，契约要求 {col['key']!r}（禁止改 key / 改列序）")
        if is_blank(d):
            err(sheet, 2, col["key"], "第 2 行中文说明不能为空")
        if is_blank(t):
            err(sheet, 3, col["key"], f"第 3 行类型不能为空，应为 {col['type']!r}")
        elif str(t).strip() != col["type"]:
            err(sheet, 3, col["key"], f"第 3 行类型为 {str(t).strip()!r}，契约要求 {col['type']!r}")

    if ws.max_column > len(cols):
        for line in (1, 2, 3):
            for extra in range(len(cols) + 1, ws.max_column + 1):
                if not is_blank(ws.cell(row=line, column=extra).value):
                    err(sheet, line, f"第{extra}列",
                        f"超出列定义的额外表头（本表只允许 {len(cols)} 列）")


def load_sheet(ws, cols, sheet: str) -> list[Row]:
    rows: list[Row] = []
    blank_before = False
    for line in range(4, ws.max_row + 1):
        raw = [ws.cell(row=line, column=i + 1).value for i in range(len(cols))]
        if all(is_blank(v) for v in raw):
            blank_before = bool(rows)
            continue
        if blank_before:
            err(sheet, line, cols[0]["key"], "数据区中间存在空行（请删除空行后重试）")
            blank_before = False
        data: dict = {}
        bad = False
        for col, value in zip(cols, raw):
            nullable = col["type"].endswith("|null") or bool(col.get("nullable"))
            if col["type"] == "string" and col["key"] in REQUIRED_STRINGS and is_blank(value):
                err(sheet, line, col["key"], "不能为空")
                bad = True
                continue
            try:
                data[col["key"]] = parse_cell(value, col["type"], col["key"], nullable)
            except CellError as exc:
                err(sheet, line, col["key"], str(exc))
                data[col["key"]] = None
                bad = True
        if bad:
            continue
        rows.append(Row(sheet, line, data))
    if not rows:
        err(sheet, 4, cols[0]["key"], "没有任何数据行")
    return rows


# --------------------------------------------------------------------------- #
# 通用校验
# --------------------------------------------------------------------------- #
def check_unique(rows: list[Row], key: str, sheet: str) -> None:
    seen: dict[str, int] = {}
    for r in rows:
        v = r.get(key)
        if is_blank(v):
            err(sheet, r.line, key, "不能为空")
            continue
        if v in seen:
            err(sheet, r.line, key, f"与第 {seen[v]} 行重复（值 {v!r}）")
        else:
            seen[v] = r.line


def check_order(rows: list[Row], key: str, sheet: str, subset=None) -> None:
    items = [r for r in rows if (subset is None or subset(r))]
    values = []
    for r in items:
        v = r.get(key)
        if not isinstance(v, int):
            err(sheet, r.line, key, f"必须为整数（当前值 {v!r}）")
            continue
        values.append((v, r.line))
    if not values:
        return
    values.sort()
    expect = 1
    for v, line in values:
        if v != expect:
            if v < expect:
                err(sheet, line, key, f"顺序值 {v} 重复或回退（期望 {expect}）")
            else:
                err(sheet, line, key, f"顺序值不连续：期望 {expect}，实际 {v}")
            expect = v + 1
        else:
            expect += 1


def check_refs(rows: list[Row], cols, sheet: str, tables: dict[str, list[Row]]) -> None:
    for col in cols:
        target = col.get("ref")
        if not target:
            continue
        ref_sheet, ref_key = target
        nullable = col["type"].endswith("|null") or bool(col.get("nullable"))
        pool = tables.get(ref_sheet, [])
        allowed = {r.get(ref_key) for r in pool if not is_blank(r.get(ref_key))}
        for r in rows:
            v = r.get(col["key"])
            if is_blank(v):
                if not nullable:
                    err(sheet, r.line, col["key"], "不能为空（引用列）")
                continue
            if v not in allowed:
                err(sheet, r.line, col["key"],
                    f"引用目标不存在：{ref_sheet}.{ref_key} 中没有 {v!r}")


def numeric_range(rows: list[Row], sheet: str, key: str, lo=None, hi=None, label: str = "",
                  subset=None) -> None:
    for r in rows:
        if subset is not None and not subset(r):
            continue
        v = r.get(key)
        if not isinstance(v, (int, float)) or isinstance(v, bool):
            continue
        if lo is not None and v < lo - TOL:
            err(sheet, r.line, key, f"{label or key} 应 >= {lo}（当前 {v}）")
        if hi is not None and v > hi + TOL:
            err(sheet, r.line, key, f"{label or key} 应 <= {hi}（当前 {v}）")


# --------------------------------------------------------------------------- #
# 各表语义校验
# --------------------------------------------------------------------------- #
def validate_items(rows, tables):
    sheet = S.SHEET_ITEM
    check_unique(rows, "id", sheet)
    check_unique(rows, "assetPath", sheet)
    for r in rows:
        numeric_range([r], sheet, "slotSize", 1, 3)
        numeric_range([r], sheet, "maxStack", 1, 999)
        numeric_range([r], sheet, "weight", 0, 1000)
        numeric_range([r], sheet, "baseValue", 0, 10_000_000)
        numeric_range([r], sheet, "effectValue", 0, 10_000_000)
        numeric_range([r], sheet, "buildLevel", 1, 99)
        numeric_range([r], sheet, "buildMaxLevel", 1, 99)
        level, max_level = r.get("buildLevel"), r.get("buildMaxLevel")
        if isinstance(level, int) and isinstance(max_level, int) and level > max_level:
            err(sheet, r.line, "buildLevel", f"等级 {level} 大于上限 {max_level}")
        family = (r.get("buildFamily") or "").strip()
        category = r.get("category")
        if category == "BuildProp" and not family:
            err(sheet, r.line, "buildFamily", "BuildProp 必须填写 buildFamily")
        if family and category != "BuildProp":
            err(sheet, r.line, "category", f"有 buildFamily 的物品分类应为 BuildProp（当前 {category}）")
        if r.get("inBuildCatalog") and not family:
            err(sheet, r.line, "inBuildCatalog", "登记进 BuildCatalog 的物品必须有 buildFamily")
        if r.get("effectType") == "None" and r.get("effectValue"):
            warn(sheet, r.line, "effectValue", "effectType=None 但 effectValue 非 0")
        # BuildCatalog 口径：登记项必然是 BuildProp 家族件，反之 BuildProp 必须登记
        if bool(r.get("inBuildCatalog")) != (category == "BuildProp"):
            err(sheet, r.line, "inBuildCatalog",
                f"应为 {'TRUE' if category == 'BuildProp' else 'FALSE'}（口径：inBuildCatalog == (category == BuildProp)）")

    # BuildFamily 与 BuildCatalog 一致性
    families: dict[str, list[Row]] = {}
    for r in rows:
        fam = (r.get("buildFamily") or "").strip()
        if fam:
            families.setdefault(fam, []).append(r)
    catalog_families = {(r.get("buildFamily") or "").strip() for r in rows if r.get("inBuildCatalog")}
    for fam, group in families.items():
        if fam not in catalog_families:
            for r in group:
                err(sheet, r.line, "buildFamily", f"家族 {fam!r} 没有任何成员登记在 BuildCatalog.builds 中")
            continue
        if not any(r.get("buildLevel") == 1 for r in group):
            for r in group:
                err(sheet, r.line, "buildLevel", f"家族 {fam!r} 缺少 1 级基础件")
        max_levels = {r.get("buildMaxLevel") for r in group}
        if len(max_levels) > 1:
            for r in group:
                err(sheet, r.line, "buildMaxLevel", f"家族 {fam!r} 的 buildMaxLevel 不一致：{sorted(max_levels)}")


def validate_skills(rows, tables):
    sheet = S.SHEET_SKILL
    check_unique(rows, "id", sheet)
    check_unique(rows, "assetPath", sheet)
    for r in rows:
        numeric_range([r], sheet, "cooldown", 0.01, 3600)
        numeric_range([r], sheet, "clipDuration", 0.01, 60)
        numeric_range([r], sheet, "hitTimeRatio", 0, 1)
        numeric_range([r], sheet, "damageMultiplier", 0, 100)
        numeric_range([r], sheet, "knockbackForce", 0, 1000)
        numeric_range([r], sheet, "hitRange", 0, 200)
        numeric_range([r], sheet, "hitAngle", 0, 360)
        numeric_range([r], sheet, "hitOffset", -50, 50)
        numeric_range([r], sheet, "sweepDegrees", 0, 360)
        numeric_range([r], sheet, "dashDistance", 0, 200)
        numeric_range([r], sheet, "dashStartNormalized", 0, 1)
        numeric_range([r], sheet, "dashEndNormalized", 0, 1)
        numeric_range([r], sheet, "healMaxHpPercent", 0, 1)
        size = r.get("hitBoxSize") or {}
        for axis in ("x", "y"):
            v = size.get(axis)
            if isinstance(v, (int, float)) and v <= 0:
                err(sheet, r.line, "hitBoxSize", f"{axis} 必须 > 0（当前 {v}）")
        if r.get("hitShape") == "Sector" and not r.get("hitRange"):
            err(sheet, r.line, "hitRange", "Sector 判定必须填 hitRange")
        if r.get("hitShape") == "Box" and not r.get("hitBoxSize"):
            err(sheet, r.line, "hitBoxSize", "Box 判定必须填 hitBoxSize")
        if r.get("hasDash"):
            if not r.get("dashDistance"):
                err(sheet, r.line, "dashDistance", "hasDash=TRUE 时位移距离必须 > 0")
            if not r.get("dashSpeed"):
                err(sheet, r.line, "dashSpeed", "hasDash=TRUE 时位移速度必须 > 0")
            start, end = r.get("dashStartNormalized"), r.get("dashEndNormalized")
            if isinstance(start, (int, float)) and isinstance(end, (int, float)) and start >= end:
                err(sheet, r.line, "dashEndNormalized", f"位移终点 {end} 必须大于起点 {start}")
        if not r.get("skillTag"):
            err(sheet, r.line, "skillTag", "技能标签不能为空（腐化词条按标签匹配）")


def validate_blessings(rows, tables):
    sheet = S.SHEET_BLESSING
    check_unique(rows, "id", sheet)
    check_unique(rows, "assetPath", sheet)
    for r in rows:
        numeric_range([r], sheet, "corruptionGain", 0, 1000)
        if r.get("rarity") == "Epic" and r.get("isEvilPantheon"):
            pass  # 允许：深渊赐福本身就是 Epic + 邪恶万神殿
        if not r.get("modifiers") and not r.get("isEvilPantheon"):
            warn(sheet, r.line, "modifiers", "普通赐福没有任何属性加成")


def validate_affixes(rows, tables):
    sheet = S.SHEET_AFFIX
    check_unique(rows, "id", sheet)
    check_unique(rows, "assetPath", sheet)
    check_order(rows, "poolOrder", sheet)
    for r in rows:
        numeric_range([r], sheet, "cooldownMultiplier", 0.01, 10)
        numeric_range([r], sheet, "damageMultiplierBonus", -1, 10)
        numeric_range([r], sheet, "hitRangeBonus", -100, 100)
        numeric_range([r], sheet, "hitAngleBonus", -360, 360)
        numeric_range([r], sheet, "corruptionCost", 1, 100)


def validate_mutations(rows, tables):
    sheet = S.SHEET_MUTATION
    check_unique(rows, "id", sheet)
    check_unique(rows, "assetPath", sheet)
    check_order(rows, "poolOrder", sheet)
    for r in rows:
        numeric_range([r], sheet, "magnitude", 0.0001, 10)
        numeric_range([r], sheet, "durationSeconds", 0, 3600)
        numeric_range([r], sheet, "maxStacks", 1, 99)
        numeric_range([r], sheet, "windowSeconds", 0, 3600)
        numeric_range([r], sheet, "corruptionPerStack", 0, 100)
        numeric_range([r], sheet, "sanityCostPerCast", 0, 100)


def validate_loot(rows, tables):
    sheet = S.SHEET_LOOT
    check_unique(rows, "id", sheet)
    check_unique(rows, "assetPath", sheet)
    for r in rows:
        if not r.get("useTypeDefaultDuration"):
            numeric_range([r], sheet, "channelDuration", 0.01, 600)
        else:
            numeric_range([r], sheet, "channelDuration", 0, 600)
        if not r.get("useTypeDefaultRipple"):
            numeric_range([r], sheet, "rippleRadius", 0.01, 200)
        else:
            numeric_range([r], sheet, "rippleRadius", 0, 200)
        numeric_range([r], sheet, "rippleInterval", 0.05, 60)
        numeric_range([r], sheet, "burstRippleRadiusMultiplier", 0.01, 10)
        numeric_range([r], sheet, "breakHp", 1 if r.get("breakable") else 0, 1_000_000)
        numeric_range([r], sheet, "breakLootLossChance", 0, 1)
        numeric_range([r], sheet, "minRolls", 1, 100)
        numeric_range([r], sheet, "maxRolls", 1, 100)
        numeric_range([r], sheet, "maxStackPerItem", 1, 9999)
        numeric_range([r], sheet, "sanityRevealThreshold", 0, 100)
        numeric_range([r], sheet, "interactRange", 0.01, 50)
        lo, hi = r.get("minRolls"), r.get("maxRolls")
        if isinstance(lo, int) and isinstance(hi, int) and lo > hi:
            err(sheet, r.line, "maxRolls", f"最大抽取 {hi} 小于最小抽取 {lo}")
        if r.get("requireSanityForInteraction") and not r.get("sanityRevealThreshold"):
            warn(sheet, r.line, "sanityRevealThreshold", "要求理智才能交互，但显形阈值为 0")

    drops = tables.get(S.SHEET_LOOT_DROP, [])
    seen_pair: dict[tuple, int] = {}
    for d in drops:
        pair = (d.get("assetPath"), d.get("itemId"))
        if pair in seen_pair:
            err(S.SHEET_LOOT_DROP, d.line, "itemId",
                f"同一容器内重复掉落项（首次出现在第 {seen_pair[pair]} 行）")
        else:
            seen_pair[pair] = d.line
    by_asset: dict[str, list[Row]] = {}
    for d in drops:
        by_asset.setdefault(d.get("assetPath"), []).append(d)
    for r in rows:
        group = by_asset.get(r.get("assetPath"))
        if not group:
            err(sheet, r.line, "assetPath", "07b_掉落明细 中没有该容器的掉落项（dropTable 不能为空）")
            continue
        for d in group:
            if d.get("containerId") != r.get("id"):
                err(S.SHEET_LOOT_DROP, d.line, "containerId",
                    f"与 assetPath 对应的容器 ID 不一致（07 中为 {r.get('id')!r}）")
        for d in group:
            numeric_range([d], S.SHEET_LOOT_DROP, "weight", 0.0001, 10_000)
            numeric_range([d], S.SHEET_LOOT_DROP, "minCount", 1, 9999)
            numeric_range([d], S.SHEET_LOOT_DROP, "maxCount", 1, 9999)
            lo, hi = d.get("minCount"), d.get("maxCount")
            if isinstance(lo, int) and isinstance(hi, int) and lo > hi:
                err(S.SHEET_LOOT_DROP, d.line, "maxCount", f"最大数量 {hi} 小于最小数量 {lo}")
            if isinstance(hi, int) and hi > r.get("maxStackPerItem", 9999):
                err(S.SHEET_LOOT_DROP, d.line, "maxCount",
                    f"单次产出 {hi} 超过容器的 maxStackPerItem {r.get('maxStackPerItem')}")


WORKSHOP_REQUIRED = {"max_hp", "sell_bonus", "bag_expansion", "quick_slot_expansion"}


def validate_hub(rows, tables):
    sheet = S.SHEET_HUB
    if len(rows) != 1:
        err(sheet, 4, "id", f"本表必须且只能有 1 行（当前 {len(rows)} 行）")
    check_unique(rows, "id", sheet)
    check_unique(rows, "assetPath", sheet)
    for r in rows:
        numeric_range([r], sheet, "initialSupplies", 0, 10_000_000)
        numeric_range([r], sheet, "sellPriceRatio", 0, 10)
        numeric_range([r], sheet, "buyPriceRatio", 0, 10)
        numeric_range([r], sheet, "recruitCost", 0, 1_000_000)
        numeric_range([r], sheet, "sanatoriumCost", 0, 1_000_000)
        numeric_range([r], sheet, "sanatoriumDurationRuns", 1, 99)
        numeric_range([r], sheet, "sanatoriumSanityGain", 0, 100)
        numeric_range([r], sheet, "sanatoriumCorruptionReduce", 0, 100)
        numeric_range([r], sheet, "debtRepayRatio", 0, 1)

    shop_sheet = S.SHEET_WORKSHOP
    shop = tables.get(shop_sheet, [])
    if len(shop) != 4:
        err(shop_sheet, 4, "upgradeId", f"必须为 4 行（max_hp / sell_bonus / bag_expansion / quick_slot_expansion），当前 {len(shop)} 行")
    ids = [r.get("upgradeId") for r in shop]
    for want in sorted(WORKSHOP_REQUIRED):
        if want not in ids:
            err(shop_sheet, 4, "upgradeId", f"缺少必需的强化行 {want!r}")
    for extra in ids:
        if extra not in WORKSHOP_REQUIRED:
            err(shop_sheet, 4, "upgradeId", f"出现规划外的强化行 {extra!r}")
    seen: dict[tuple, int] = {}
    for r in shop:
        pair = (r.get("hubId"), r.get("upgradeId"))
        if pair in seen:
            err(shop_sheet, r.line, "upgradeId", f"与第 {seen[pair]} 行重复")
        else:
            seen[pair] = r.line
        numeric_range([r], shop_sheet, "maxLevel", 1, 99)
        numeric_range([r], shop_sheet, "baseCost", 0, 10_000_000)
        numeric_range([r], shop_sheet, "costIncreasePerLevel", 0, 10_000_000)
        numeric_range([r], shop_sheet, "valuePerLevel", 0, 1_000_000)
        if r.get("isPlaceholderDisabled") and not (r.get("disabledReason") or "").strip():
            err(shop_sheet, r.line, "disabledReason", "占位未开放的强化必须填写 disabledReason")


def validate_inventory(rows, tables):
    sheet = S.SHEET_INVENTORY
    if len(rows) != 1:
        err(sheet, 4, "id", f"本表必须且只能有 1 行（当前 {len(rows)} 行）")
    check_unique(rows, "id", sheet)
    check_unique(rows, "assetPath", sheet)
    for r in rows:
        numeric_range([r], sheet, "mainCapacity", 1, 12)
        numeric_range([r], sheet, "safeSlotCount", 0, 12)
        numeric_range([r], sheet, "quickSlotCount", 0, 12)
        numeric_range([r], sheet, "maxWeight", 0.01, 10_000)
        numeric_range([r], sheet, "overweightRatio", 0, 1)
        numeric_range([r], sheet, "overweightSpeedMultiplier", 0, 1)
        cap, safe = r.get("mainCapacity"), r.get("safeSlotCount")
        if isinstance(cap, int) and isinstance(safe, int) and safe > cap:
            err(sheet, r.line, "safeSlotCount", f"安全格 {safe} 超过主背包格数 {cap}")


def validate_enemies(rows, tables):
    sheet = S.SHEET_ENEMY
    check_unique(rows, "enemyId", sheet)
    check_unique(rows, "prefabPath", sheet)
    for r in rows:
        prefab = r.get("prefabPath") or ""
        if not (ROUGE / prefab.replace("\\", "/")).is_file():
            err(sheet, r.line, "prefabPath", f"文件不存在：{prefab}")
        numeric_range([r], sheet, "maxHp", 1, 1_000_000)
        numeric_range([r], sheet, "damage", 0, 100_000)
        numeric_range([r], sheet, "moveSpeed", 0.01, 100)
        for key in ("detectRange", "attackRange", "patrolRadius", "leashDistance"):
            numeric_range([r], sheet, key, 0, 500)
        for key in ("attackCooldown", "attackWindup", "attackRecovery", "pathRefreshInterval"):
            numeric_range([r], sheet, key, 0.01, 120)
        for key in ("hurtDuration", "idleDuration", "patrolDuration", "investigateDuration",
                    "investigateLookDuration", "chaseLoseSightDelay", "returnHomeTimeout"):
            numeric_range([r], sheet, key, 0, 600)
        for key in ("investigateArriveRadius", "waypointArriveRadius"):
            numeric_range([r], sheet, key, 0.01, 20)
        for key in ("investigateSpeedMultiplier", "returnHomeSpeedMultiplier"):
            numeric_range([r], sheet, key, 0.01, 10)
        numeric_range([r], sheet, "killCorruptionDelta", 0, 1000)
        if r.get("maxHp", 0) and r.get("attackRange", 0) > r.get("detectRange", 0):
            err(sheet, r.line, "attackRange", f"攻击距离 {r.get('attackRange')} 超过侦测半径 {r.get('detectRange')}")


def validate_tree(rows, tables):
    sheet = S.SHEET_TREE
    check_unique(rows, "id", sheet)
    check_order(rows, "order", sheet)
    by_id = {r.get("id"): r for r in rows}
    for r in rows:
        node_id = r.get("id") or ""
        if not node_id.startswith("u"):
            err(sheet, r.line, "id", f"节点 ID 必须以 u 前缀（当前 {node_id!r}）")
        numeric_range([r], sheet, "pointCost", 0, 10)
        numeric_range([r], sheet, "referenceX", 0, 100_000)
        numeric_range([r], sheet, "referenceY", 0, 100_000)

        ref_x, ref_y = r.get("referenceX"), r.get("referenceY")
        nx, ny = r.get("normalizedX"), r.get("normalizedY")
        if isinstance(ref_x, (int, float)) and isinstance(nx, (int, float)):
            expect = max(0.0, (ref_x - 374.0) / 2591.0)
            if abs(nx - expect) > 1e-5:
                err(sheet, r.line, "normalizedX", f"应为 max(0,(refX-374)/2591) = {expect:.6f}（当前 {nx}）")
        if isinstance(ref_y, (int, float)) and isinstance(ny, (int, float)):
            expect = max(0.0, (ref_y - 524.0) / 2527.0)
            if abs(ny - expect) > 1e-5:
                err(sheet, r.line, "normalizedY", f"应为 max(0,(refY-524)/2527) = {expect:.6f}（当前 {ny}）")

        ntype = r.get("nodeType")
        if ntype == "SkillUnlock":
            if not r.get("skillId"):
                err(sheet, r.line, "skillId", "SkillUnlock 节点必须填 skillId")
            if not r.get("skillAssetPath"):
                err(sheet, r.line, "skillAssetPath", "SkillUnlock 节点必须填 skillAssetPath")
        else:
            if r.get("skillId") or r.get("skillAssetPath"):
                err(sheet, r.line, "skillId", f"{ntype} 节点不应填 skillId / skillAssetPath")
            if ntype == "StatBoost" and not r.get("modifiers"):
                err(sheet, r.line, "modifiers", "StatBoost 节点必须至少有一条属性加成")
            if ntype in ("Root", "Placeholder") and r.get("modifiers"):
                err(sheet, r.line, "modifiers", f"{ntype} 节点不应带属性加成")
            if ntype in ("Root", "Placeholder") and r.get("pointCost"):
                err(sheet, r.line, "pointCost", f"{ntype} 节点 pointCost 必须为 0（当前 {r.get('pointCost')}）")

        prereqs = [r.get(k) for k in ("prereq1", "prereq2", "prereq3") if r.get(k)]
        if len(set(prereqs)) != len(prereqs):
            err(sheet, r.line, "prereq1", f"前置节点重复：{prereqs}")
        for p in prereqs:
            if p == node_id:
                err(sheet, r.line, "prereq1", "不能把自己设为前置")
            if p not in by_id:
                err(sheet, r.line, "prereq1", f"前置节点 {p!r} 不存在")
        if ntype == "Root" and prereqs:
            err(sheet, r.line, "prereq1", "Root 节点不能有前置")
        if ntype != "Root" and not prereqs:
            err(sheet, r.line, "prereq1", "非 Root 节点必须至少有一个前置")

    # 环检测
    color: dict[str, int] = {}

    def visit(node_id: str, path: list[str]) -> None:
        color[node_id] = 1
        row = by_id.get(node_id)
        if row is not None:
            for key in ("prereq1", "prereq2", "prereq3"):
                parent = row.get(key)
                if not parent or parent not in by_id:
                    continue
                if color.get(parent) == 1:
                    err(sheet, row.line, key, f"技能树存在环：{' -> '.join(path + [parent])}")
                elif color.get(parent, 0) == 0:
                    visit(parent, path + [parent])
        color[node_id] = 2

    for node_id in by_id:
        if color.get(node_id, 0) == 0:
            visit(node_id, [node_id])

    # 与 13_全局常量 的根节点一致
    consts = {c.get("id"): c.get("value") for c in tables.get(S.SHEET_CONST, [])}
    root_id = consts.get("skilltree.root_node_id")
    if root_id:
        root = by_id.get(root_id)
        if root is None:
            err(sheet, 4, "id", f"13_全局常量 指定的根节点 {root_id!r} 在 11_技能树节点 中不存在")
        elif root.get("nodeType") != "Root":
            err(sheet, root.line, "nodeType", f"根节点 {root_id} 的类型应为 Root（当前 {root.get('nodeType')}）")


def validate_pool(rows, tables):
    sheet = S.SHEET_BLESSING_POOL
    pool_ids = {r.get("poolId") for r in rows}
    if len(pool_ids) != 1:
        err(sheet, 4, "poolId", f"同一张表只能描述一个池（当前出现 {sorted(pool_ids)}）")
    pool_assets = {r.get("poolAssetPath") for r in rows}
    if len(pool_assets) != 1:
        err(sheet, 4, "poolAssetPath", f"同一张表只能描述一个池资产（当前出现 {sorted(pool_assets)}）")
    kinds = {r.get("rowKind") for r in rows}
    for want in ("blessing", "band"):
        if want not in kinds:
            err(sheet, 4, "rowKind", f"缺少 rowKind={want} 的行")
    if kinds - {"blessing", "band"}:
        err(sheet, 4, "rowKind", f"出现未知 rowKind：{sorted(kinds - {'blessing', 'band'})}")

    offers = {r.get("offerCount") for r in rows if r.get("rowKind") == "blessing"}
    caps = {r.get("maxOffersPerRun") for r in rows if r.get("rowKind") == "blessing"}
    if len(offers) > 1:
        err(sheet, 4, "offerCount", f"offerCount 必须全表一致（当前 {sorted(offers)}）")
    if len(caps) > 1:
        err(sheet, 4, "maxOffersPerRun", f"maxOffersPerRun 必须全表一致（当前 {sorted(caps)}）")
    for v in offers:
        if not isinstance(v, int) or v < 1:
            err(sheet, 4, "offerCount", f"offerCount 应 >= 1（当前 {v}）")
    for v in caps:
        if not isinstance(v, int) or v < 1:
            err(sheet, 4, "maxOffersPerRun", f"maxOffersPerRun 应 >= 1（当前 {v}）")
    if offers and caps and min(caps) < min(offers):
        err(sheet, 4, "maxOffersPerRun", f"单局抽取上限 {min(caps)} 小于单次抽取数 {min(offers)}")

    check_order(rows, "entryOrder", sheet, subset=lambda r: r.get("rowKind") == "blessing")

    band_rows = [r for r in rows if r.get("rowKind") == "band"]
    mins = []
    for r in band_rows:
        for key in ("entryOrder", "entryId"):
            if r.get(key) is not None:
                err(sheet, r.line, key, "band 行不应填 entryOrder / entryId")
        if r.get("minSanity") is None:
            err(sheet, r.line, "minSanity", "band 行必须填 minSanity")
        else:
            numeric_range([r], sheet, "minSanity", 0, 100)
            mins.append(r.get("minSanity"))
        total = 0.0
        for key in ("commonWeight", "rareWeight", "epicWeight"):
            v = r.get(key)
            if v is None:
                err(sheet, r.line, key, "band 行必须填权重")
            else:
                numeric_range([r], sheet, key, 0, 1000)
                total += float(v)
        if total <= 0:
            err(sheet, r.line, "commonWeight", "三段权重之和必须 > 0")
    if len(set(mins)) != len(mins):
        err(sheet, 4, "minSanity", f"理智段下限重复：{sorted(mins)}")
    if mins != sorted(mins, reverse=True):
        err(sheet, 4, "minSanity", f"理智段必须按下限从高到低排列（当前 {mins}）")
    for r in rows:
        if r.get("rowKind") == "blessing":
            for key in ("minSanity", "commonWeight", "rareWeight", "epicWeight"):
                if r.get(key) is not None:
                    err(sheet, r.line, key, "blessing 行不应填理智段权重")
            if r.get("entryId") is None:
                err(sheet, r.line, "entryId", "blessing 行必须填 entryId")


def validate_consts(rows, tables):
    sheet = S.SHEET_CONST
    check_unique(rows, "id", sheet)
    seen_ids = {r.get("id") for r in rows}
    for r in rows:
        cid = r.get("id") or ""
        if "." not in cid:
            warn(sheet, r.line, "id", f"常量 ID 建议使用「域.名称」形式（当前 {cid!r}）")
        vtype = r.get("valueType")
        raw = r.get("value")
        if vtype == "int":
            try:
                to_int(raw)
            except CellError as exc:
                err(sheet, r.line, "value", f"valueType=int 但值非法：{exc}")
        elif vtype == "float":
            try:
                to_float(raw)
            except CellError as exc:
                err(sheet, r.line, "value", f"valueType=float 但值非法：{exc}")
        elif vtype == "bool":
            try:
                to_bool(raw)
            except CellError as exc:
                err(sheet, r.line, "value", f"valueType=bool 但值非法：{exc}")
        elif vtype == "string":
            if raw is None:
                err(sheet, r.line, "value", "valueType=string 但值为空")
        numeric_range([r], sheet, "sourceLine", 1, 1_000_000)

        src = (r.get("sourceFile") or "").replace("\\", "/")
        if not src:
            err(sheet, r.line, "sourceFile", "来源脚本不能为空")
            continue
        path = ROUGE / src if src.startswith("Assets/") else ROUGE / "Assets" / src
        if not path.is_file():
            err(sheet, r.line, "sourceFile", f"来源脚本不存在：{src}")
            continue
        lines = path.read_text(encoding="utf-8", errors="ignore").splitlines()
        line_no = r.get("sourceLine")
        if isinstance(line_no, int) and not (1 <= line_no <= len(lines)):
            err(sheet, r.line, "sourceLine", f"行号 {line_no} 超过文件行数 {len(lines)}")
        elif isinstance(line_no, int):
            symbol = (r.get("sourceSymbol") or "").strip()
            if symbol and symbol not in lines[line_no - 1]:
                warn(sheet, r.line, "sourceSymbol",
                     f"第 {line_no} 行未出现符号 {symbol!r}（源文件可能已改动）")

    if "run.axis_min" in seen_ids and "run.axis_max" in seen_ids:
        vals = {r.get("id"): r.get("value") for r in rows}
        try:
            if int(float(vals["run.axis_min"])) >= int(float(vals["run.axis_max"])):
                err(sheet, 4, "value", "run.axis_min 必须小于 run.axis_max")
        except (TypeError, ValueError):
            pass


def scan_ui_placeholders(text: str) -> tuple[list[int], list[str]]:
    """扫描 UI 正文里的占位符，返回 (索引序列, 结构问题)。

    支持 {N} 与 {N:格式}（如 {0:0.0}）；{{ / }} 为字面花括号转义。
    只做语法扫描，索引连续性与 params 一致性由 validate_ui_texts 负责。
    """
    indices: list[int] = []
    problems: list[str] = []
    i, n = 0, len(text)
    while i < n:
        ch = text[i]
        if ch == "{":
            if text.startswith("{{", i):
                i += 2
                continue
            j = i + 1
            while j < n and text[j] not in "{}":
                j += 1
            if j >= n:
                problems.append("未闭合的「{」：占位符必须写成 {0}~{3}，字面花括号用 {{ }}")
                break
            if text[j] == "{":
                problems.append("占位符内出现嵌套「{」：占位符必须写成 {0}~{3}，字面花括号用 {{ }}")
                i = j
                continue
            body = text[i + 1:j]
            i = j + 1
            if not body:
                problems.append("出现空占位符「{}」：请在花括号内写 0..3 的索引")
                continue
            head = body.split(":", 1)[0]
            if not head.isdigit():
                problems.append(f"占位符「{{{body}}}」非法：只允许 {{N}} 或 {{N:格式}}（N 为 0..3）")
                continue
            indices.append(int(head))
        elif ch == "}":
            if text.startswith("}}", i):
                i += 2
                continue
            problems.append("未闭合的「}」：字面花括号请写 }}，占位符必须写完整的 {N}")
            i += 1
        else:
            i += 1
    return indices, problems


def validate_ui_texts(rows, tables):
    """14_UI文案：id 格式/唯一、正文非空、params 与占位符严格一致。"""
    sheet = S.SHEET_UI_TEXT
    check_unique(rows, "id", sheet)
    for r in rows:
        rid = r.get("id") or ""
        if not UI_TEXT_ID_RE.match(rid):
            err(sheet, r.line, "id",
                f"ID 格式非法（要求小写点分且至少两段，如 ui.hud.hp_format）：{rid!r}")

        text = r.get("text") or ""
        if not text.strip():
            err(sheet, r.line, "text", "正文不能为空")

        params = r.get("params")
        if isinstance(params, bool) or not isinstance(params, int):
            err(sheet, r.line, "params", f"params 必须是整数（当前 {params!r}）")
            params = None
        elif not 0 <= params <= UI_TEXT_MAX_PARAMS:
            err(sheet, r.line, "params",
                f"params 必须在 0..{UI_TEXT_MAX_PARAMS}（当前 {params}）")
            params = None

        indices, problems = scan_ui_placeholders(text)
        for problem in problems:
            err(sheet, r.line, "text", problem)
        if params is None or problems:
            continue

        if len(set(indices)) != len(indices):
            for dup in sorted({i for i in indices if indices.count(i) > 1}):
                err(sheet, r.line, "text", f"占位符 {{{dup}}} 重复出现（要求不重不漏）")
            continue

        expected = list(range(len(indices)))
        if sorted(indices) != expected:
            err(sheet, r.line, "text",
                f"占位符索引必须从 0 连续（当前 {sorted(indices)}，params={params}）")
        elif params != len(indices):
            err(sheet, r.line, "text",
                f"params={params} 与正文占位符个数 {len(indices)} 不一致"
                f"（正文应为 {{0}}..{{{params - 1}}}）")


def validate_enums_sheet(rows, tables):
    sheet = S.SHEET_ENUM
    seen: dict[tuple, int] = {}
    for r in rows:
        pair = (r.get("enumName"), r.get("value"))
        if pair in seen:
            err(sheet, r.line, "value", f"枚举 {pair[0]} 的取值 {pair[1]} 重复（首次在第 {seen[pair]} 行）")
        else:
            seen[pair] = r.line
        expect = ENUM_BY_VALUE.get(r.get("enumName"), {}).get(r.get("value"))
        if expect is None:
            err(sheet, r.line, "value", f"config_schema.ENUMS 中不存在 {r.get('enumName')}={r.get('value')}")
        elif expect != r.get("member"):
            err(sheet, r.line, "member", f"{r.get('enumName')}={r.get('value')} 的成员名应为 {expect!r}")
    # 表内实际用到的枚举类型必须全部登记
    used = set()
    for name, cols, _note, _exported in S.SHEETS:
        for col in cols:
            if col["type"].startswith("enum:"):
                used.add(col["type"].split(":", 1)[1])
    registered = {r.get("enumName") for r in rows}
    missing = sorted(used - registered)
    if missing:
        err(sheet, 4, "enumName", f"以下枚举类型未在 01_枚举对照 中登记：{missing}")


# --------------------------------------------------------------------------- #
# 产物构建
# --------------------------------------------------------------------------- #
NESTED_COLUMNS = {
    S.SHEET_LOOT: [dict(key="dropTable", type="array<dropEntry>",
                        desc="掉落明细（来自 07b_掉落明细，顺序即资产 dropTable 顺序）")],
    S.SHEET_HUB: [dict(key="workshopUpgrades", type="array<workshopUpgrade>",
                       desc="工作台强化（来自 08b_工作台，顺序即资产数组顺序）")],
}


def column_meta(cols, sheet: str) -> list[dict]:
    out = [dict(key=c["key"], type=c["type"], desc=c["desc"])
           for c in cols if c.get("export", True)]
    for extra in NESTED_COLUMNS.get(sheet, []):
        out.append(dict(extra))
    return out


def row_to_json(row: Row, cols) -> dict:
    return {c["key"]: row.get(c["key"]) for c in cols if c.get("export", True)}


def build_documents(tables: dict[str, list[Row]]) -> dict[str, dict]:
    docs: dict[str, dict] = {}

    for fname, sheet in S.EXPORTS.items():
        cols, _note, _exported = S.SHEET_BY_NAME[sheet]
        rows = tables[sheet]
        body = [row_to_json(r, cols) for r in rows]
        metadata: dict = {}

        if sheet == S.SHEET_LOOT:
            drops = tables.get(S.SHEET_LOOT_DROP, [])
            by_asset: dict[str, list[Row]] = {}
            for d in drops:
                by_asset.setdefault(d.get("assetPath"), []).append(d)
            for item, src in zip(body, rows):
                group = by_asset.get(src.get("assetPath"), [])
                item["dropTable"] = [
                    dict(order=i + 1,
                         itemId=d.get("itemId"),
                         weight=d.get("weight"),
                         minCount=d.get("minCount"),
                         maxCount=d.get("maxCount"))
                    for i, d in enumerate(group)
                ]

        if sheet == S.SHEET_HUB:
            shop = tables.get(S.SHEET_WORKSHOP, [])
            for item, src in zip(body, rows):
                group = [r for r in shop if r.get("hubId") == src.get("id")]
                item["workshopUpgrades"] = [
                    dict(order=i + 1,
                         upgradeId=r.get("upgradeId"),
                         displayName=r.get("displayName"),
                         description=r.get("description"),
                         maxLevel=r.get("maxLevel"),
                         baseCost=r.get("baseCost"),
                         costIncreasePerLevel=r.get("costIncreasePerLevel"),
                         valuePerLevel=r.get("valuePerLevel"),
                         isPlaceholderDisabled=r.get("isPlaceholderDisabled"),
                         disabledReason=r.get("disabledReason"))
                    for i, r in enumerate(group)
                ]
            metadata["workshopUpgradeCount"] = len(shop)

        if sheet == S.SHEET_BLESSING_POOL:
            blessing_rows = [r for r in rows if r.get("rowKind") == "blessing"]
            band_rows = [r for r in rows if r.get("rowKind") == "band"]
            metadata = dict(
                poolId=rows[0].get("poolId"),
                poolAssetPath=rows[0].get("poolAssetPath"),
                offerCount=blessing_rows[0].get("offerCount") if blessing_rows else None,
                maxOffersPerRun=blessing_rows[0].get("maxOffersPerRun") if blessing_rows else None,
                entryCount=len(blessing_rows),
                sanityBandCount=len(band_rows),
            )

        if sheet == S.SHEET_TREE:
            consts = {c.get("id"): c.get("value") for c in tables.get(S.SHEET_CONST, [])}
            for key, value in consts.items():
                if key.startswith("skilltree."):
                    value = cast_const(value, next(c for c in tables[S.SHEET_CONST]
                                                   if c.get("id") == key).get("valueType"))
                    metadata[key.split(".", 1)[1]] = value
            metadata["nodeCount"] = len(rows)
            metadata["edgeCount"] = sum(
                1 for r in rows for k in ("prereq1", "prereq2", "prereq3") if r.get(k))

        if sheet == S.SHEET_CONST:
            by_type: dict[str, int] = {}
            for r in rows:
                by_type[r.get("valueType")] = by_type.get(r.get("valueType"), 0) + 1
            metadata["byValueType"] = by_type

        if sheet == S.SHEET_UI_TEXT:
            counts = {m: 0 for m in ENUM_MEMBERS.get("UITextCategory", [])}
            for r in rows:
                cat = r.get("category")
                if cat in counts:
                    counts[cat] += 1
            metadata["entryCount"] = len(rows)
            metadata["enabledCount"] = sum(1 for r in rows if r.get("enabled"))
            metadata["categoryCounts"] = counts

        docs[fname] = dict(
            table=sheet,
            source=f"Rouge_Config.xlsx#{sheet}",
            schemaVersion=SCHEMA_VERSION,
            rowCount=len(rows),
            metadata=metadata,
            columns=column_meta(cols, sheet),
            rows=body,
        )
    return docs


def cast_const(value, vtype: str):
    if vtype == "int":
        return to_int(value)
    if vtype == "float":
        return to_float(value)
    if vtype == "bool":
        return to_bool(value)
    return str(value)


def dumps(obj) -> str:
    return json.dumps(obj, ensure_ascii=False, indent=2, sort_keys=False) + "\n"


def sha256_bytes(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def workbook_label(path: Path) -> str:
    """manifest 里记录稳定、可读的工程内相对路径。"""
    try:
        return path.resolve().relative_to(ROUGE).as_posix()
    except ValueError:
        return str(path)


def write_outputs(docs: dict[str, dict], out_dir: Path, wb_path: Path) -> list[dict]:
    out_dir.mkdir(parents=True, exist_ok=True)
    entries = []
    for fname in S.EXPORTS:
        payload = dumps(docs[fname]).encode("utf-8")
        path = out_dir / fname
        path.write_bytes(payload)
        entries.append(dict(file=fname, sheet=docs[fname]["table"],
                            rowCount=docs[fname]["rowCount"],
                            sha256=sha256_bytes(payload), bytes=len(payload)))
    manifest = dict(
        generator="Config/tools/excel_to_json.py",
        schemaModule="Config/tools/config_schema.py",
        schemaVersion=SCHEMA_VERSION,
        workbook=workbook_label(wb_path),
        workbookSha256=sha256_bytes(wb_path.read_bytes()),
        jsonFormat=dict(sort_keys=False, ensure_ascii=False, indent=2, newline="LF"),
        tableCount=len(entries),
        totalRows=sum(e["rowCount"] for e in entries),
        tables=entries,
    )
    payload = dumps(manifest).encode("utf-8")
    (out_dir / "manifest.json").write_bytes(payload)
    return entries


# --------------------------------------------------------------------------- #
# 主流程
# --------------------------------------------------------------------------- #
VALIDATORS = {
    S.SHEET_ITEM: validate_items,
    S.SHEET_SKILL: validate_skills,
    S.SHEET_BLESSING: validate_blessings,
    S.SHEET_AFFIX: validate_affixes,
    S.SHEET_MUTATION: validate_mutations,
    S.SHEET_LOOT: validate_loot,
    S.SHEET_HUB: validate_hub,
    S.SHEET_INVENTORY: validate_inventory,
    S.SHEET_ENEMY: validate_enemies,
    S.SHEET_TREE: validate_tree,
    S.SHEET_BLESSING_POOL: validate_pool,
    S.SHEET_CONST: validate_consts,
    S.SHEET_UI_TEXT: validate_ui_texts,
    S.SHEET_ENUM: validate_enums_sheet,
}


def print_issues(title: str, items, prefix: str) -> None:
    if not items:
        return
    print(f"\n{title}（{len(items)} 处）：", file=sys.stderr)
    for sheet, line, col, msg in items:
        print(f"  {prefix} [{sheet}] 第 {line} 行 列「{col}」: {msg}", file=sys.stderr)


def main(argv: list[str]) -> int:
    check_only = "--check" in argv
    verbose = "--verbose" in argv
    wb_path = XLSX
    out_dir = OUT_DIR
    for i, arg in enumerate(argv):
        if arg == "--workbook" and i + 1 < len(argv):
            wb_path = Path(argv[i + 1]).resolve()
        elif arg == "--out" and i + 1 < len(argv):
            out_dir = Path(argv[i + 1]).resolve()

    if not wb_path.is_file():
        print(f"[FATAL] 找不到工作簿：{wb_path}", file=sys.stderr)
        return 2

    print(f"[INFO] 工作簿 : {wb_path}")
    print(f"[INFO] 输出目录: {out_dir}")
    wb = load_workbook(wb_path, data_only=False)

    expected = [name for name, _c, _n, _e in S.SHEETS]
    missing = [n for n in expected if n not in wb.sheetnames]
    extra = [n for n in wb.sheetnames if n not in expected]
    if missing:
        err("workbook", 1, "sheet", f"缺少 Sheet：{missing}")
    if extra:
        err("workbook", 1, "sheet", f"存在规划外的 Sheet：{extra}")
    if missing:
        print_issues("【结构错误】", ISSUES, "✗")
        return 1

    tables: dict[str, list[Row]] = {}
    for sheet, cols, _note, _exported in S.SHEETS:
        ws = wb[sheet]
        check_header(ws, cols, sheet)
        tables[sheet] = load_sheet(ws, cols, sheet)

    # 通用：主键唯一 + 引用完整
    UNIQUE_KEY = {
        S.SHEET_ITEM: "id", S.SHEET_SKILL: "id", S.SHEET_BLESSING: "id",
        S.SHEET_AFFIX: "id", S.SHEET_MUTATION: "id", S.SHEET_LOOT: "id",
        S.SHEET_HUB: "id", S.SHEET_INVENTORY: "id", S.SHEET_ENEMY: "enemyId",
        S.SHEET_TREE: "id", S.SHEET_CONST: "id", S.SHEET_UI_TEXT: "id",
    }
    for sheet, key in UNIQUE_KEY.items():
        check_unique(tables[sheet], key, sheet)
    for sheet, cols, _note, _exported in S.SHEETS:
        check_refs(tables[sheet], cols, sheet, tables)

    # 各表语义校验
    for sheet, validator in VALIDATORS.items():
        validator(tables[sheet], tables)

    print_issues("【警告】", WARNINGS, "!")
    if ISSUES:
        print_issues("【校验失败】", ISSUES, "✗")
        sheets = sorted({i[0] for i in ISSUES})
        print(f"\n校验未通过：{len(ISSUES)} 处问题，涉及 Sheet {sheets}", file=sys.stderr)
        return 1

    docs = build_documents(tables)
    if check_only:
        print("\n[OK] 校验通过（--check 模式，未写出文件）")
        for fname in S.EXPORTS:
            print(f"     {fname:<26} rows={docs[fname]['rowCount']:>3}  ({docs[fname]['table']})")
        return 0

    entries = write_outputs(docs, out_dir, wb_path)
    print("\n[OK] 校验通过并已导出：")
    total = 0
    for e in entries:
        total += e["rowCount"]
        print(f"     {e['file']:<26} rows={e['rowCount']:>3}  {e['bytes']:>7} B  "
              f"sha256={e['sha256'][:16]}…  ({e['sheet']})")
    print(f"     manifest.json              tables={len(entries)}  totalRows={total}")
    if verbose:
        for fname in S.EXPORTS:
            print(f"\n--- {fname} 样例 ---")
            print(dumps(dict(docs[fname]["rows"][:2]))[:1200])
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main(sys.argv[1:]))
    except SystemExit:
        raise
    except Exception:  # pragma: no cover
        traceback.print_exc()
        raise SystemExit(2)
