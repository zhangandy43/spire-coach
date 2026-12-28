"""Checks the two languages of the mod: every text a player can see goes through Texts.T("...") with the Chinese text as its key, and Texts.cs holds the English one.

    python check_texts.py [FOLDER_WITH_SOURCES] [--texts Texts.cs] [--todo]      exit code 1 when something has to be repaired
    python check_texts.py --list FOLDER                                         every text constant with Chinese in it (to collect them)

Lists  1. T("...") without a translation (also a T whose key is no plain constant: such a key cannot be checked)
       2. translations nobody uses
       3. Chinese text in the sources that does not go through T
       4. translations whose {0}, {1} ... differ from those of the Chinese text, calls with too few values, Chinese left in the English text
--todo prints lines ready for Texts.cs for every missing translation.

The sources are read as text: comments are skipped, constants of every kind are understood ("", @"", $"", raw strings, constants inside the holes of $"").
A line that is Chinese on purpose (it compares with a text of the game, for example) carries the comment  // zh-ok: reason
"""
import re
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
CHINESE = re.compile(r"[\u3001-\u303f\u3400-\u4dbf\u4e00-\u9fff\uff00-\uffef]")
HOLE = re.compile(r"\{(\d+)(?:[,:][^{}]*)?\}")
ESCAPE = {"n": "\n", "t": "\t", "r": "\r", "0": "\0", '"': '"', "\\": "\\", "'": "'", "a": "\a", "b": "\b", "f": "\f", "v": "\v"}


class Text:
    """One constant: its value (holes of $"" shown as {...}), where it stands and what stands around it."""
    def __init__(self, value, start, end, line, dollar):
        self.value, self.start, self.end, self.line, self.dollar = value, start, end, line, dollar


def unescape(s):
    def one(m):
        x = m.group(1)
        return chr(int(x[1:], 16)) if x[0] in "uUx" and len(x) > 1 else ESCAPE.get(x, x)
    return re.sub(r"\\(u[0-9a-fA-F]{4}|U[0-9a-fA-F]{8}|x[0-9a-fA-F]{1,4}|.)", one, s)


def constants(src):
    """(texts, code): every string constant, and the source with comments and constants blanked (same length), to look at the code around a constant."""
    out, code = [], list(src)

    def blank(a, b):
        for k in range(a, b):
            if code[k] != "\n":
                code[k] = " "

    def string(i):
        """A constant starting at i ($, @ or "); returns the place behind it."""
        start, dollars, verbatim = i, 0, False
        while src[i] in "$@":
            dollars += src[i] == "$"
            verbatim |= src[i] == "@"
            i += 1
        q = 0
        while src[i + q:i + q + 1] == '"':
            q += 1
        raw = q >= 3
        i += q if raw else 1
        if q == 2:
            out.append(Text("", start, i + 1, src.count("\n", 0, start) + 1, bool(dollars)))
            return i + 1
        value, holes = [], []
        while True:
            if raw and src.startswith('"' * q, i):
                i += q
                break
            c = src[i]
            if not raw and c == '"':
                if verbatim and src[i + 1:i + 2] == '"':
                    value.append('"')
                    i += 2
                    continue
                i += 1
                break
            if not raw and not verbatim and c == "\\":
                m = re.compile(r"\\(u[0-9a-fA-F]{4}|U[0-9a-fA-F]{8}|x[0-9a-fA-F]{1,4}|.)", re.S).match(src, i)
                value.append(unescape(m.group(0)))
                i = m.end()
                continue
            if dollars and c == "{":
                if not raw and src[i + 1] == "{":
                    value.append("{")
                    i += 2
                    continue
                n = max(dollars, 1) if raw else 1
                if not raw or src.startswith("{" * n, i):
                    a = i
                    i = scan(i + n, "}")
                    holes.append((a, i + n))
                    value.append("{…}")
                    i += n
                    continue
            if dollars and not raw and src.startswith("}}", i):
                value.append("}")
                i += 2
                continue
            value.append(c)
            i += 1
        out.append(Text("".join(value), start, i, src.count("\n", 0, start) + 1, bool(dollars)))
        # the code inside the holes stays readable
        at = start
        for a, b in holes:
            blank(at, a + 1)
            at = b - 1
        blank(at, i)
        return i

    def scan(i, stop=None):
        """Code from i on; with stop: until that closing bracket of this level."""
        depth = 0
        while i < len(src):
            c = src[i]
            if src.startswith("//", i):
                e = src.find("\n", i)
                e = len(src) if e < 0 else e
                blank(i, e)
                i = e
            elif src.startswith("/*", i):
                e = src.find("*/", i) + 2
                blank(i, e)
                i = e
            elif c == "'":
                m = re.compile(r"'(\\.[^']*|[^'\\])'").match(src, i)
                if m and CHINESE.search(m.group(0)) and src[:i].rstrip()[-2:] not in (">=", "<="):   # a limit of the alphabet, no text
                    out.append(Text(m.group(1), i, m.end(), src.count("\n", 0, i) + 1, False))
                e = m.end() if m else i + 1
                blank(i, e)
                i = e
            elif c == '"' or (c in "$@" and re.compile(r'[$@]+"').match(src, i)):
                i = string(i)
            elif stop and c in "({[":
                depth += 1
                i += 1
            elif stop and c in ")}]":
                if depth == 0 and c == stop:
                    return i
                depth -= 1
                i += 1
            else:
                i += 1
        return i

    scan(0)
    out.sort(key=lambda t: t.start)
    return out, "".join(code)


def values(code, i):
    """Number of arguments from i (behind the key) to the closing bracket of the call; None when a list is handed over whole."""
    depth, n, any_ = 0, 0, False
    while i < len(code):
        c = code[i]
        if c in "([{":
            depth += 1
        elif c in ")]}":
            if depth == 0:
                return n
            depth -= 1
        elif c == "," and depth == 0:
            n += 1
        i += 1
    return n


def dictionary(path):
    """Texts.cs: { "Chinese", "English" } or ["Chinese"] = "English". Returns {Chinese: (English, line)} and the keys that stand there twice."""
    src = path.read_text(encoding="utf-8-sig")
    texts, code = constants(src)
    pairs, twice = {}, []
    for a, b in zip(texts, texts[1:]):
        between = code[a.end:b.start].strip()
        if between in (",", "] =") and code[:a.start].rstrip()[-1:] in ("{", "["):
            if a.value in pairs:
                twice.append((a.value, a.line))
            pairs[a.value] = (b.value, a.line)
    return pairs, twice


def main():
    args = sys.argv[1:]
    sys.stdout.reconfigure(encoding="utf-8")
    if args[:1] == ["--list"]:
        for f in sorted(Path(args[1]).glob("*.cs")):
            for t in constants(f.read_text(encoding="utf-8-sig"))[0]:
                if CHINESE.search(t.value):
                    print(f"{f.name}:{t.line}\t{'$' if t.dollar else ' '}\t{t.value!r}")
        return 0
    todo = "--todo" in args
    args = [a for a in args if a != "--todo"]
    where = None
    if "--texts" in args:
        k = args.index("--texts")
        where = Path(args[k + 1])
        del args[k:k + 2]
    folder = Path(args[0]) if args else HERE.parent
    where = where or next(folder.rglob("Texts.cs"))
    english, twice = dictionary(where)
    missing, outside, wrong, used, calls, unclear = {}, [], [], set(), 0, []
    for f in sorted(folder.rglob("*.cs")):
        if f.resolve() == where.resolve():
            continue
        src = f.read_text(encoding="utf-8-sig")
        lines = src.split("\n")
        texts, code = constants(src)
        starts = {t.start: t for t in texts}
        through = set()
        for m in re.finditer(r"(?<![\w.])(?:Texts\s*\.\s*)?T\s*\(", code):
            if re.search(r"\b(static|void|string|bool|int)\s+$", code[:m.start()]):
                continue                                  # the method itself, or another one of that name
            i = m.end()
            while i < len(src) and src[i].isspace():
                i += 1
            # the key may be a choice between constants: T(a ? "x" : "y", ...)
            depth, e = 0, i
            while e < len(code) and not (depth == 0 and code[e] in ",)"):
                depth += (code[e] in "([{") - (code[e] in ")]}")
                e += 1
            keys = [t for t in texts if i <= t.start < e and code[i:e].strip() == ""] or [t for t in texts if i <= t.start < e and CHINESE.search(t.value)]
            line = src.count("\n", 0, m.start()) + 1
            if not keys or code[i:e].strip() and "?" not in code[i:e]:
                if "zh-ok" not in lines[line - 1]:
                    unclear.append(f"{f.name}:{line}: {src[m.start():min(e, m.start() + 90)].strip()}")
                    for t in keys:
                        through.add(t.start)
                continue
            n = values(code, e)
            for t in keys:
                calls += 1
                through.add(t.start)
                used.add(t.value)
                need = max((int(x) for x in HOLE.findall(t.value)), default=-1) + 1
                if t.dollar:
                    unclear.append(f"{f.name}:{t.line}: the key is a $ text, its value changes: {t.value!r}")
                elif t.value not in english:
                    missing.setdefault(t.value, f"{f.name}:{t.line}")
                if n < need:
                    wrong.append(f"{f.name}:{t.line}: {need} values wanted, {n} given: {t.value!r}")
        for t in texts:
            if t.start not in through and CHINESE.search(t.value) and "zh-ok" not in lines[t.line - 1]:
                outside.append(f"{f.name}:{t.line}: {t.value!r}")
    for zh, (en, line) in english.items():
        if sorted(set(HOLE.findall(zh))) != sorted(set(HOLE.findall(en))):
            wrong.append(f"{where.name}:{line}: the places for values differ: {zh!r} / {en!r}")
        if re.search(r"[\u3400-\u9fff]", en):
            wrong.append(f"{where.name}:{line}: Chinese in the English text: {en!r}")
        if HOLE.findall(zh) and re.search(r"[{}]", HOLE.sub("", zh) + HOLE.sub("", en)):
            wrong.append(f"{where.name}:{line}: a brace that is no place for a value would stop string.Format: {zh!r}")
        if not en.strip() and zh.strip():
            wrong.append(f"{where.name}:{line}: empty English text for {zh!r}")
    wrong += [f"{where.name}:{line}: stands there twice: {zh!r}" for zh, line in twice]
    unused = [zh for zh in english if zh not in used]
    quote = lambda s: '"' + s.replace("\\", "\\\\").replace('"', '\\"').replace("\n", "\\n") + '"'
    for title, rows in (("T without a translation", [f"{w}: {z!r}" for z, w in missing.items()]), ("keys that cannot be checked", unclear), ("translations nobody uses", [repr(z) for z in unused]),
                        ("Chinese text that does not go through T", outside), ("wrong", wrong)):
        print(f"== {title}: {len(rows)}")
        for r in rows:
            print("  ", r)
    if todo:
        print("== lines for Texts.cs")
        for z in missing:
            print(f"        [{quote(z)}] = \"\",")
    print(f"{calls} calls of T with {len(used)} different texts, {len(english)} translations")
    return 1 if missing or unclear or outside or wrong or unused else 0


if __name__ == "__main__":
    sys.exit(main())
