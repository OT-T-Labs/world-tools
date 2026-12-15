# What the package ships must describe the code only: no world's name, no request, no date, no story of a change, no
# name of a script a file came from, and no en or em dash. Lists every line that breaks this and exits 1 when there
# is one.
#   python Tools~/check_comments.py [--summary]
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SHIPPED = (".cs", ".shader", ".cginc", ".hlsl", ".md", ".json", ".asmdef")
NOT_SHIPPED = {"CLAUDE.md", "CHANGELOG.md"}
RULES = [
    ("a world's name", re.compile(r"Appartment|Apartment|Cyrus|City Streets|CityStreets", re.I)),
    ("a request", re.compile(r"\buser\b", re.I)),
    ("a date", re.compile(r"\b20\d\d-\d\d-\d\d\b")),
    ("a round", re.compile(r"\bround \d+", re.I)),
    ("a source script", re.compile(r"port_\w+\.py|COPY of|MADE by|Do not edit here")),
    ("a dash", re.compile("[" + chr(0x2013) + chr(0x2014) + "]")),
]


def files():
    for f in sorted(ROOT.rglob("*")):
        rel = f.relative_to(ROOT)
        if not f.is_file() or f.suffix not in SHIPPED or f.name in NOT_SHIPPED:
            continue
        if any(part.startswith(".") or part.endswith("~") for part in rel.parts):
            continue
        yield f, rel


def main():
    summary = "--summary" in sys.argv
    total = 0
    per_rule = {}
    for f, rel in files():
        hits = []
        for i, line in enumerate(f.read_text(encoding="utf-8", errors="replace").splitlines(), 1):
            for what, rx in RULES:
                if rx.search(line):
                    hits.append((i, what, line.strip()))
                    per_rule[what] = per_rule.get(what, 0) + 1
                    break
        if not hits:
            continue
        total += len(hits)
        if summary:
            print(f"{len(hits):4d}  {rel.as_posix()}")
        else:
            for i, what, line in hits:
                print(f"{rel.as_posix()}:{i}: {what}: {line[:150]}")
    print(f"{total} lines" + ("" if not per_rule else " (" + ", ".join(f"{n} {w}" for w, n in sorted(per_rule.items())) + ")"))
    sys.exit(1 if total else 0)


main()
