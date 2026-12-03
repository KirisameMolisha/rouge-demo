# -*- coding: utf-8 -*-
"""Minimal Unity YAML reader used by the Rouge config-table pipeline.

Why not PyYAML: the runtime's bundled Python does not ship PyYAML, and Unity
YAML is not valid YAML out of the box (`%TAG !u!` directives plus document
markers such as `--- !u!114 &11400000`).  This module implements the narrow
subset Unity's serializer actually emits for ScriptableObjects and prefabs:

  * multi-document files split on `--- !u!<classId> &<fileId>`
  * block mappings and block sequences (indentation based)
  * flow mappings `{a: 1, b: 2}` and flow sequences `[a, b]`
  * empty values (`key: `) and empty collections (`key: []`)
  * quoted scalars with `\\uXXXX` escapes (Unity escapes every non-ASCII char)
  * bare ints / floats / strings

It is intentionally forgiving: unknown shapes degrade to strings instead of
raising, because the pipeline only reads a well-known set of fields.
"""

from __future__ import annotations

import os
import re

_DOC_RE = re.compile(r"^--- !u!(\d+) &(\d+)(.*)$")

_ESCAPES = {
    "0": "\0",
    "a": "\a",
    "b": "\b",
    "t": "\t",
    "n": "\n",
    "v": "\v",
    "f": "\f",
    "r": "\r",
    "e": "\x1b",
    " ": " ",
    '"': '"',
    "/": "/",
    "\\": "\\",
    "N": "\x85",
    "_": "\xa0",
    "L": "\u2028",
    "P": "\u2029",
}


class UnityYamlError(RuntimeError):
    """Raised when an asset file cannot be split into documents."""


def _decode_quoted(token: str) -> str:
    """Decode a double-quoted Unity scalar (backslash escapes included)."""
    out = []
    i = 0
    n = len(token)
    while i < n:
        ch = token[i]
        if ch != "\\":
            out.append(ch)
            i += 1
            continue
        i += 1
        if i >= n:
            break
        esc = token[i]
        if esc == "u":
            hex_part = token[i + 1 : i + 5]
            try:
                out.append(chr(int(hex_part, 16)))
            except ValueError:
                out.append("\\u" + hex_part)
            i += 5
            continue
        if esc == "x":
            hex_part = token[i + 1 : i + 3]
            try:
                out.append(chr(int(hex_part, 16)))
            except ValueError:
                out.append("\\x" + hex_part)
            i += 3
            continue
        out.append(_ESCAPES.get(esc, esc))
        i += 1
    text = "".join(out)
    # Join UTF-16 surrogate pairs produced by two consecutive \uXXXX escapes.
    if any("\ud800" <= c <= "\udfff" for c in text):
        text = text.encode("utf-16", "surrogatepass").decode("utf-16", "replace")
    return text


def _split_top_level(body: str, sep: str = ","):
    """Split `body` on `sep` while respecting quotes and nested brackets."""
    parts = []
    depth = 0
    quote = False
    escape = False
    current = []
    for ch in body:
        if escape:
            current.append(ch)
            escape = False
            continue
        if quote and ch == "\\":
            current.append(ch)
            escape = True
            continue
        if ch == '"':
            quote = not quote
            current.append(ch)
            continue
        if not quote:
            if ch in "{[(":
                depth += 1
            elif ch in "}])":
                depth -= 1
            elif ch == sep and depth == 0:
                parts.append("".join(current))
                current = []
                continue
        current.append(ch)
    parts.append("".join(current))
    return parts


def parse_scalar(token: str):
    token = token.strip()
    if token == "" or token in ("~", "null"):
        return None
    if token.startswith('"'):
        end = token.rfind('"')
        body = token[1:end] if end > 0 else token[1:]
        return _decode_quoted(body)
    if token.startswith("'"):
        end = token.rfind("'")
        body = token[1:end] if end > 0 else token[1:]
        return body.replace("''", "'")
    if token.startswith("{"):
        inner = token[1 : token.rfind("}")] if token.rfind("}") > 0 else token[1:]
        result = {}
        for chunk in _split_top_level(inner):
            if not chunk.strip():
                continue
            key, _, value = chunk.partition(":")
            result[key.strip()] = parse_scalar(value)
        return result
    if token.startswith("["):
        inner = token[1 : token.rfind("]")] if token.rfind("]") > 0 else token[1:]
        return [parse_scalar(chunk) for chunk in _split_top_level(inner) if chunk.strip()]
    if token in ("true", "True", "TRUE"):
        return True
    if token in ("false", "False", "FALSE"):
        return False
    try:
        return int(token)
    except ValueError:
        pass
    try:
        return float(token)
    except ValueError:
        pass
    return token


def _indent_of(line: str) -> int:
    return len(line) - len(line.lstrip(" "))


def _quoted_is_closed(token: str) -> bool:
    """True when the leading double quote of `token` has its closing partner."""
    if not token.startswith('"'):
        return True
    escape = False
    for ch in token[1:]:
        if escape:
            escape = False
            continue
        if ch == "\\":
            escape = True
            continue
        if ch == '"':
            return True
    return False


def _fold_quoted(lines, index: int, token: str):
    """Fold Unity's line-wrapped quoted scalars (YAML flow-scalar folding).

    Unity wraps long strings every ~80 columns and continues on the next line
    with extra indentation.  YAML folds each single line break into one space
    and drops the surrounding whitespace, so `...\\u6309` + `R ...` becomes
    `...按 R ...`.
    """
    index += 1
    while not _quoted_is_closed(token) and index < len(lines):
        continuation = lines[index].strip()
        index += 1
        if continuation == "":
            token = token.rstrip() + "\n"
        else:
            token = token.rstrip() + " " + continuation
    return token, index


def _next_content(lines, index: int) -> int:
    while index < len(lines):
        stripped = lines[index].strip()
        if stripped and not stripped.startswith("#"):
            return index
        index += 1
    return index


def _parse_map(lines, index: int, indent: int):
    result = {}
    while True:
        index = _next_content(lines, index)
        if index >= len(lines):
            break
        line = lines[index]
        if _indent_of(line) != indent:
            break
        body = line.strip()
        if body.startswith("- "):
            break
        key, sep, rest = body.partition(":")
        if not sep:
            index += 1
            continue
        key = key.strip()
        rest = rest.strip()
        if rest == "":
            look = _next_content(lines, index + 1)
            if look < len(lines) and _indent_of(lines[look]) > indent:
                value, index = _parse_block(lines, look, _indent_of(lines[look]))
                result[key] = value
            elif (
                look < len(lines)
                and _indent_of(lines[look]) == indent
                and lines[look].strip().startswith("-")
            ):
                # Unity emits block sequences flush with their own key
                # (`buildModifiers:` followed by `- kind: 0` at the same indent).
                value, index = _parse_list(lines, look, indent)
                result[key] = value
            else:
                result[key] = None
                index += 1
        else:
            if rest.startswith('"') and not _quoted_is_closed(rest):
                rest, index = _fold_quoted(lines, index, rest)
            else:
                index += 1
            result[key] = parse_scalar(rest)
    return result, index


def _parse_list(lines, index: int, indent: int):
    result = []
    while True:
        index = _next_content(lines, index)
        if index >= len(lines):
            break
        line = lines[index]
        if _indent_of(line) != indent:
            break
        body = line.strip()
        if not body.startswith("-"):
            break
        rest = body[1:].strip()
        if rest == "":
            look = _next_content(lines, index + 1)
            if look < len(lines) and _indent_of(lines[look]) > indent:
                value, index = _parse_block(lines, look, _indent_of(lines[look]))
                result.append(value)
            else:
                result.append(None)
                index += 1
            continue
        if rest.startswith("{") or rest.startswith("[") or rest.startswith('"'):
            if rest.startswith('"') and not _quoted_is_closed(rest):
                rest, index = _fold_quoted(lines, index, rest)
            else:
                index += 1
            result.append(parse_scalar(rest))
            continue
        if ":" in rest:
            # Inline mapping start (`- kind: 0`); re-anchor it so the following
            # keys (indent + 2) fold into the same mapping.
            lines[index] = " " * (indent + 2) + rest
            value, index = _parse_map(lines, index, indent + 2)
            result.append(value)
            continue
        result.append(parse_scalar(rest))
        index += 1
    return result, index


def _parse_block(lines, index: int, indent: int):
    index = _next_content(lines, index)
    if index >= len(lines):
        return None, index
    if _indent_of(lines[index]) < indent:
        return None, index
    if lines[index].strip().startswith("-"):
        return _parse_list(lines, index, _indent_of(lines[index]))
    return _parse_map(lines, index, _indent_of(lines[index]))


def read_documents(path: str):
    """Return a list of `{class_id, file_id, stripped, body}` documents."""
    with open(path, "r", encoding="utf-8-sig", newline="") as handle:
        raw = handle.read()
    documents = []
    current = None
    for line in raw.splitlines():
        match = _DOC_RE.match(line)
        if match:
            if current is not None:
                documents.append(current)
            current = {
                "class_id": int(match.group(1)),
                "file_id": match.group(2),
                "stripped": "stripped" in match.group(3),
                "lines": [],
            }
            continue
        if line.startswith("%"):
            continue
        if current is not None:
            current["lines"].append(line)
    if current is not None:
        documents.append(current)

    for document in documents:
        body, _ = _parse_block(document["lines"], 0, 0)
        document["body"] = body if isinstance(body, dict) else {}
    return documents


def read_monobehaviour(path: str, script_guid: str | None = None):
    """Return the parsed MonoBehaviour payload (optionally matching a script GUID)."""
    candidates = []
    for document in read_documents(path):
        body = document.get("body") or {}
        payload = body.get("MonoBehaviour")
        if not isinstance(payload, dict):
            continue
        script = payload.get("m_Script") or {}
        guid = script.get("guid") if isinstance(script, dict) else None
        if script_guid is None or guid == script_guid:
            candidates.append(payload)
    if not candidates:
        raise UnityYamlError(
            "no MonoBehaviour with script guid %s in %s" % (script_guid, os.path.basename(path))
        )
    return candidates[0]


def find_document_by_guid(path: str, script_guid: str):
    """Return every MonoBehaviour payload whose m_Script guid matches."""
    matches = []
    for document in read_documents(path):
        body = document.get("body") or {}
        payload = body.get("MonoBehaviour")
        if not isinstance(payload, dict):
            continue
        script = payload.get("m_Script") or {}
        if isinstance(script, dict) and script.get("guid") == script_guid:
            matches.append(payload)
    return matches


def read_text(path: str) -> str:
    with open(path, "r", encoding="utf-8-sig", newline="") as handle:
        return handle.read()
