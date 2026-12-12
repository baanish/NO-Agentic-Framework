"""Read a Blueprinter .nobp without Unity: what it ships, what it patches, its operations and addressables.

  python nobp_manifest.py show <mod.nobp>             summary of one mod
  python nobp_manifest.py show <mod.nobp> --json      its whole manifest as JSON
  python nobp_manifest.py check-names <mod.nobp> <ExportedProject/Assets>   stock patch names that match a file name, not m_Name
  python nobp_manifest.py diff <mine.nobp> <working.nobp>   the two summaries side by side

A working mod of the same kind is the reference: an aircraft that ships far fewer assets or far more patches
than a published aircraft is built differently from it. Python standard library only.
"""
import argparse
import collections
import json
import lzma
import re
import struct
import sys
from pathlib import Path


def lz4_block(src, size):
    out = bytearray()
    i, n = 0, len(src)
    while i < n:
        token = src[i]
        i += 1
        literals = token >> 4
        if literals == 15:
            while True:
                more = src[i]
                i += 1
                literals += more
                if more != 255:
                    break
        out += src[i:i + literals]
        i += literals
        if i >= n:
            break
        offset = src[i] | src[i + 1] << 8
        i += 2
        length = token & 15
        if length == 15:
            while True:
                more = src[i]
                i += 1
                length += more
                if more != 255:
                    break
        length += 4
        start = len(out) - offset
        if offset >= length:
            out += out[start:start + length]
        else:
            for k in range(length):
                out.append(out[start + k])
    if len(out) != size:
        raise ValueError(f"LZ4 block decoded to {len(out)} bytes, expected {size}")
    return bytes(out)


def unpack(kind, data, size, what):
    if kind == 0:
        return data
    if kind in (2, 3):
        return lz4_block(data, size)
    if kind == 1:
        props = data[0]
        filters = [{"id": lzma.FILTER_LZMA1, "dict_size": struct.unpack("<I", data[1:5])[0],
                    "lc": props % 9, "lp": props // 9 % 5, "pb": props // 45}]
        return lzma.LZMADecompressor(lzma.FORMAT_RAW, filters=filters).decompress(data[5:], size)
    raise ValueError(f"{what}: compression type {kind} is not supported")


def bundle_data(path):
    """The uncompressed data stream of a UnityFS bundle."""
    raw = open(path, "rb").read()
    if raw[:8] != b"UnityFS\0":
        raise ValueError(f"{path} is not a UnityFS bundle (a .nobp is one)")
    at = 8
    version, = struct.unpack(">I", raw[at:at + 4])
    at += 4
    for _ in range(2):
        at = raw.index(b"\0", at) + 1
    _, packed, unpacked, flags = struct.unpack(">QIII", raw[at:at + 20])
    at += 20
    if version >= 7:
        at = (at + 15) // 16 * 16
    if flags & 0x80:
        info = raw[len(raw) - packed:]
        data_at = at
    else:
        info = raw[at:at + packed]
        data_at = at + packed
    info = unpack(flags & 0x3F, info, unpacked, "block info")
    if flags & 0x200:
        data_at = (data_at + 15) // 16 * 16
    count, = struct.unpack(">I", info[16:20])
    out, pos = [], 20
    for _ in range(count):
        size, stored, block_flags = struct.unpack(">IIH", info[pos:pos + 10])
        pos += 10
        out.append(unpack(block_flags & 0x3F, raw[data_at:data_at + stored], size, "data block"))
        data_at += stored
    return b"".join(out)


def manifest(path):
    data = bundle_data(path)
    at = data.find(b'"modName"')
    if at < 0:
        raise ValueError(f"{path} holds no Blueprinter manifest (no modName)")
    start = data.rfind(b"{", 0, at)
    # Latin-1 maps one byte to one character, so the decoder's end index is the JSON's length in bytes.
    _, length = json.JSONDecoder().raw_decode(data[start:].decode("latin-1"))
    doc = json.loads(data[start:start + length].decode("utf-8"))
    # The bundle's container lists each shipped asset as a length-prefixed lower-case path.
    shipped = set()
    for found in re.finditer(rb"assets/", data):
        size, = struct.unpack("<I", data[found.start() - 4:found.start()])
        name = data[found.start():found.start() + size]
        if 8 <= size <= 400 and len(name) == size and all(32 <= c < 127 for c in name):
            shipped.add(name.decode("ascii"))
    return doc, sorted(shipped)


def short_type(full):
    return full.split(",")[0].split(".")[-1] if full else "?"


def check_names(doc, assets):
    from export_query import Export, UnityFile, scalar

    export = Export(assets.resolve())
    scripts = collections.Counter(path.stem for path in export.by_guid.values()
                                  if path.suffix.lower() == ".cs")
    names, stems, uncertain = set(), {}, set()
    skipped = 0
    for path in export.files:
        if len(path.parts) != 2 or not path.match("MonoBehaviour/*.asset"):
            continue
        objects = UnityFile(export.read(path), export).objects
        main_id = export.metadata.get(path, (None, None))[1]
        obj = next(iter(objects.values())) if len(objects) == 1 else objects.get(main_id)
        if obj is None:
            print(f"warning: skipped {path}: cannot identify main object", file=sys.stderr)
        for candidate in objects.values() if obj is None else (obj,):
            if candidate.kind != "MonoBehaviour":
                continue
            kind = candidate.component_type(export)
            if kind == "MonoBehaviour" or kind.startswith("Script<"):
                kind = None
            match = re.search(r"^  m_Name: *(.*)$", candidate.body, re.MULTILINE)
            name = scalar(match[1]) if match else None
            if obj is not None and (kind is None or name in (None, "")):
                skipped += 1
            if name in (None, ""):
                continue
            key = kind, str(name).casefold()
            if obj is None or kind is None:
                uncertain.add(key)
                continue
            names.add(key)
            stems[kind, path.stem.casefold()] = (path, name)

    if not names:
        raise ValueError(f"{assets}: no typed MonoBehaviour assets with m_Name")
    if skipped:
        print(f"warning: skipped {skipped} MonoBehaviour assets with no script type or no m_Name",
              file=sys.stderr)

    errors = []
    for patch in doc.get("Patches", []):
        if patch.get("SourceBundle"):
            continue
        asset = patch["GameAsset"]["asset"]
        name = asset.get("name")
        if name is None:
            name = asset.get("locator")
        if not name:
            continue
        kind = short_type(asset["type"])
        if scripts[kind] > 1:
            errors.append(f"ambiguous script type {kind}: multiple exported scripts share this name")
            continue
        key = kind, name.casefold()
        if key in stems and key not in names:
            if key in uncertain or (None, name.casefold()) in uncertain:
                errors.append(f"{kind} {name!r}: indeterminate, possible match in a skipped asset")
                continue
            path, actual = stems[key]
            errors.append(f"{kind} {name!r}: {path.as_posix()} has m_Name {actual!r}")
    return errors


def summary(path):
    doc, shipped = manifest(path)
    patches = doc.get("Patches", [])
    by_type = collections.Counter(short_type(p["GameAsset"]["asset"]["type"]) for p in patches)
    ops = collections.Counter(o["opId"] for o in doc.get("Ops", []))
    addressables = collections.Counter(short_type(a["BundleAsset"]["type"]) for a in doc.get("Addressables", []))
    extensions = collections.Counter(s.rsplit(".", 1)[-1] for s in shipped)
    hangars = sorted({h["hangarUnitJsonKey"] for o in doc.get("Ops", []) if o["opId"] == "OpAddAircraftToHangars"
                      for h in json.loads(o["payloadJson"]).get("hangars", [])})
    return {
        "mod": f'{doc.get("modName")} {doc.get("modVersion")} (game {doc.get("gameVersion", "?")}, schema {doc.get("schemaVersion")})',
        "assets shipped": len(shipped),
        "assets by extension": dict(extensions.most_common()),
        "patches into stock assets": len(patches),
        "patches by stock type": dict(by_type.most_common()),
        "operations": dict(ops.most_common()),
        "hangars": hangars,
        "addressables": dict(addressables.most_common()),
    }, doc, shipped


def text(value):
    if isinstance(value, dict):
        return ", ".join(f"{k} {v}" for k, v in value.items()) or "none"
    if isinstance(value, list):
        return ", ".join(value) or "none"
    return str(value)


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)
    show = commands.add_parser("show")
    show.add_argument("nobp")
    show.add_argument("--json", action="store_true", help="print the whole manifest and the shipped asset paths")
    diff = commands.add_parser("diff")
    diff.add_argument("mine")
    diff.add_argument("working")
    check = commands.add_parser("check-names")
    check.add_argument("nobp")
    check.add_argument("assets", type=Path)
    args = parser.parse_args()
    try:
        if args.command == "check-names":
            errors = check_names(manifest(args.nobp)[0], args.assets)
            for error in errors:
                print(error, file=sys.stderr)
            sys.exit(1 if errors else 0)
        if args.command == "show":
            rows, doc, shipped = summary(args.nobp)
            if args.json:
                json.dump({"manifest": doc, "shipped": shipped}, sys.stdout, indent=1)
                return
            for key, value in rows.items():
                print(f"{key}: {text(value)}")
            return
        mine, working = summary(args.mine)[0], summary(args.working)[0]
        for key in mine:
            print(f"{key}\n  mine:    {text(mine[key])}\n  working: {text(working[key])}")
    except (OSError, ValueError, KeyError, struct.error) as error:
        sys.exit(f"nobp_manifest: {error}")


if __name__ == "__main__":
    main()
