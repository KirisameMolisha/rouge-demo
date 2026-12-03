# -*- coding: utf-8 -*-
"""Ad-hoc inspector: prints the parsed serialized fields of every config asset.

Usage (bundled runtime):
    python.exe Config/tools/inspect_assets.py [--kind items|skills|...]

It exists so the xlsx builder and reviewers can confirm that the table values
come from the real assets instead of being hand-copied.
"""

from __future__ import annotations

import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import unity_yaml  # noqa: E402

ROOT = r"B:\Unity\Rouge"
SO = os.path.join(ROOT, "Assets", "ScriptableObjects")
PREFABS = os.path.join(ROOT, "Assets", "Prefabs")

SKIP = {
    "m_ObjectHideFlags",
    "m_CorrespondingSourceObject",
    "m_PrefabInstance",
    "m_PrefabAsset",
    "m_GameObject",
    "m_Enabled",
    "m_EditorHideFlags",
    "m_Script",
    "m_Name",
    "m_EditorClassIdentifier",
}

GROUPS = {
    "items": [os.path.join(SO, "Items")],
    "builds": [os.path.join(SO, "Builds")],
    "skills": [os.path.join(SO, "Skills")],
    "blessings": [os.path.join(SO, "Blessings")],
    "affixes": [os.path.join(SO, "Corruption", "Affixes")],
    "mutations": [os.path.join(SO, "Corruption", "Mutations")],
    "loot": [os.path.join(SO, "Loot"), os.path.join(SO, "Corruption")],
    "configs": [os.path.join(SO, "Configs")],
}


def describe(value):
    if isinstance(value, dict):
        return "{" + ", ".join("%s: %s" % (k, describe(v)) for k, v in value.items()) + "}"
    if isinstance(value, list):
        return "[" + ", ".join(describe(v) for v in value) + "]"
    if isinstance(value, str):
        return json.dumps(value, ensure_ascii=False)
    return repr(value)


def dump_asset(path, show_names=True):
    print("=" * 100)
    print(os.path.relpath(path, ROOT))
    try:
        payload = unity_yaml.read_monobehaviour(path)
    except Exception as exc:  # pragma: no cover - diagnostics only
        print("  !! %s" % exc)
        return
    for key, value in payload.items():
        if key in SKIP:
            continue
        print("  %-32s %s" % (key, describe(value)))


def main(argv):
    kinds = argv[1:] or list(GROUPS)
    for kind in kinds:
        for folder in GROUPS.get(kind, []):
            if not os.path.isdir(folder):
                continue
            for name in sorted(os.listdir(folder)):
                if not name.endswith(".asset"):
                    continue
                path = os.path.join(folder, name)
                try:
                    payload = unity_yaml.read_monobehaviour(path)
                except Exception:
                    continue
                if kind == "items" and payload.get("category") is None:
                    continue
                if kind == "skills" and "cooldown" not in payload:
                    continue
                if kind == "blessings" and "rarity" not in payload:
                    continue
                if kind == "affixes" and "damageMultiplierBonus" not in payload:
                    continue
                if kind == "mutations" and "magnitude" not in payload:
                    continue
                if kind == "loot" and "channelDuration" not in payload:
                    continue
                dump_asset(path)
    if "prefabs" in kinds or not argv[1:]:
        for name in ("SkeletonEnemy", "NecroEnemy", "BringerEnemy"):
            path = os.path.join(PREFABS, "Enemy", name + ".prefab")
            if not os.path.exists(path):
                continue
            print("=" * 100)
            print("%s [all MonoBehaviour docs]" % os.path.relpath(path, ROOT))
            for document in unity_yaml.read_documents(path):
                payload = (document.get("body") or {}).get("MonoBehaviour")
                if not isinstance(payload, dict):
                    continue
                script = payload.get("m_Script") or {}
                guid = script.get("guid") if isinstance(script, dict) else "?"
                keys = [k for k in payload if k not in SKIP]
                print("  -- script %s (%d fields: %s)" % (guid, len(keys), ", ".join(keys[:6])))


if __name__ == "__main__":
    main(sys.argv)
