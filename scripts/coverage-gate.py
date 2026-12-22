#!/usr/bin/env python3
"""Fail closed on missing coverage and compare exact repository source lines."""
import argparse
import hashlib
import json
import re
import stat
import subprocess
import sys
import xml.etree.ElementTree as ET
from pathlib import Path, PureWindowsPath
from functools import lru_cache

# Git and XML are independently bounded. Only direct class-line rows are counted.
MAX_XML = 32 * 1024 * 1024
MAX_ROWS = 2_000_000
SOURCE = re.compile(r"src/[^\x00-\x1f]+\.cs\Z", re.IGNORECASE)
SHA = re.compile(r"[0-9a-f]{40}\Z")
HUNK = re.compile(rb"^@@ -[0-9]+(?:,[0-9]+)? \+([0-9]+)(?:,([0-9]+))? @@", re.MULTILINE)


def git(repo, *arguments):
    proc = subprocess.run(["git", "-C", str(repo), "--literal-pathspecs", *arguments],
                          check=True, capture_output=True, timeout=60)
    if len(proc.stdout) > MAX_XML:
        raise ValueError("Git evidence exceeds its bound")
    return proc.stdout


def revision(repo, text):
    if not SHA.fullmatch(text):
        raise ValueError("Coverage revisions must be full commit SHAs")
    if git(repo, "rev-parse", "--verify", text + "^{commit}").decode().strip() != text:
        raise ValueError("Coverage revision is not the named commit")
    return text


def files(repo, commit):
    names = [s.decode("utf-8") for s in git(repo, "ls-tree", "-r", "-z", "--name-only", commit, "--", "src").split(b"\0") if s]
    result = {}
    for path in names:
        if not SOURCE.fullmatch(path):
            continue
        if path.casefold() in result:
            raise ValueError("Case-colliding source paths are unsupported")
        result[path.casefold()] = path
    if not result:
        raise ValueError("No versioned production C# source files found")
    return result


def normalize(text):
    # Windows accepts both slash forms; slash-normalize without resolving links.
    return text.replace("\\", "/").rstrip("/")


@lru_cache(maxsize=8)
def canonical_roots(checkout):
    return {normalize(str(checkout.absolute())), normalize(str(checkout.resolve()))}


def source_name(name, sources, checkout, inventory):
    name = normalize(name)
    checkout_roots = canonical_roots(checkout)

    def relative(value):
        for root in checkout_roots:
            if value.casefold().startswith(root.casefold() + "/"):
                return value[len(root) + 1:]
        return value[3:] if value.startswith("/_/") else value
    if not name or any(p in (".", "..", "") for p in name.strip("/").split("/")):
        raise ValueError("Invalid Cobertura source filename")
    rooted_name = PureWindowsPath(name).drive or name.startswith("/")
    candidates = [name] if rooted_name else [name, *(f"{src}/{name}" for src in sources)]
    found = set()
    for value in candidates:
        value = relative(value)
        if (match := inventory.get(value.casefold())) is not None:
            found.add(match)
    if len(found) > 1:
        raise ValueError("Ambiguous source filename mapping")
    if found:
        return found.pop()
    # Default Coverlet exclusions cover test assemblies. Generated files
    # (e.g. WPF obj output) and auxiliary test executables are not project source.
    for raw in candidates:
        value = relative(raw)
        if SOURCE.fullmatch(value) and "/obj/" not in value.lower() and "/bin/" not in value.lower():
            raise ValueError("Cobertura reports a non-versioned production source")
    return None


def integer(s, lower, upper):
    if s is None or not re.fullmatch(r"[0-9]{1,12}", s) or not lower <= int(s) <= upper:
        raise ValueError("Invalid Cobertura line count, number or hit count")
    return int(s)


def load_reports(paths, checkout, inventory, *, expected_count=4):
    if expected_count not in (4, 5) or len(paths) != expected_count:
        raise ValueError("Exactly four validated and distinct reports are required for ordinary tests; five with native proof")
    combined = {}
    digests = set()
    row_count = 0
    for path in paths:
        info = path.lstat()
        if not stat.S_ISREG(info.st_mode) or not 0 < info.st_size <= MAX_XML:
            raise ValueError("Coverage file is not an ordinary, bounded file")
        raw = path.read_bytes()
        if len(raw) > MAX_XML:
            raise ValueError("Coverage file exceeded its bound")
        digest = hashlib.sha256(raw).digest()
        if digest in digests:
            raise ValueError("Duplicate coverage report contents")
        digests.add(digest)
        decoded = raw.decode("utf-8-sig")
        if re.search(r"<!\s*(?:DOCTYPE|ENTITY)\b", decoded, re.IGNORECASE):
            raise ValueError("DTD and entity declarations are not permitted")
        root = ET.fromstring(decoded)
        if root.tag != "coverage":
            raise ValueError("Not a Cobertura coverage report")
        declared = integer(root.get("lines-valid"), 1, MAX_ROWS)
        declared_hits = integer(root.get("lines-covered"), 0, declared)
        sources = list(dict.fromkeys(normalize(s.text.strip()) for s in root.findall("./sources/source") if s.text and s.text.strip()))
        if len(sources) > 128:
            raise ValueError("Too many source directories in coverage report")
        did_measure = False
        valid_rows = hit_rows = 0
        for cls in root.findall("./packages/package/classes/class"):
            name = source_name(cls.attrib.get("filename", ""), sources, checkout, inventory)
            for line in cls.findall("./lines/line"):
                row_count += 1
                if row_count > MAX_ROWS:
                    raise ValueError("Too many measured rows")
                number = integer(line.get("number"), 1, 2_000_000)
                is_hit = integer(line.get("hits"), 0, 999_999_999_999) > 0
                valid_rows += 1
                hit_rows += is_hit
                if name:
                    did_measure = True
                    key = (name, number)
                    combined[key] = combined.get(key, False) or is_hit
        if (valid_rows, hit_rows) != (declared, declared_hits):
            raise ValueError("Cobertura totals do not match the class lines")
        if not did_measure:
            raise ValueError("Coverage report has no measured production source")
    return combined


def changed_ranges(repo, old, new, inventory):
    # Renames deliberately count as new files. It is conservative and keeps
    # ownership/path changes from silently dropping their patch checks.
    names = git(repo, "diff", "--no-renames", "--name-only", "-z", "--diff-filter=AMT",
                old, new, "--", "src").split(b"\0")
    changed = {}
    for raw in names:
        path = raw.decode("utf-8")
        if path not in inventory.values():
            continue
        delta = git(repo, "diff", "--no-ext-diff", "--no-textconv", "--no-renames",
                    "--unified=0", old, new, "--", path)
        if b"Binary files " in delta or b"GIT binary patch" in delta:
            raise ValueError("A changed production source has no text diff")
        ranges = [(int(a), int(b or b"1")) for a, b in HUNK.findall(delta)]
        nonempty = [(i, i + n) for i, n in ranges if n]
        if nonempty:
            changed[path] = nonempty
    return changed


def compare(old, new, changes):
    if not old or not new:
        raise ValueError("Missing measured base or head coverage")
    op, np = len(old), len(new)
    oh, nh = sum(old.values()), sum(new.values())
    if not oh or not nh:
        raise ValueError("Missing executed production lines")
    patch_files = {path: [0, 0] for path in changes}
    for (path, number), hit in new.items():
        if any(start <= number < end for start, end in changes.get(path, ())):
            patch_files[path][0] += hit
            patch_files[path][1] += 1
    patch_hits = sum(hit for hit, _ in patch_files.values())
    patch_lines = sum(lines for _, lines in patch_files.values())
    # If an entire touched source file vanishes from reporting, a patch score
    # cannot distinguish excluded code from no executable lines. Require review.
    missed = changes.keys() - {name for name, _ in new}
    if missed:
        raise ValueError("Changed production sources are missing from coverage: " + ", ".join(sorted(missed)))
    patch_pass = patch_lines == 0 or 100 * patch_hits >= 60 * patch_lines
    project_pass = 100 * (oh * np - nh * op) <= op * np
    return {
        "base": {"covered": oh, "measured": op},
        "head": {"covered": nh, "measured": np},
        "delta_percentage_points": round(100 * (nh / np - oh / op), 4),
        "patch": {"covered": patch_hits, "measured": patch_lines, "applicable": patch_lines > 0},
        "changed_files": {path: {"covered": hit, "measured": lines}
                          for path, (hit, lines) in sorted(patch_files.items())},
        "project_pass": project_pass,
        "patch_pass": patch_pass,
        "passed": patch_pass and project_pass,
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--repository", type=Path, required=True)
    parser.add_argument("--baseline-checkout", type=Path, required=True)
    parser.add_argument("--base", required=True)
    parser.add_argument("--head", required=True)
    parser.add_argument("--base-reports", nargs=5, type=Path, required=True)
    parser.add_argument("--head-reports", nargs=5, type=Path, required=True)
    args = parser.parse_args()
    try:
        base = revision(args.repository, args.base)
        head = revision(args.repository, args.head)
        git(args.repository, "merge-base", "--is-ancestor", base, head)
        if git(args.baseline_checkout, "rev-parse", "HEAD").decode().strip() != base or git(args.repository, "rev-parse", "HEAD").decode().strip() != head:
            raise ValueError("The report checkout HEADs do not match the claimed commits")
        old = load_reports(args.base_reports, args.baseline_checkout, files(args.repository, base), expected_count=5)
        inventory = files(args.repository, head)
        new = load_reports(args.head_reports, args.repository, inventory, expected_count=5)
        if not all(any(name == "src/CtxDrop/Program.cs" for name, _ in report) for report in (old, new)):
            raise ValueError("Windows application symbols are missing; build both sides with DebugType=portable")
        missing = {name for name, _ in old}.intersection(inventory.values()) - {name for name, _ in new}
        if missing:
            raise ValueError("Base-measured sources vanished from head coverage: " + ", ".join(sorted(missing)))
        result = compare(old, new, changed_ranges(args.repository, base, head, inventory))
        result.update(base_commit=base, head_commit=head)
    except (OSError, RuntimeError, subprocess.SubprocessError, ValueError, ET.ParseError) as exc:
        # Do not emit report bodies or CI environment details.
        print(f"Coverage evidence rejected: {exc}", file=sys.stderr)
        return 2
    print(json.dumps(result, indent=2))
    return 0 if result["passed"] else 1


if __name__ == "__main__":
    sys.exit(main())
