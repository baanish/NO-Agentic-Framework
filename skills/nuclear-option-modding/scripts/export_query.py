"""Query text assets in an AssetRipper Unity project export.

Set NO_EXPORT_ASSETS to the exported Assets folder or use --export.

    python export_query.py find CAS1
    python export_query.py prefab CAS1 --object hub_L --component PropFan
    python export_query.py asset MonoBehaviour/CAS1.asset
    python export_query.py refs MonoBehaviour/CAS1.asset
"""

import argparse
import hashlib
import json
import math
import os
import re
import shutil
import subprocess
import sys
import tempfile
from collections import defaultdict
from dataclasses import dataclass
from pathlib import Path


GUID = r"[0-9a-fA-F]{32}"
META_GUID = re.compile(rf"^guid: ({GUID})\s*$", re.MULTILINE)
MAIN_ID = re.compile(r"^  mainObjectFileID: (-?\d+)$", re.MULTILINE)
HEADER = re.compile(r"^--- !u!\d+ &(-?\d+)(?: stripped)?[ \t]*\n([^:\n]+):[ \t]*$", re.MULTILINE)
FIELD = re.compile(r'''("(?:\\.|[^"\\])*"|'(?:''|[^'])*'|[^{}\[\]:'"][^{}\[\]:]*):(?:[ \t]+(.*)|$)''')
FLOW_TOKEN = re.compile(r'''"(?:\\.|[^"\\])*"|'(?:''|[^'])*'|[{}\[\],:]|[^{}\[\],:'"\s]+''')
LOCAL_ID = re.compile(r"\{fileID:\s*(-?\d+)\}")
LINK_FIELDS = ("fileID", "guid", "type")


class QueryError(Exception):
    pass


def scalar(value):
    if not value:
        return None
    if value.startswith("'") and value.endswith("'"):
        return value[1:-1].replace("''", "'")
    try:
        result = json.loads(value)
        return value if isinstance(result, float) and not math.isfinite(result) else result
    except (ValueError, RecursionError):
        return value


def flow_value(value):
    tokens = iter(FLOW_TOKEN.findall(value))

    def read(token):
        if token not in ("{", "["):
            parts = [token]
            for token in tokens:
                if token in (",", "}", "]"):
                    return scalar(" ".join(parts)), token
                parts.append(token)
            raise ValueError("unterminated value")
        mapping = token == "{"
        result = {} if mapping else []
        end = "}" if mapping else "]"
        token = next(tokens)
        while token != end:
            if mapping:
                key = token
                if next(tokens) != ":":
                    raise ValueError("expected mapping key")
                item, token = read(next(tokens))
                result[str(scalar(key))] = item
            else:
                item, token = read(token)
                result.append(item)
            if token == ",":
                token = next(tokens)
            elif token != end:
                raise ValueError("expected collection end")
        return result, next(tokens, None)

    try:
        result, trailing = read(next(tokens))
        return result if trailing is None else value
    except (ValueError, StopIteration):
        return value


def yaml_fields(body):
    lines = [(len(line) - len(line.lstrip(" ")), line.lstrip(" ")) for line in body.splitlines()
             if line.strip() and not line.lstrip().startswith("#")]
    cursor = 0

    def block(indent):
        nonlocal cursor
        sequence = lines[cursor][1] == "-" or lines[cursor][1].startswith("- ")
        result = [] if sequence else {}
        while cursor < len(lines) and lines[cursor][0] == indent:
            line = lines[cursor][1]
            item = line == "-" or line.startswith("- ")
            if item != sequence:
                break
            cursor += 1
            if sequence:
                rest = line[2:]
                if FIELD.fullmatch(rest) or rest.startswith("- "):
                    lines[cursor - 1] = (indent + 2, rest)
                    cursor -= 1
                    result.append(block(indent + 2))
                else:
                    result.append(read_value(rest, indent))
            else:
                match = FIELD.fullmatch(line)
                if match is None:
                    raise QueryError(f"unsupported Unity YAML field {line[:100]!r}")
                key, value = match.groups()
                key = key.strip()
                if key.startswith(("'", '"')):
                    key = str(scalar(key))
                result[key] = read_value(value, indent, indentless=True)
        return result

    def read_value(value, indent, indentless=False):
        nonlocal cursor
        if not value:
            if cursor < len(lines):
                child_indent, child = lines[cursor]
                if child_indent > indent or (
                    indentless and child_indent == indent and (child == "-" or child.startswith("- "))
                ):
                    return block(child_indent)
            return None
        continuation = []
        while cursor < len(lines) and lines[cursor][0] > indent:
            continuation.append(lines[cursor][1])
            cursor += 1
        if re.fullmatch(r"[|>][1-9]?[+-]?", value):
            return ("\n" if value[0] == "|" else " ").join(continuation)
        if continuation:
            value = " ".join([value, *continuation])
        return flow_value(value) if value.startswith(("{", "[")) else scalar(value)

    result = block(lines[0][0]) if lines else {}
    if cursor < len(lines):
        raise QueryError(f"unsupported Unity YAML indentation near {lines[cursor][1][:100]!r}")
    return result


def local_id(body, field):
    match = re.search(rf"^  {field}: \{{fileID: *(-?\d+)\}}$", body, re.MULTILINE)
    return match[1] if match else "0"


@dataclass
class UnityObject:
    kind: str
    body: str

    def component_type(self, export):
        if self.kind != "MonoBehaviour":
            return self.kind
        match = re.search(rf"^  m_Script: [^\n]*\bguid: ({GUID})\b", self.body, re.MULTILINE)
        if match is None:
            return self.kind
        guid = match[1].lower()
        script = export.by_guid.get(guid)
        return script.stem if script and script.suffix.lower() == ".cs" else f"Script<{guid}>"


class UnityFile:
    def __init__(self, source, export, prefab=False):
        self.export = export
        self.objects = {}
        headers = list(HEADER.finditer(source))
        for i, header in enumerate(headers):
            end = headers[i + 1].start() if i + 1 < len(headers) else len(source)
            self.objects[header[1]] = UnityObject(header[2], source[header.end():end])
        self.paths = {}
        self.components = {}
        self.children = defaultdict(list)
        if prefab:
            self.build_tree()

    def build_tree(self):
        names = {}
        parents = {}
        children = {}
        owners = {}
        for file_id, obj in self.objects.items():
            if obj.kind == "GameObject":
                name = re.search(r"^  m_Name:[ ]*(.*)$", obj.body, re.MULTILINE)
                names[file_id] = str(scalar(name[1])) if name and name[1] else f"GameObject<{file_id}>"
                self.components[file_id] = re.findall(r"^  - component: \{fileID: (-?\d+)\}$",
                                                     obj.body, re.MULTILINE)
            if obj.kind in ("Transform", "RectTransform"):
                owners[file_id] = local_id(obj.body, "m_GameObject")
                parents[file_id] = local_id(obj.body, "m_Father")
                child_list = re.search(r"^  m_Children:\n((?:  - [^\n]+\n?)*)", obj.body, re.MULTILINE)
                children[file_id] = LOCAL_ID.findall(child_list[1]) if child_list else []

        by_parent = defaultdict(list)
        for transform, parent in parents.items():
            by_parent[parent].append(transform)

        def visit(transform, parent=None):
            owner = owners[transform]
            if owner not in names or owner in self.paths:
                return
            self.paths[owner] = names[owner] if parent is None else f"{self.paths[parent]}/{names[owner]}"
            if parent is not None:
                self.children[parent].append(owner)
            for child in dict.fromkeys(children[transform] + by_parent[transform]):
                if parents.get(child) == transform:
                    visit(child, owner)

        for transform, parent in parents.items():
            if parent not in parents or owners[parent] not in names:
                visit(transform)
        for owner, name in names.items():
            self.paths.setdefault(owner, name)

    def subtree(self, owner):
        yield owner
        for child in self.children[owner]:
            yield from self.subtree(child)

    def object_path(self, file_id):
        obj = self.objects[file_id]
        return self.paths.get(file_id if obj.kind == "GameObject" else local_id(obj.body, "m_GameObject"))

    def resolve_fields(self, value, show_all):
        if isinstance(value, dict):
            if "fileID" in value and all(key in LINK_FIELDS for key in value):
                file_id = str(value["fileID"])
                if file_id == "0":
                    return "none"
                if "guid" in value:
                    guid = str(value["guid"]).lower()
                    target = self.export.by_guid.get(guid)
                    return (f"{target.stem} ({self.export.main_type(target)})" if target else
                            f"unresolved GUID {guid}, fileID {file_id}")
                obj = self.objects.get(file_id)
                if obj is None:
                    return f"unresolved fileID {file_id}"
                kind = obj.component_type(self.export)
                name = re.search(r"^  m_Name:[ ]*(.+)$", obj.body, re.MULTILINE)
                path = self.object_path(file_id) or (name[1] if name else f"fileID {file_id}")
                return f"{path} ({kind})"
            return {key: self.resolve_fields(item, show_all) for key, item in value.items()}
        if isinstance(value, list):
            if not show_all and len(value) > 20:
                tail = f"{len(value) - 10} more items (pass --all)"
                return [self.resolve_fields(item, show_all) for item in value[:10]] + [tail]
            return [self.resolve_fields(item, show_all) for item in value]
        return value


class Export:
    def __init__(self, root):
        self.root = root
        self.files = []
        self.by_guid = {}
        self.types = {}
        for directory, _, names in os.walk(root):
            self.files.extend(Path(directory, name).relative_to(root) for name in names)
        self.files.sort(key=lambda path: (path.as_posix().casefold(), path.as_posix()))
        metas = [path for path in self.files if path.suffix.lower() == ".meta"]
        self.metadata = self.guid_index(metas)
        for asset, (guid, _) in self.metadata.items():
            self.by_guid.setdefault(guid, asset)

    def guid_index(self, metas):
        root_key = hashlib.sha256(os.fsencode(self.root)).hexdigest()
        cache = Path(tempfile.gettempdir(), f"no-export-query-v1-{root_key}.json")
        signature = hashlib.sha256()
        newest = 0
        for meta in metas:
            stat = (self.root / meta).stat()
            newest = max(newest, stat.st_mtime_ns)
            signature.update(os.fsencode(meta.as_posix()) + b"\0")
            signature.update(f"{stat.st_mtime_ns}/{stat.st_size}\n".encode())
        stamp = [newest, signature.hexdigest()]
        try:
            cached_stamp, entries = json.loads(cache.read_bytes())
            if cached_stamp == stamp:
                return {Path(asset): (guid, main_id) for asset, guid, main_id in entries}
        except (OSError, ValueError, TypeError):
            pass

        entries = []
        for meta in metas:
            source = (self.root / meta).read_bytes().decode("utf-8-sig", errors="replace").replace("\r\n", "\n")
            guid = META_GUID.search(source)
            if guid:
                main_id = MAIN_ID.search(source)
                entries.append((meta.with_suffix("").as_posix(), guid[1].lower(), main_id[1] if main_id else None))
        temp_path = None
        try:
            with tempfile.NamedTemporaryFile(mode="w", encoding="utf-8", dir=cache.parent, delete=False) as stream:
                temp_path = Path(stream.name)
                json.dump([stamp, entries], stream, separators=(",", ":"))
            temp_path.replace(cache)
        except OSError:
            if temp_path is not None:
                try:
                    temp_path.unlink()
                except OSError:
                    pass
        return {Path(asset): (guid, main_id) for asset, guid, main_id in entries}

    def choose(self, item, suffix=None):
        path = Path(item.replace("\\", "/"))
        explicit = path.is_absolute() or "/" in item.replace("\\", "/")
        if explicit:
            absolute = (self.root / path).resolve()
            try:
                path = absolute.relative_to(self.root)
            except ValueError:
                raise QueryError(f"path is outside the export: {item}") from None
        key = (path.as_posix() if explicit else path.name).casefold()
        matches = []
        for candidate in self.files:
            if candidate.suffix.lower() == ".meta" or (suffix and candidate.suffix.lower() != suffix):
                continue
            comparable = candidate if explicit else Path(candidate.name)
            if key in (comparable.as_posix().casefold(), comparable.with_suffix("").as_posix().casefold()):
                matches.append(candidate)
        if len(matches) > 1:
            raise QueryError(f"ambiguous name {item!r}; pass a path:\n" +
                             "\n".join(candidate.as_posix() for candidate in matches))
        if not matches:
            raise QueryError(f"no matching file: {item}")
        return matches[0]

    def main_type(self, path):
        if path not in self.types:
            fallback = path.parts[0] if len(path.parts) > 1 else "unknown"
            kind = "GameObject" if path.suffix.lower() == ".prefab" else fallback
            if path.suffix.lower() == ".cs":
                kind = "MonoScript"
            elif path.suffix.lower() not in (".prefab", ".meta"):
                main_id = self.metadata.get(path, (None, None))[1]
                if (self.root / path).is_file():
                    with (self.root / path).open(encoding="utf-8-sig", errors="replace") as stream:
                        source = stream.read(8192)
                    headers = list(HEADER.finditer(source))
                    if headers:
                        index = next((i for i, h in enumerate(headers) if h[1] == main_id), 0)
                        header = headers[index]
                        end = headers[index + 1].start() if index + 1 < len(headers) else len(source)
                        kind = UnityObject(header[2], source[header.end():end]).component_type(self)
            self.types[path] = kind
        return self.types[path]

    def read(self, path):
        return (self.root / path).read_text(encoding="utf-8-sig", errors="replace")

    def find(self, query):
        for path in self.files:
            if path.suffix.lower() in (".asset", ".prefab") and query.casefold() in path.name.casefold():
                yield dict(path=path.as_posix(), guid=self.metadata.get(path, (None, None))[0],
                           type=self.main_type(path))

    def prefab(self, args):
        path = self.choose(args.query, ".prefab")
        prefab = UnityFile(self.read(path), self, prefab=True)
        if not prefab.paths:
            raise QueryError(f"{path.as_posix()} has no text GameObjects to display")
        owners = prefab.paths
        if args.object:
            key = args.object.replace("\\", "/").strip("/").casefold()
            selected = [owner for owner, name in prefab.paths.items() if name.casefold() == key]
            if not selected:
                selected = [owner for owner, name in prefab.paths.items() if name.casefold().endswith("/" + key)]
            if len(selected) > 1:
                raise QueryError(f"ambiguous object {args.object!r}; pass a transform path:\n" +
                                 "\n".join(prefab.paths[owner] for owner in selected))
            if not selected:
                raise QueryError(f"no matching object: {args.object}")
            owners = prefab.subtree(selected[0])
        for owner in owners:
            name = prefab.paths[owner]
            components = [(prefab.objects[file_id].component_type(self), prefab.objects[file_id])
                          if file_id in prefab.objects else (f"fileID<{file_id}>", None)
                          for file_id in prefab.components[owner]]
            if args.component:
                for kind, component in components:
                    if component and kind.casefold() == args.component.casefold():
                        fields = prefab.resolve_fields(yaml_fields(component.body), args.all)
                        yield dict(object=name, component=kind, fields=fields)
            else:
                yield dict(object=name, components=[kind for kind, _ in components])

    def asset(self, args):
        path = self.choose(args.query, ".asset")
        asset = UnityFile(self.read(path), self)
        if not asset.objects:
            raise QueryError(f"{path.as_posix()} has no Unity YAML objects (binary assets are unsupported)")
        for file_id, obj in asset.objects.items():
            fields = asset.resolve_fields(yaml_fields(obj.body), args.all)
            yield dict(path=path.as_posix(), fileID=file_id, type=obj.component_type(self), fields=fields)

    def refs(self, item):
        guid = item.lower()
        if not re.fullmatch(GUID, guid):
            path = self.choose(item)
            if path not in self.metadata:
                raise QueryError(f"no .meta GUID for {path.as_posix()}")
            guid = self.metadata[path][0]
        pattern = re.compile(rf"(?<![0-9a-f]){guid}(?![0-9a-f])", re.IGNORECASE)
        rg = shutil.which("rg")
        paths = self.files
        if rg:
            scan = subprocess.run([rg, "--no-config", "--hidden", "--no-ignore", "--files-with-matches",
                                   "--null", "--ignore-case", "--fixed-strings", guid, "."],
                                  cwd=self.root, capture_output=True)
            if scan.returncode not in (0, 1):
                raise QueryError(scan.stderr.decode(errors="replace").strip() or "ripgrep failed")
            paths = sorted(Path(os.fsdecode(path)) for path in scan.stdout.split(b"\0") if path)
        for path in paths:
            if not rg:
                data = (self.root / path).read_bytes()
                if b"\0" in data or guid.encode() not in data.lower():
                    continue
            source = self.read(path) if rg else data.decode("utf-8-sig", errors="replace").replace("\r\n", "\n")
            if path.suffix.lower() == ".meta":
                source = META_GUID.sub("", source, count=1)
            if not pattern.search(source):
                continue
            prefab = path.suffix.lower() == ".prefab"
            unity = UnityFile(source, self, prefab=prefab)
            if unity.objects:
                for file_id, obj in unity.objects.items():
                    if pattern.search(obj.body):
                        fields = yaml_fields(obj.body)
                        for field in reference_fields(fields, pattern):
                            result = dict(path=path.as_posix(), field=field)
                            if prefab:
                                result.update(object=unity.object_path(file_id), component=obj.component_type(self))
                            yield result
            else:
                try:
                    fields = json.loads(source) if source.lstrip().startswith(("{", "[")) else yaml_fields(source)
                except (QueryError, ValueError):
                    fields = {f"line {number}": line for number, line in enumerate(source.splitlines(), 1)
                              if pattern.search(line)}
                for field in reference_fields(fields, pattern):
                    yield dict(path=path.as_posix(), field=field)


def reference_fields(value, pattern, path=""):
    if isinstance(value, dict):
        if "fileID" in value and pattern.fullmatch(str(value.get("guid", ""))):
            yield path
        else:
            for key, item in value.items():
                yield from reference_fields(item, pattern, f"{path}.{key}" if path else key)
    elif isinstance(value, list):
        for i, item in enumerate(value):
            yield from reference_fields(item, pattern, f"{path}[{i}]")
    elif isinstance(value, str):
        for _ in pattern.finditer(value):
            yield path


def print_record(record):
    if "fields" in record:
        if "component" in record:
            print(f"{record['object']}\t{record['component']}")
        else:
            print(f"{record['path']}\t{record['type']}\tfileID {record['fileID']}")
        for key, value in record["fields"].items():
            if not isinstance(value, str) or any(char in value for char in "\n\r\t"):
                value = json.dumps(value, ensure_ascii=False)
            print(f"{key}: {value}")
    elif "components" in record:
        print(f"{record['object']}\t{', '.join(record['components'])}")
    elif "field" in record:
        location = [] if "component" not in record else [record["object"] or "unattached", record["component"]]
        print("\t".join([record["path"], *location, record["field"]]))
    else:
        print(f"{record['path']}\t{record['guid'] or 'no GUID'}\t{record['type']}")


def main():
    common = argparse.ArgumentParser(add_help=False, argument_default=argparse.SUPPRESS)
    common.add_argument("--export", metavar="ASSETS")
    common.add_argument("--json", action="store_true")
    common.add_argument("--all", action="store_true", help="show every array item and every reference")
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0], parents=[common])
    commands = parser.add_subparsers(dest="command", required=True)
    for command, help_text in (
        ("find", "find assets and prefabs by filename"),
        ("prefab", "show the object tree or component fields"),
        ("asset", "show the fields of an asset"),
        ("refs", "find references to an asset or GUID"),
    ):
        sub = commands.add_parser(command, parents=[common], help=help_text)
        sub.add_argument("query", metavar="text" if command == "find" else "name_or_path")
        if command == "prefab":
            sub.add_argument("--object")
            sub.add_argument("--component")
    args = parser.parse_args()
    root_arg = getattr(args, "export", None) or os.environ.get("NO_EXPORT_ASSETS")
    if not root_arg:
        print("export root required: pass --export <Assets folder> or set NO_EXPORT_ASSETS", file=sys.stderr)
        return 2
    try:
        root = Path(root_arg).expanduser().resolve()
        if not root.is_dir():
            raise QueryError(f"export root is not a directory: {root}")
        export = Export(root)
        args.all = getattr(args, "all", False)
        if args.command == "find":
            records = export.find(args.query)
        elif args.command == "refs":
            records = export.refs(args.query)
        elif args.command == "prefab":
            records = export.prefab(args)
        else:
            records = export.asset(args)
        if getattr(args, "json", False):
            print(json.dumps(list(records), ensure_ascii=False, indent=2))
        else:
            per_file = defaultdict(int)
            for record in records:
                if args.command == "refs" and not args.all:
                    per_file[record["path"]] += 1
                    if per_file[record["path"]] > 3:
                        continue
                print_record(record)
            for path, count in per_file.items():
                if count > 3:
                    print(f"{path}	{count - 3} more references in this file (pass --all)")
    except (QueryError, OSError) as exc:
        print(exc, file=sys.stderr)
        return 2
    return 0


if __name__ == "__main__":
    sys.exit(main())
