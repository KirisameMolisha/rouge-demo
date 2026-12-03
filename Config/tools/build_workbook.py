#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""生成 B:\\Unity\\Rouge\\Config\\Rouge_Config.xlsx（M6 配置表 · 单本多 Sheet）。

数据来源全部为工程内「线上真实数据」，脚本不内置任何业务数值：
    Assets/ScriptableObjects/**            -> 02/03/04/05/06/07/07b/08/08b/09/12
    Assets/Prefabs/Enemy/*.prefab          -> 10（EnemyBrain.stats + killCorruptionDelta）
    Assets/Scripts/Core/Data/SkillTreeCatalog.cs -> 11（解析 s_nodes 字面量）
    指定脚本的 const 声明                  -> 13（连同来源文件与行号）
    现有工作簿的 14_UI文案                  -> 14（人工维护，重生成时原样读回，不做资产回填）

用法：
    python build_workbook.py            # 生成 / 覆盖 Rouge_Config.xlsx
    python build_workbook.py --check    # 只打印将写入的行数，不落盘
"""

from __future__ import annotations

import argparse
import ast
import os
import re
import sys
from pathlib import Path

from openpyxl import Workbook, load_workbook
from openpyxl.styles import Alignment, Border, Font, PatternFill, Side
from openpyxl.utils import get_column_letter
from openpyxl.worksheet.datavalidation import DataValidation

sys.path.insert(0, str(Path(__file__).resolve().parent))
import unity_yaml  # noqa: E402
from config_schema import (  # noqa: E402
    COLS_AFFIX,
    COLS_BLESSING,
    COLS_CONST,
    COLS_ENEMY,
    COLS_ENUM,
    COLS_HUB,
    COLS_INVENTORY,
    COLS_ITEM,
    COLS_LOOT,
    COLS_LOOT_DROP,
    COLS_MUTATION,
    COLS_POOL,
    COLS_SKILL,
    COLS_SPEC,
    COLS_TREE,
    COLS_UI_TEXT,
    COLS_WORKSHOP,
    ENUMS,
    SHEET_AFFIX,
    SHEET_BLESSING,
    SHEET_BLESSING_POOL,
    SHEET_CONST,
    SHEET_ENEMY,
    SHEET_ENUM,
    SHEET_HUB,
    SHEET_INVENTORY,
    SHEET_ITEM,
    SHEET_LOOT,
    SHEET_LOOT_DROP,
    SHEET_MUTATION,
    SHEET_SKILL,
    SHEET_SPEC,
    SHEET_TREE,
    SHEET_UI_TEXT,
    SHEET_WORKSHOP,
    SHEETS,
)

ROUGE = Path(r"B:\Unity\Rouge")
ASSETS = ROUGE / "Assets"
SO_ROOT = ASSETS / "ScriptableObjects"
PREFAB_ROOT = ASSETS / "Prefabs" / "Enemy"
SCRIPTS = ASSETS / "Scripts"
OUT_XLSX = ROUGE / "Config" / "Rouge_Config.xlsx"

ENEMY_BRAIN_GUID = "78f6460489b40604ba9ad6ed6ae96992"

# --------------------------------------------------------------------------- #
# 通用工具
# --------------------------------------------------------------------------- #


def fmt_num(value) -> str:
    """数值 -> 紧凑文本（2.0 -> '2'，0.6428572 -> '0.6428572'）。"""
    if isinstance(value, bool):
        return "TRUE" if value else "FALSE"
    if isinstance(value, int):
        return str(value)
    if isinstance(value, float):
        if value == int(value) and abs(value) < 1e15:
            return str(int(value))
        return repr(value)
    return str(value)


def to_float(value, default=0.0) -> float:
    if value is None:
        return default
    if isinstance(value, bool):
        return float(value)
    if isinstance(value, (int, float)):
        return float(value)
    text = str(value).strip().rstrip("fF")
    return float(text) if text else default


def to_int(value, default=0) -> int:
    if value is None:
        return default
    if isinstance(value, bool):
        return int(value)
    if isinstance(value, (int, float)):
        return int(value)
    text = str(value).strip()
    return int(float(text)) if text else default


def to_bool(value) -> bool:
    if isinstance(value, bool):
        return value
    if isinstance(value, (int, float)):
        return bool(value)
    return str(value).strip().lower() in ("true", "1", "yes")


def encode_modifiers(items) -> str:
    """BuildStatModifier[] -> 'Kind|flat|percent;Kind|flat|percent'。"""
    if not items:
        return ""
    parts = []
    for mod in items:
        kind = mod.get("kind")
        if isinstance(kind, str):
            kind = kind.split(".")[-1].strip()
        else:
            kind = enum_name("BuildStatKind", kind)
        parts.append("|".join((kind, fmt_num(to_float(mod.get("flat"))), fmt_num(to_float(mod.get("percent"))))))
    return ";".join(parts)


def band_weight(band, rarity: int) -> float:
    """BlessingSanityBand.rarityWeights（{rarity, weight}[]）-> 指定稀有度权重，缺省 0。"""
    for entry in band.get("rarityWeights") or []:
        if to_int(entry.get("rarity")) == rarity:
            return to_float(entry.get("weight"))
    return 0.0


def encode_vector2(value) -> str:
    if value is None:
        return ""
    if isinstance(value, dict):
        return f"{fmt_num(to_float(value.get('x')))},{fmt_num(to_float(value.get('y')))}"
    return ""


# 资产里的枚举一律序列化为整数，需按 01_枚举对照 还原为成员名
ENUM_BY_VALUE = {}
for _name, _value, _member, _desc, _src in ENUMS:
    ENUM_BY_VALUE.setdefault(_name, {})[_value] = _member


def enum_name(enum_type: str, raw, default: str | None = None) -> str:
    if raw is None:
        return default if default is not None else ""
    if isinstance(raw, str):
        text = raw.strip()
        if text and not text.lstrip("-").isdigit():
            return text.split(".")[-1]
        if not text:
            return default if default is not None else ""
    try:
        return ENUM_BY_VALUE.get(enum_type, {}).get(int(raw), default if default is not None else str(raw))
    except (TypeError, ValueError):
        return str(raw)


def rel(path: Path) -> str:
    return path.relative_to(ROUGE).as_posix()


# --------------------------------------------------------------------------- #
# 资产读取
# --------------------------------------------------------------------------- #


def read_so(path: Path) -> dict:
    """读取 ScriptableObject 资产：返回 MonoBehaviour 负载（含 m_Script 与全部序列化字段）。"""
    for document in unity_yaml.read_documents(str(path)):
        payload = (document.get("body") or {}).get("MonoBehaviour")
        if isinstance(payload, dict):
            return payload
    raise SystemExit(f"[FATAL] {rel(path)} 中没有 MonoBehaviour 文档")


def iter_assets(folder: Path):
    for name in sorted(os.listdir(folder)):
        path = folder / name
        if path.is_file() and path.suffix == ".asset":
            yield path


def build_guid_index() -> dict:
    """guid -> 资产路径（仅索引 ScriptableObjects，用于解析池成员引用）。"""
    index = {}
    for dirpath, _dirnames, filenames in os.walk(SO_ROOT):
        for name in sorted(filenames):
            if not name.endswith(".asset.meta"):
                continue
            meta = Path(dirpath) / name
            for line in meta.read_text(encoding="utf-8", errors="ignore").splitlines():
                if line.startswith("guid:"):
                    index[line.split(":", 1)[1].strip()] = meta.with_suffix("")
                    break
    return index


def resolve_refs(refs, guid_index) -> list:
    """[{fileID, guid}] -> [Path]（顺序保持）。"""
    paths = []
    for ref in refs or []:
        if not isinstance(ref, dict):
            continue
        path = guid_index.get(str(ref.get("guid", "")).strip())
        if path is not None:
            paths.append(path)
    return paths


# --------------------------------------------------------------------------- #
# 各表数据装配
# --------------------------------------------------------------------------- #


def collect_items(guid_index):
    rows = []
    build_catalog = SO_ROOT / "Builds" / "BuildCatalog.asset"
    catalog_paths = set()
    if build_catalog.exists():
        doc = read_so(build_catalog)
        for path in resolve_refs(doc.get("builds"), guid_index):
            catalog_paths.add(path.resolve())

    for folder in (SO_ROOT / "Items", SO_ROOT / "Builds"):
        if not folder.is_dir():
            continue
        for path in iter_assets(folder):
            doc = read_so(path)
            if not doc.get("id"):
                continue
            rows.append(
                {
                    "id": doc.get("id"),
                    "displayName": doc.get("displayName", ""),
                    "category": enum_name("ItemCategory", doc.get("category"), "Loot"),
                    "slotSize": to_int(doc.get("slotSize"), 1),
                    "maxStack": to_int(doc.get("maxStack"), 1),
                    "weight": to_float(doc.get("weight")),
                    "baseValue": to_int(doc.get("baseValue")),
                    "description": doc.get("description", ""),
                    "effectType": enum_name("ConsumableEffectType", doc.get("effectType"), "None"),
                    "effectValue": to_int(doc.get("effectValue")),
                    "buildFamily": doc.get("buildFamily", "") or "",
                    "buildLevel": to_int(doc.get("buildLevel"), 1),
                    "buildMaxLevel": to_int(doc.get("buildMaxLevel"), 1),
                    "buildModifiers": encode_modifiers(doc.get("buildModifiers")),
                    "inBuildCatalog": path.resolve() in catalog_paths,
                    "assetPath": rel(path),
                }
            )
    rows.sort(key=lambda row: row["assetPath"])
    return rows


SKILL_FIELDS = [
    ("cooldown", "cooldown", "float", 6.0),
    ("clipDuration", "clipDuration", "float", 1.0),
    ("hitTimeRatio", "hitTimeRatio", "float", 0.5),
    ("damageMultiplier", "damageMultiplier", "float", 1.0),
    ("knockbackForce", "knockbackForce", "float", 4.0),
    ("hitRange", "hitRange", "float", 1.8),
    ("hitAngle", "hitAngle", "float", 120.0),
    ("hitOffset", "hitOffset", "float", 0.4),
    ("sweepDegrees", "sweepDegrees", "float", 80.0),
    ("dashDistance", "dashDistance", "float", 2.0),
    ("dashSpeed", "dashSpeed", "float", 12.0),
    ("dashStartNormalized", "dashStartNormalized", "float", 0.2),
    ("dashEndNormalized", "dashEndNormalized", "float", 0.5),
    ("healMaxHpPercent", "healMaxHpPercent", "float", 0.0),
]


def collect_skills():
    rows = []
    for folder in (SO_ROOT / "Skills", SO_ROOT / "Skills" / "Resources"):
        if not folder.is_dir():
            continue
        for path in iter_assets(folder):
            doc = read_so(path)
            if not doc.get("id"):
                continue
            row = {
                "id": doc.get("id"),
                "displayName": doc.get("displayName", ""),
                "hitShape": enum_name("SkillHitShapeType", doc.get("hitShape"), "Sector"),
                "hitBoxSize": encode_vector2(doc.get("hitBoxSize")),
                "hasDash": to_bool(doc.get("hasDash", False)),
                "dashUsesAimDirection": to_bool(doc.get("dashUsesAimDirection", True)),
                "skillTag": doc.get("skillTag", "") or "",
                "secondarySkillTag": doc.get("secondarySkillTag", "") or "",
                "description": doc.get("description", ""),
                "corruptedDescription": doc.get("corruptedDescription", "") or "",
                "animatorStateName": doc.get("animatorStateName", "") or "",
                "assetPath": rel(path),
            }
            # 资产旧字段未序列化时按 C# 默认值补全（Unity 不会回写后加字段）
            for key, src, kind, default in SKILL_FIELDS:
                row[key] = to_float(doc.get(src), default) if kind == "float" else to_int(doc.get(src), default)
            rows.append(row)
    rows.sort(key=lambda row: row["assetPath"])
    return rows


def collect_blessings():
    rows = []
    folder = SO_ROOT / "Blessings"
    for path in iter_assets(folder):
        doc = read_so(path)
        if not doc.get("id"):
            continue
        rows.append(
            {
                "id": doc.get("id"),
                "displayName": doc.get("displayName", ""),
                "description": doc.get("description", ""),
                "rarity": enum_name("BlessingRarity", doc.get("rarity"), "Common"),
                "isEvilPantheon": to_bool(doc.get("isEvilPantheon", False)),
                "corruptionGain": to_int(doc.get("corruptionGain")),
                "modifiers": encode_modifiers(doc.get("modifiers")),
                "assetPath": rel(path),
            }
        )
    rows.sort(key=lambda row: row["assetPath"])
    return rows


def collect_ordered(path: Path, array_key: str, guid_index):
    """池资产 -> (成员资产路径列表, 池文档)。"""
    doc = read_so(path)
    return resolve_refs(doc.get(array_key), guid_index), doc


def collect_affixes(guid_index):
    pool_path = SO_ROOT / "Corruption" / "CorruptionAffixPool.asset"
    order, _doc = collect_ordered(pool_path, "affixes", guid_index) if pool_path.exists() else ([], {})
    order_index = {path.resolve(): idx + 1 for idx, path in enumerate(order)}

    rows = []
    for path in iter_assets(SO_ROOT / "Corruption" / "Affixes"):
        doc = read_so(path)
        if not doc.get("id"):
            continue
        rows.append(
            {
                "id": doc.get("id"),
                "displayName": doc.get("displayName", ""),
                "description": doc.get("description", ""),
                "requiredSkillTag": doc.get("requiredSkillTag", "") or "",
                "damageMultiplierBonus": to_float(doc.get("damageMultiplierBonus")),
                "cooldownMultiplier": to_float(doc.get("cooldownMultiplier"), 1.0),
                "hitRangeBonus": to_float(doc.get("hitRangeBonus")),
                "hitAngleBonus": to_float(doc.get("hitAngleBonus")),
                "corruptionCost": to_int(doc.get("corruptionCost")),
                "poolOrder": order_index.get(path.resolve(), 0),
                "assetPath": rel(path),
            }
        )
    rows.sort(key=lambda row: (row["poolOrder"] or 999, row["assetPath"]))
    return rows


def collect_mutations(guid_index):
    pool_path = SO_ROOT / "Corruption" / "AbyssMutationPool.asset"
    order, _doc = collect_ordered(pool_path, "mutations", guid_index) if pool_path.exists() else ([], {})
    order_index = {path.resolve(): idx + 1 for idx, path in enumerate(order)}

    rows = []
    for path in iter_assets(SO_ROOT / "Corruption" / "Mutations"):
        doc = read_so(path)
        if not doc.get("id"):
            continue
        rows.append(
            {
                "id": doc.get("id"),
                "displayName": doc.get("displayName", ""),
                "description": doc.get("description", ""),
                "kind": enum_name("AbyssMutationKind", doc.get("kind"), "CooldownEcho"),
                "magnitude": to_float(doc.get("magnitude")),
                "durationSeconds": to_float(doc.get("durationSeconds")),
                "maxStacks": to_int(doc.get("maxStacks"), 1),
                "windowSeconds": to_float(doc.get("windowSeconds")),
                "corruptionPerStack": to_int(doc.get("corruptionPerStack")),
                "sanityCostPerCast": to_int(doc.get("sanityCostPerCast")),
                "poolOrder": order_index.get(path.resolve(), 0),
                "assetPath": rel(path),
            }
        )
    rows.sort(key=lambda row: (row["poolOrder"] or 999, row["assetPath"]))
    return rows


def collect_loot():
    rows, drops = [], []
    containers = [*iter_assets(SO_ROOT / "Loot")]
    sanity_gate = SO_ROOT / "Corruption" / "LootConfig_HiddenChest_SanityGate.asset"
    if sanity_gate.exists():
        containers.append(sanity_gate)
    for path in containers:
        doc = read_so(path)
        if doc.get("containerType") is None:
            continue
        asset_path = rel(path)
        rows.append(
            {
                "id": path.stem,
                "containerType": enum_name("ContainerType", doc.get("containerType"), "Normal"),
                "useTypeDefaultDuration": to_bool(doc.get("useTypeDefaultDuration", False)),
                "channelDuration": to_float(doc.get("channelDuration")),
                "useTypeDefaultRipple": to_bool(doc.get("useTypeDefaultRipple", False)),
                "rippleRadius": to_float(doc.get("rippleRadius")),
                "rippleWhileChanneling": to_bool(doc.get("rippleWhileChanneling", True)),
                "rippleInterval": to_float(doc.get("rippleInterval")),
                "burstRippleRadiusMultiplier": to_float(doc.get("burstRippleRadiusMultiplier"), 1.0),
                "breakable": to_bool(doc.get("breakable", True)),
                "breakHp": to_int(doc.get("breakHp"), 1),
                "breakLootLossChance": to_float(doc.get("breakLootLossChance")),
                "minRolls": to_int(doc.get("minRolls")),
                "maxRolls": to_int(doc.get("maxRolls")),
                "maxStackPerItem": to_int(doc.get("maxStackPerItem"), 1),
                "sanityRevealThreshold": to_float(doc.get("sanityRevealThreshold")),
                "requireSanityForInteraction": to_bool(doc.get("requireSanityForInteraction", False)),
                "interactVerb": (doc.get("interactVerb") or None),
                "interactKeyLabel": (doc.get("interactKeyLabel") or None),
                "interactRange": to_float(doc.get("interactRange")),
                "assetPath": asset_path,
            }
        )
        for entry in doc.get("dropTable") or []:
            ref = entry.get("item") if isinstance(entry, dict) else None
            guid = str(ref.get("guid", "")) if isinstance(ref, dict) else ""
            item_doc_path = GUID_INDEX.get(guid)
            item_id = ""
            if item_doc_path is not None:
                item_id = read_so(item_doc_path).get("id", "") or ""
            drops.append(
                {
                    "assetPath": asset_path,
                    "containerId": path.stem,
                    "itemId": item_id,
                    "weight": to_float(entry.get("weight")),
                    "minCount": to_int(entry.get("minCount")),
                    "maxCount": to_int(entry.get("maxCount")),
                }
            )
    rows.sort(key=lambda row: row["assetPath"])
    return rows, drops


def collect_hub():
    path = SO_ROOT / "Configs" / "HubEconomy_Default.asset"
    doc = read_so(path)
    hub_id = path.stem
    row = {
        "id": hub_id,
        "initialSupplies": to_int(doc.get("initialSupplies"), 0),
        "sellPriceRatio": to_float(doc.get("sellPriceRatio")),
        "buyPriceRatio": to_float(doc.get("buyPriceRatio")),
        "recruitCost": to_int(doc.get("recruitCost")),
        "sanatoriumCost": to_int(doc.get("sanatoriumCost")),
        "sanatoriumDurationRuns": to_int(doc.get("sanatoriumDurationRuns")),
        "sanatoriumSanityGain": to_int(doc.get("sanatoriumSanityGain")),
        "sanatoriumCorruptionReduce": to_int(doc.get("sanatoriumCorruptionReduce")),
        "debtRepayRatio": to_float(doc.get("debtRepayRatio")),
        "assetPath": rel(path),
    }
    workshops = []
    for upgrade in doc.get("workshopUpgrades") or []:
        workshops.append(
            {
                "hubId": hub_id,
                "upgradeId": upgrade.get("id", ""),
                "displayName": upgrade.get("displayName", ""),
                "description": upgrade.get("description", ""),
                "maxLevel": to_int(upgrade.get("maxLevel"), 1),
                "baseCost": to_int(upgrade.get("baseCost")),
                "costIncreasePerLevel": to_int(upgrade.get("costIncreasePerLevel")),
                "valuePerLevel": to_float(upgrade.get("valuePerLevel")),
                "isPlaceholderDisabled": to_bool(upgrade.get("isPlaceholderDisabled", False)),
                "disabledReason": upgrade.get("disabledReason", "") or "",
            }
        )
    return [row], workshops


def collect_inventory():
    path = SO_ROOT / "Configs" / "InventoryConfig_Default.asset"
    doc = read_so(path)
    row = {"id": path.stem, "assetPath": rel(path)}
    for key, default in (
        ("mainCapacity", 1),
        ("safeSlotCount", 0),
        ("quickSlotCount", 1),
        ("maxWeight", 0.1),
        ("overweightRatio", 0.7),
        ("overweightSpeedMultiplier", 0.85),
    ):
        writer = to_int if isinstance(default, int) else to_float
        row[key] = writer(doc.get(key), default)
    return [row]


def collect_enemies():
    rows = []
    for path in sorted(PREFAB_ROOT.glob("*.prefab")):
        docs = unity_yaml.find_document_by_guid(str(path), ENEMY_BRAIN_GUID)
        if not docs:
            continue
        stats = docs[0].get("stats") or {}
        row = {"enemyId": path.stem, "prefabPath": rel(path)}
        for key in [col["key"] for col in COLS_ENEMY][2:]:
            row[key] = to_int(stats.get(key)) if key in ("maxHp", "damage", "killCorruptionDelta") else to_float(
                stats.get(key)
            )
        missing = [key for key in row if key not in ("enemyId", "prefabPath") and key not in stats]
        if missing:
            raise SystemExit(f"[FATAL] {rel(path)} 的 EnemyBrain.stats 缺少字段: {missing}")
        rows.append(row)
    return rows


REF_MIN_X, REF_MIN_Y = 374.0, 524.0
REF_W, REF_H = 2591.0, 2527.0


def split_top_level(text: str) -> list:
    """按顶层逗号切分（忽略括号 / 花括号 / 方括号 / 字符串内的逗号）。"""
    parts, depth, buf, quote = [], 0, [], None
    for ch in text:
        if quote:
            buf.append(ch)
            if ch == "\\":
                continue
            if ch == quote:
                quote = None
            continue
        if ch in "\"'":
            quote = ch
            buf.append(ch)
            continue
        if ch in "([{":
            depth += 1
        elif ch in ")]}":
            depth -= 1
        if ch == "," and depth == 0:
            parts.append("".join(buf).strip())
            buf = []
            continue
        buf.append(ch)
    tail = "".join(buf).strip()
    if tail:
        parts.append(tail)
    return parts


def literal_text(token: str):
    token = token.strip()
    if token == "null":
        return None
    if len(token) >= 2 and token[0] == '"' and token[-1] == '"':
        return token[1:-1].encode("utf-8").decode("unicode_escape") if "\\u" in token else token[1:-1]
    if token.startswith("new") and "{" in token:
        inner = token[token.index("{") + 1 : token.rindex("}")]
        return [literal_text(part) for part in split_top_level(inner) if part.strip()]
    if token.startswith("new") and "[" in token:
        return []
    return token


def parse_skill_tree():
    source = (SCRIPTS / "Core" / "Data" / "SkillTreeCatalog.cs").read_text(encoding="utf-8")
    anchor = source.index("s_nodes = new[]")
    start = source.index("{", anchor)
    depth, end, quote = 0, None, None
    for idx in range(start, len(source)):
        ch = source[idx]
        if quote:
            if ch == "\\":
                continue
            if ch == quote:
                quote = None
            continue
        if ch in "\"'":
            quote = ch
        elif ch == "{":
            depth += 1
        elif ch == "}":
            depth -= 1
            if depth == 0:
                end = idx
                break
    if end is None:
        raise SystemExit("[FATAL] 无法定位 SkillTreeCatalog.s_nodes 数组结尾")
    body = source[start + 1 : end]

    calls, depth, buf, quote = [], 0, [], None

    def flush(segment: str):
        """段内可能带前置注释行，定位真正的 `Node(` 调用起点。"""
        segment = segment.strip().rstrip(",").strip()
        pos = segment.find("Node(")
        if pos < 0:
            return
        text = segment[pos:].strip()
        if text.endswith(")"):
            calls.append(text)

    for ch in body:
        if quote:
            buf.append(ch)
            if ch == "\\":
                continue
            if ch == quote:
                quote = None
            continue
        if ch in "\"'":
            quote = ch
        if ch == "(":
            depth += 1
        elif ch == ")":
            depth -= 1
        buf.append(ch)
        if depth == 0 and ch == ",":
            flush("".join(buf))
            buf = []
    flush("".join(buf))

    rows = []
    for order, call in enumerate(calls, start=1):
        inner = call[call.index("(") + 1 : call.rindex(")")]
        args = split_top_level(inner)
        node_id = literal_text(args[0])
        display_name = literal_text(args[1])
        node_type = args[2].split(".")[-1].strip()
        point_cost = to_int(args[3])
        skill_id = literal_text(args[4])
        skill_asset = literal_text(args[5])
        description = literal_text(args[6])
        ref_x = to_float(args[7].rstrip("fF"))
        ref_y = to_float(args[8].rstrip("fF"))
        prereqs = literal_text(args[9]) or []
        modifiers = []
        for extra in args[10:]:
            extra = extra.strip()
            if not extra.startswith("Mod("):
                continue
            mod_args = split_top_level(extra[extra.index("(") + 1 : extra.rindex(")")])
            modifiers.append(
                {
                    "kind": mod_args[0].split(".")[-1].strip(),
                    "flat": to_float(mod_args[1].rstrip("fF")),
                    "percent": to_float(mod_args[2].rstrip("fF")),
                }
            )
        rows.append(
            {
                "id": node_id,
                "order": order,
                "displayName": display_name,
                "nodeType": node_type,
                "pointCost": point_cost,
                "skillId": skill_id,
                "skillAssetPath": skill_asset,
                "description": description,
                "referenceX": ref_x,
                "referenceY": ref_y,
                "normalizedX": round(max(0.0, (ref_x - REF_MIN_X) / REF_W), 6),
                "normalizedY": round(max(0.0, (ref_y - REF_MIN_Y) / REF_H), 6),
                "prereq1": prereqs[0] if len(prereqs) > 0 else None,
                "prereq2": prereqs[1] if len(prereqs) > 1 else None,
                "prereq3": prereqs[2] if len(prereqs) > 2 else None,
                "modifiers": encode_modifiers(modifiers),
            }
        )
    return rows


def collect_blessing_pool(guid_index):
    path = SO_ROOT / "Blessings" / "BlessingPool.asset"
    doc = read_so(path)
    pool_id = path.stem
    asset_path = rel(path)
    offer_count = to_int(doc.get("offerCount"), 1)
    max_offers = to_int(doc.get("maxOffersPerRun"), 1)

    rows = []
    for idx, member in enumerate(resolve_refs(doc.get("entries"), guid_index), start=1):
        rows.append(
            {
                "poolId": pool_id,
                "poolAssetPath": asset_path,
                "rowKind": "blessing",
                "entryOrder": idx,
                "entryId": read_so(member).get("id", ""),
                "offerCount": offer_count,
                "maxOffersPerRun": max_offers,
                "minSanity": None,
                "commonWeight": None,
                "rareWeight": None,
                "epicWeight": None,
                "remark": "",
            }
        )
    for band in doc.get("sanityBands") or []:
        rows.append(
            {
                "poolId": pool_id,
                "poolAssetPath": asset_path,
                "rowKind": "band",
                "entryOrder": None,
                "entryId": None,
                "offerCount": offer_count,
                "maxOffersPerRun": max_offers,
                "minSanity": to_float(band.get("minSanity")),
                "commonWeight": band_weight(band, 0),
                "rareWeight": band_weight(band, 1),
                "epicWeight": band_weight(band, 2),
                "remark": "",
            }
        )
    return rows


CONST_SPECS = [
    # id, 脚本(相对 Assets/Scripts), 符号, 类型, 单位, 说明
    ("save.slot_count", "Save/SaveConstants.cs", "SlotCount", "int", "个", "存档槽位数量"),
    ("save.schema_version", "Save/SaveConstants.cs", "CurrentSlotSchemaVersion", "int", "", "存档槽当前 schema 版本"),
    ("save.settings_schema_version", "Save/SaveConstants.cs", "CurrentSettingsSchemaVersion", "int", "", "设置文件 schema 版本"),
    ("save.max_file_bytes", "Save/SaveConstants.cs", "MaxSaveFileBytes", "int", "字节", "单份存档体积上限"),
    ("save.max_item_stack_count", "Save/SaveConstants.cs", "MaxItemStackCount", "int", "个", "存档侧物品堆叠上限"),
    ("save.max_id_length", "Save/SaveConstants.cs", "MaxIdLength", "int", "字符", "ID 最大长度"),
    ("save.default_q_skill_id", "Save/SaveConstants.cs", "DefaultQSkillId", "string", "", "默认 Q 技能 ID"),
    ("save.default_e_skill_id", "Save/SaveConstants.cs", "DefaultESkillId", "string", "", "默认 E 技能 ID"),
    ("save.default_starter_mercenary_id", "Save/SaveConstants.cs", "DefaultStarterMercenaryId", "string", "", "默认初始佣兵 ID"),
    ("save.default_display_name", "Save/SaveConstants.cs", "DefaultDisplayName", "string", "", "默认存档昵称"),
    ("stat.min_damage_multiplier", "Battle/Build/PlayerStatAggregator.cs", "MinDamageMultiplier", "float", "", "伤害倍率下限（聚合钳制）"),
    ("stat.max_damage_multiplier", "Battle/Build/PlayerStatAggregator.cs", "MaxDamageMultiplier", "float", "", "伤害倍率上限（聚合钳制）"),
    ("stat.min_move_speed_multiplier", "Battle/Build/PlayerStatAggregator.cs", "MinMoveSpeedMultiplier", "float", "", "移速倍率下限"),
    ("stat.max_move_speed_multiplier", "Battle/Build/PlayerStatAggregator.cs", "MaxMoveSpeedMultiplier", "float", "", "移速倍率上限"),
    ("stat.min_cooldown_multiplier", "Battle/Build/PlayerStatAggregator.cs", "MinCooldownMultiplier", "float", "", "冷却倍率下限"),
    ("stat.max_cooldown_multiplier", "Battle/Build/PlayerStatAggregator.cs", "MaxCooldownMultiplier", "float", "", "冷却倍率上限"),
    ("stat.min_sanity_multiplier", "Battle/Build/PlayerStatAggregator.cs", "MinSanityMultiplier", "float", "", "理智倍率下限"),
    ("stat.max_sanity_multiplier", "Battle/Build/PlayerStatAggregator.cs", "MaxSanityMultiplier", "float", "", "理智倍率上限"),
    ("stat.max_recompute_passes", "Battle/Build/PlayerStatAggregator.cs", "MaxRecomputePasses", "int", "次", "属性重算最大迭代次数"),
    ("skill.slot_capacity", "Battle/Player/PlayerSkillController.cs", "SlotCapacity", "int", "个", "技能槽数量"),
    ("skill.slot_q", "Battle/Player/PlayerSkillController.cs", "SlotQ", "int", "", "Q 槽索引"),
    ("skill.slot_e", "Battle/Player/PlayerSkillController.cs", "SlotE", "int", "", "E 槽索引"),
    ("corruption.tier_first_erosion", "Battle/Run/CorruptionErosionDriver.cs", "TierFirstErosion", "int", "腐化值", "第一档侵蚀触发阈值"),
    ("corruption.tier_second_erosion", "Battle/Run/CorruptionErosionDriver.cs", "TierSecondErosion", "int", "腐化值", "第二档侵蚀触发阈值"),
    ("corruption.tier_mutation", "Battle/Run/CorruptionErosionDriver.cs", "TierMutation", "int", "腐化值", "突变触发阈值"),
    ("corruption.slot_count", "Battle/Run/CorruptionErosionDriver.cs", "SlotCount", "int", "个", "侵蚀影响槽位数（= 技能槽数量）"),
    ("run.axis_min", "Battle/Run/RunAxesController.cs", "AxisMin", "int", "", "理智 / 腐化轴最小值"),
    ("run.axis_max", "Battle/Run/RunAxesController.cs", "AxisMax", "int", "", "理智 / 腐化轴最大值"),
    ("run.default_sanity", "Battle/Run/RunAxesController.cs", "DefaultSanity", "int", "", "调试 / 默认起始理智"),
    ("skilltree.class_id", "Core/Data/SkillTreeCatalog.cs", "ClassId", "string", "", "首职业 ID"),
    ("skilltree.class_display_name", "Core/Data/SkillTreeCatalog.cs", "ClassDisplayName", "string", "", "首职业显示名"),
    ("skilltree.root_node_id", "Core/Data/SkillTreeCatalog.cs", "RootNodeId", "string", "", "根节点 ID"),
    ("skilltree.kill_exp_per_kill", "Core/Data/SkillTreeCatalog.cs", "KillExpPerKill", "int", "经验", "每次击杀获得经验"),
    ("skilltree.exp_per_skill_point", "Core/Data/SkillTreeCatalog.cs", "ExpPerSkillPoint", "int", "经验", "每点技能点所需经验"),
    ("skilltree.reference_min_x", "Core/Data/SkillTreeCatalog.cs", "ReferenceMinX", "float", "像素", "坐标归一化参考最小 X"),
    ("skilltree.reference_min_y", "Core/Data/SkillTreeCatalog.cs", "ReferenceMinY", "float", "像素", "坐标归一化参考最小 Y"),
    ("skilltree.reference_max_x", "Core/Data/SkillTreeCatalog.cs", "ReferenceMaxX", "float", "像素", "坐标归一化参考最大 X"),
    ("skilltree.reference_max_y", "Core/Data/SkillTreeCatalog.cs", "ReferenceMaxY", "float", "像素", "坐标归一化参考最大 Y"),
    ("extraction.presence_check_interval", "Battle/Extraction/ExtractionPoint.cs", "PresenceCheckInterval", "float", "秒", "撤离点占位检测间隔"),
    ("extraction.player_search_interval", "Battle/Extraction/ExtractionPoint.cs", "PlayerSearchInterval", "float", "秒", "玩家检索间隔"),
    ("extraction.zone_tolerance", "Battle/Extraction/ExtractionPoint.cs", "ZoneTolerance", "float", "", "撤离区判定容差"),
]


def _cs_type(kind: str) -> str:
    return {"int": "int", "float": "float", "string": "string", "bool": "bool"}[kind]


CONST_DECL = re.compile(r"\bconst\s+(int|float|string|bool)\s+(\w+)\s*=\s*(.+?);\s*(?://.*)?$")
TYPE_DECL = re.compile(r"\b(?:class|struct|enum)\s+(\w+)")
EXPR_TOKEN = re.compile(r"\b([A-Za-z_]\w*)(?:\.([A-Za-z_]\w*))?\b")
_SKIP_WORDS = {"true", "false", "null", "int", "float", "string", "bool", "Mathf"}


class ConstIndex:
    """工程内 const 声明索引：支持 `Type.Member` 跨类引用与同文件引用。"""

    def __init__(self, root: Path):
        self.by_type = {}
        self.by_name_file = {}
        self.by_name = {}
        for path in sorted(root.rglob("*.cs")):
            text = path.read_text(encoding="utf-8")
            types = set(TYPE_DECL.findall(text))
            # 文件名同时作为可限定前缀（Unity 一个文件一个同名类型）
            types.add(path.stem)
            for line_no, line in enumerate(text.splitlines(), start=1):
                match = CONST_DECL.search(line)
                if not match:
                    continue
                kind, name, expr = match.group(1), match.group(2), match.group(3).strip()
                entry = (kind, expr, path, line_no)
                for type_name in types:
                    self.by_type.setdefault((type_name, name), entry)
                self.by_name_file.setdefault((path, name), entry)
                self.by_name.setdefault(name, []).append(entry)

    def lookup(self, owner: Path, word: str, member: str | None):
        if member:
            return self.by_type.get((word, member))
        hit = self.by_name_file.get((owner, word))
        if hit is not None:
            return hit
        candidates = self.by_name.get(word) or []
        unique = {cand[0] + "|" + cand[1] for cand in candidates}
        if len(candidates) == 1 or len(unique) == 1:
            return candidates[0]
        return None

    def expand(self, expr: str, owner: Path, depth: int = 0) -> str:
        if depth > 8:
            raise SystemExit(f"[FATAL] const 引用展开超过 8 层: {expr}")

        def repl(match):
            word, member = match.group(1), match.group(2)
            if member is None and word in _SKIP_WORDS:
                return match.group(0)
            entry = self.lookup(owner, word, member)
            if entry is None:
                return match.group(0)
            kind, sub_expr, sub_owner, _line = entry
            if kind == "string":
                return sub_expr
            return "(" + self.expand(sub_expr, sub_owner, depth + 1) + ")"

        return EXPR_TOKEN.sub(repl, expr)


def eval_const(expr: str, kind: str, index: ConstIndex, owner: Path):
    if kind == "string":
        expr = expr.strip()
        if expr.startswith('"') and expr.endswith('"'):
            return expr[1:-1]
        entry = index.lookup(owner, expr, None)
        if entry is not None and entry[0] == "string":
            return eval_const(entry[1], "string", index, entry[2])
        return expr
    if kind == "bool":
        return expr.strip().lower() in ("true", "1")
    expanded = index.expand(expr, owner)
    cleaned = re.sub(r"(\d)[fF]\b", r"\1", expanded).replace("f", "").replace("F", "")
    try:
        tree = ast.parse(cleaned, mode="eval")
        value = eval(compile(tree, "<const>", "eval"), {"__builtins__": {}}, {})  # noqa: S307
    except Exception as exc:  # noqa: BLE001
        raise SystemExit(f"[FATAL] 无法求值常量表达式 {expr!r} -> {cleaned!r}: {exc}") from exc
    return int(value) if kind == "int" else float(value)


def collect_constants():
    index = ConstIndex(SCRIPTS)
    rows = []
    for const_id, rel_script, symbol, kind, unit, desc in CONST_SPECS:
        path = SCRIPTS / rel_script
        entry = index.lookup(path, symbol, None)
        if entry is None or entry[2] != path:
            raise SystemExit(f"[FATAL] 未能在 {rel_script} 找到常量 {symbol}")
        decl_kind, expr, owner, line_no = entry
        value = eval_const(expr, decl_kind, index, owner)
        if kind == "float":
            value = float(value)
        elif kind == "int":
            value = int(value)
        rows.append(
            {
                "id": const_id,
                "value": value,
                "valueType": kind,
                "unit": unit,
                "sourceFile": f"Assets/Scripts/{rel_script}",
                "sourceSymbol": symbol,
                "sourceLine": line_no,
                "description": desc,
            }
        )
    return rows


# --------------------------------------------------------------------------- #
# 00_填表规范 内容
# --------------------------------------------------------------------------- #
SPEC_ROWS = [
    ("表结构（第 1 行）", "英文 key，必须与 C# 字段名 / JSON 契约键完全一致；不得含空格与中文。", "displayName / buildModifiers"),
    ("表结构（第 2 行）", "中文说明，描述该列语义与取值范围；可自由编辑，不参与代码生成。", "单格最大堆叠数（Build 类运行期固定按 1）"),
    ("表结构（第 3 行）", "类型记号，供 excel_to_json.py 做解析与强校验；枚举列写作 enum:枚举名。", "string / int / float / bool / enum:ItemCategory"),
    ("表结构（第 4 行起）", "数据行。禁止合并单元格、禁止空行、禁止在数据区插批注行；整行留空视为结束。", "loot_gold_coin | 金币 | Loot | 1 | 20 ..."),
    ("bool 编码", "统一使用 TRUE / FALSE（Excel 布尔值）；不接受 1/0、是/否、yes/no。", "TRUE"),
    ("枚举编码", "写枚举成员名（不是数字），且必须已在 01_枚举对照 登记。", "Consumable / HealHp / Normal"),
    ("vector2 编码", "两段数值用英文逗号分隔，不带括号与空格。", "2,1.2"),
    ("modifiers 编码", "BuildStatModifier：kind|flat|percent；多条用英文分号分隔，顺序无关但需保持不变。", "MaxHp|0|0.08;Defense|2|0"),
    ("modifiers 语义", "聚合口径 final = base * (1 + Σpercent) + Σflat；kind 必须在 01_枚举对照 的 BuildStatKind 内。", "MoveSpeed|0|-0.04 -> 基速 ×0.96"),
    ("空值语义", "类型为 string|null / int|null / float|null 的列：留空单元格 => JSON null（表示「未覆盖，沿用类型默认值」）。", "07.interactVerb 留空 => null"),
    ("空值语义（普通列）", "类型为 string 的列留空 => 空字符串；不允许用「-」「N/A」「无」等占位文本。", "requiredSkillTag 留空 => \"\""),
    ("唯一性", "id 与 assetPath 在各自表内必须非空且唯一；07b / 08b 以组合键约束（assetPath+itemId / hubId+upgradeId）。", "02_物品.id 唯一"),
    ("行序", "导出 JSON 严格按表内行序（自上而下），脚本不得重排；池类表用 order 列显式记录数组顺序。", "11_技能树节点 order=1..20"),
    ("跨表引用", "ref: 列的值必须在目标表存在；07b.itemId -> 02_物品.id，07b.assetPath -> 07_搜刮容器.assetPath。", "itemId=build_holy_charm"),
    ("跨表引用（技能树）", "11.skillId 必须在 03_技能 存在（可空）；prereq1..3 必须在 11 自身存在且不得成环。", "u10 -> u3"),
    ("BuildFamily", "02.buildFamily 为空 <=> 非 Build 道具；inBuildCatalog=TRUE 的行必须登记在 BuildCatalog.builds。", "build_holy_charm L1..L3"),
    ("工作表顺序", "00 规范 -> 01 枚举 -> 02..14 业务表；子表紧跟主表（07b 跟随 07，08b 跟随 08）。", "共 17 个 Sheet"),
    ("UI 文案（14）", "14_UI文案 为人工维护表：id 全局唯一且为小写点分（如 ui.hud.hp_format）；text 支持 \\n 与 {0}~{3}，字面花括号写 {{ }}；params 必须与正文占位符严格一致（0..4，索引从 0 连续、不重不漏）；note 仅为协作备注，不导出 JSON。", "ui.hud.hp_format | 生命：{0} / {1} | 2 | Format"),
    ("UI 文案启用位", "enabled=FALSE 表示停用：仍参与格式校验并随 JSON 导出（供运行时/工具判断），Wave 1 全部为 TRUE。", "TRUE"),
    ("禁止事项", "禁止改列顺序 / 删列 / 改第 1 行 key；禁止在数据行插入公式；禁止改动 01_枚举对照 的 value 列。", "-"),
    ("导出契约", "excel_to_json.py 输出确定性 JSON：sort_keys=False、ensure_ascii=False、indent=2、LF、末尾带换行。", "Generated/*.json"),
    ("校验失败", "任何校验失败 => 非零退出，报错格式「Sheet / 行号 / 列名: 原因」，需全绿后才可提交。", "07b_掉落明细 第 12 行 itemId: 未在 02_物品 中找到"),
    ("资产回填原则", "数值一律由 build_workbook.py 从 .asset / .prefab / .cs 读取回填，不允许人工凭记忆填写。", "EnemyBrain.stats 23 字段"),
]


# --------------------------------------------------------------------------- #
# 写盘
# --------------------------------------------------------------------------- #
FONT_HEADER1 = Font(name="Microsoft YaHei", size=11, bold=True, color="FFFFFF")
FONT_HEADER2 = Font(name="Microsoft YaHei", size=10, bold=True, color="1F3864")
FONT_HEADER3 = Font(name="Microsoft YaHei", size=9, italic=True, color="7F6000")
FONT_DATA = Font(name="Microsoft YaHei", size=10)
FILL_HEADER1 = PatternFill("solid", start_color="1F3864")
FILL_HEADER2 = PatternFill("solid", start_color="D9E2F3")
FILL_HEADER3 = PatternFill("solid", start_color="FFF2CC")
THIN = Side(style="thin", color="BFBFBF")
BORDER = Border(left=THIN, right=THIN, top=THIN, bottom=THIN)


def write_sheet(ws, columns, rows, tab_color):
    for idx, col in enumerate(columns, start=1):
        cell = ws.cell(row=1, column=idx, value=col["key"])
        cell.font, cell.fill, cell.border = FONT_HEADER1, FILL_HEADER1, BORDER
        cell.alignment = Alignment(horizontal="center", vertical="center", wrap_text=True)

        cell = ws.cell(row=2, column=idx, value=col["desc"])
        cell.font, cell.fill, cell.border = FONT_HEADER2, FILL_HEADER2, BORDER
        cell.alignment = Alignment(horizontal="left", vertical="center", wrap_text=True)

        cell = ws.cell(row=3, column=idx, value=col["type"])
        cell.font, cell.fill, cell.border = FONT_HEADER3, FILL_HEADER3, BORDER
        cell.alignment = Alignment(horizontal="left", vertical="center", wrap_text=True)

        ws.column_dimensions[get_column_letter(idx)].width = col.get("width", 18)

    for r_idx, row in enumerate(rows, start=4):
        for c_idx, col in enumerate(columns, start=1):
            value = row.get(col["key"])
            cell = ws.cell(row=r_idx, column=c_idx)
            cell.font = FONT_DATA
            if isinstance(value, str):
                cell.value = value
                cell.alignment = Alignment(vertical="top", wrap_text=len(value) > 14)
                if value.startswith("="):
                    cell.data_type = "s"
            elif value is None:
                cell.value = None
                cell.alignment = Alignment(vertical="top")
            elif isinstance(value, bool):
                cell.value = value
                cell.alignment = Alignment(horizontal="center", vertical="top")
            elif isinstance(value, (int, float)):
                cell.value = value
                cell.number_format = "General" if isinstance(value, float) else "0"
                cell.alignment = Alignment(horizontal="right", vertical="top")
            else:
                cell.value = str(value)
                cell.alignment = Alignment(vertical="top")

    ws.freeze_panes = "A4"
    ws.auto_filter.ref = f"A3:{get_column_letter(len(columns))}{max(3, 3 + len(rows))}"
    ws.sheet_properties.tabColor = tab_color
    ws.row_dimensions[1].height = 22
    ws.row_dimensions[2].height = 34
    ws.row_dimensions[3].height = 18
    ws.sheet_view.zoomScale = 100
    ws.page_setup.orientation = "landscape"
    ws.page_setup.fitToWidth = 1
    ws.sheet_properties.pageSetUpPr.fitToPage = True
    ws.print_title_rows = "1:3"


def column_letter(columns, key: str) -> str:
    """按列定义找 key 对应的 Excel 列字母（A/B/...）。"""
    for idx, col in enumerate(columns, start=1):
        if col["key"] == key:
            return get_column_letter(idx)
    raise KeyError(f"列定义里找不到 {key!r}")


def load_existing_ui_texts() -> list[dict]:
    """重生成工作簿时原样读回 14_UI文案，避免把人工维护内容清空。

    14 表不由 .asset/.prefab/.cs 回填，唯一事实源就是工作簿本身；
    因此写盘前先从现有 xlsx 读取数据行（保留换行、首尾空格、布尔值与 null）。
    首次生成 / 工作簿损坏时返回空表，由调用方提示。
    """
    if not OUT_XLSX.is_file():
        return []
    try:
        old = load_workbook(OUT_XLSX, data_only=False, read_only=True)
    except Exception as exc:  # noqa: BLE001 - 读旧表失败不应阻断整本重生成
        print(f"[WARN] 读取现有 14_UI文案 失败，按空表处理：{exc}", file=sys.stderr)
        return []
    try:
        if SHEET_UI_TEXT not in old.sheetnames:
            return []
        ws = old[SHEET_UI_TEXT]
        keys = [col["key"] for col in COLS_UI_TEXT]
        rows: list[dict] = []
        for line in range(4, ws.max_row + 1):
            values = [ws.cell(row=line, column=i + 1).value for i in range(len(keys))]
            if all(v is None or (isinstance(v, str) and not v.strip()) for v in values):
                continue
            rows.append(dict(zip(keys, values)))
        return rows
    finally:
        old.close()


def add_ui_text_validations(ws, row_count: int) -> None:
    """给 14_UI文案 写下拉/范围数据验证（分类、params、enabled）。"""
    last = max(4, 3 + row_count)
    specs = [
        ("category", dict(
            type="list",
            formula1='"Label,Button,Format,Toast,Error,Dialog,Help"',
            errorTitle="文案分类非法",
            error="请从 UITextCategory 枚举中选择：Label / Button / Format / Toast / Error / Dialog / Help",
        )),
        ("params", dict(
            type="whole", operator="between", formula1="0", formula2="4",
            errorTitle="params 非法",
            error="params 必须是 0..4 的整数，且与正文 {0}..{n} 占位符严格一致",
        )),
        ("enabled", dict(
            type="list", formula1='"TRUE,FALSE"',
            errorTitle="enabled 非法",
            error="enabled 只能填 TRUE 或 FALSE",
        )),
    ]
    for key, kwargs in specs:
        letter = column_letter(COLS_UI_TEXT, key)
        dv = DataValidation(
            allow_blank=False, showErrorMessage=True, showInputMessage=False, **kwargs
        )
        dv.add(f"{letter}4:{letter}{last}")
        ws.add_data_validation(dv)


TAB_COLORS = {
    SHEET_SPEC: "7F7F7F",
    SHEET_ENUM: "7F7F7F",
    SHEET_ITEM: "2E75B6",
    SHEET_SKILL: "2E75B6",
    SHEET_BLESSING: "2E75B6",
    SHEET_AFFIX: "C00000",
    SHEET_MUTATION: "C00000",
    SHEET_LOOT: "548235",
    SHEET_LOOT_DROP: "A9D08E",
    SHEET_HUB: "BF8F00",
    SHEET_WORKSHOP: "FFD966",
    SHEET_INVENTORY: "548235",
    SHEET_ENEMY: "833C0B",
    SHEET_TREE: "7030A0",
    SHEET_BLESSING_POOL: "A9D08E",
    SHEET_CONST: "595959",
    SHEET_UI_TEXT: "00B0F0",
}


def main() -> int:
    parser = argparse.ArgumentParser(description="生成 Rouge_Config.xlsx")
    parser.add_argument("--check", action="store_true", help="只打印行数，不写盘")
    args = parser.parse_args()

    global GUID_INDEX
    GUID_INDEX = build_guid_index()

    items = collect_items(GUID_INDEX)
    skills = collect_skills()
    blessings = collect_blessings()
    affixes = collect_affixes(GUID_INDEX)
    mutations = collect_mutations(GUID_INDEX)
    loot, drops = collect_loot()
    hub, workshops = collect_hub()
    inventory = collect_inventory()
    enemies = collect_enemies()
    tree = parse_skill_tree()
    pool = collect_blessing_pool(GUID_INDEX)
    constants = collect_constants()
    ui_texts = load_existing_ui_texts()
    if not ui_texts:
        print("[WARN] 现有工作簿没有 14_UI文案 数据：本次将写出空表"
              "（首次生成需先导入手工文案，否则导出校验会失败）", file=sys.stderr)

    enum_rows = [
        {
            "enumName": name,
            "value": value,
            "member": member,
            "description": desc,
            "sourceFile": src,
        }
        for name, value, member, desc, src in ENUMS
    ]
    spec_rows = [{"item": a, "rule": b, "example": c} for a, b, c in SPEC_ROWS]

    data = {
        SHEET_SPEC: spec_rows,
        SHEET_ENUM: enum_rows,
        SHEET_ITEM: items,
        SHEET_SKILL: skills,
        SHEET_BLESSING: blessings,
        SHEET_AFFIX: affixes,
        SHEET_MUTATION: mutations,
        SHEET_LOOT: loot,
        SHEET_LOOT_DROP: drops,
        SHEET_HUB: hub,
        SHEET_WORKSHOP: workshops,
        SHEET_INVENTORY: inventory,
        SHEET_ENEMY: enemies,
        SHEET_TREE: tree,
        SHEET_BLESSING_POOL: pool,
        SHEET_CONST: constants,
        SHEET_UI_TEXT: ui_texts,
    }

    print(f"{'Sheet':<18}{'列数':>5}{'数据行':>7}")
    for name, cols, _note, _exported in SHEETS:
        rows = data[name]
        print(f"{name:<18}{len(cols):>5}{len(rows):>7}")
        keys = [col["key"] for col in cols]
        for row in rows:
            unknown = set(row) - set(keys)
            if unknown:
                raise SystemExit(f"[FATAL] {name} 出现未声明的列: {sorted(unknown)}")

    if args.check:
        print("\n--check 模式：未写盘")
        return 0

    workbook = Workbook()
    workbook.remove(workbook.active)
    for name, cols, _note, _exported in SHEETS:
        ws = workbook.create_sheet(title=name)
        write_sheet(ws, cols, data[name], TAB_COLORS.get(name, "808080"))
        if name == SHEET_UI_TEXT:
            add_ui_text_validations(ws, len(data[name]))

    workbook.properties.title = "Rouge 配置表"
    workbook.properties.subject = "M6 配置表工程 · Wave 1"
    workbook.properties.creator = "build_workbook.py"
    workbook.properties.description = "由工程内 .asset / .prefab / .cs 自动回填，禁止手工改数值。"

    OUT_XLSX.parent.mkdir(parents=True, exist_ok=True)
    workbook.save(OUT_XLSX)
    print(f"\n已写出: {OUT_XLSX}  ({OUT_XLSX.stat().st_size} bytes, {len(SHEETS)} sheets)")
    return 0


from config_schema import SHEET_BY_NAME as SHEET_BY  # noqa: E402  (放末尾避免循环引用错觉)

if __name__ == "__main__":
    raise SystemExit(main())
