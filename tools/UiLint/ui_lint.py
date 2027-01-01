#!/usr/bin/env python3
"""Static checks for the WPF project, because it cannot be compiled on every machine.
Checks: XAML well-formedness, x:Class ↔ code-behind, event handlers exist, StaticResource/DynamicResource keys exist,
{loc:T Key} / Loc keys exist in BOTH languages, {Binding Path} names exist on some view model / row type, TR and EN strings match."""
import re, sys, glob, os, xml.dom.minidom

ROOT = os.path.join(os.path.dirname(__file__), "..", "..")
APP = os.path.join(ROOT, "src", "VeyraUI.App")
PRES = os.path.join(ROOT, "src", "VeyraUI.Presentation")
errors, warnings = [], []
def err(m): errors.append(m)
def warn(m): warnings.append(m)

read = lambda p: open(p, encoding="utf-8").read()
xamls = sorted(glob.glob(APP + "/**/*.xaml", recursive=True))
cs_app = {p: read(p) for p in glob.glob(APP + "/**/*.cs", recursive=True)}
cs_pres = {p: read(p) for p in glob.glob(PRES + "/**/*.cs", recursive=True)}

# ---------- strings ----------
strings_src = read(os.path.join(PRES, "Infrastructure", "Strings.cs"))
def table(name):
    m = re.search(name + r"\s*=\s*new\(?\)?\s*\{(.*?)\n    \};", strings_src, re.S)
    return dict(re.findall(r'\["([A-Za-z0-9_]+)"\]\s*=\s*"((?:[^"\\]|\\.)*)"', m.group(1))) if m else {}
tr, en = table("Tr"), table("En")
if not tr or not en: err("Strings.cs: could not read the Tr/En tables")
for k in sorted(set(tr) ^ set(en)): err(f"string key only in one language: {k}")
for k in set(tr) & set(en):
    ph = lambda s: sorted(re.findall(r"\{\d+\}", s))
    if ph(tr[k]) != ph(en[k]): err(f"placeholder mismatch between TR and EN: {k}")
    if not tr[k].strip() or not en[k].strip(): err(f"empty text: {k}")
keys = set(en)

# keys used from C# (static) and patterns built dynamically
used = set()
for p, s in cs_pres.items():
    if p.endswith("Strings.cs"): continue
    used |= set(re.findall(r'\b(?:T|F|Text|Fmt)\("([A-Za-z0-9_]+)"', s))
    used |= set(re.findall(r'(?:NotifyKey|ConfirmAsync|RunBusyAsync(?:<\w+>)?)\(\s*"([A-Za-z0-9_]+)"', s))
    used |= set(re.findall(r'ConfirmAsync\("[A-Za-z0-9_]+",[^;]*?,\s*"([A-Za-z0-9_]+)"', s))
    used |= set(re.findall(r'TitleKey\s*=>\s*"([A-Za-z0-9_]+)"', s))
    used |= set(re.findall(r'new\("[a-z]+",\s*"([A-Za-z0-9_]+)"', s))                    # nav items
    used |= set(re.findall(r'(?:Item\.Kind == "move" \? )"([A-Za-z0-9_]+)"', s))
for p, s in cs_pres.items():
    used |= set(re.findall(r'"(Toast[A-Za-z]+|Err[A-Za-z_]+|Busy[A-Za-z]+|Confirm[A-Za-z]+|Undo[A-Za-z]+|Restore[A-Za-z]+)"', s))
for what in ["Skip_" + x for x in "Unknown LowConfidence NeedsChoice Shared Missing AlreadyPlaced Conflict PathTooLong NotTracked".split()] + \
            ["Kind_" + x for x in "Unknown Program Game Launcher WebApp".split()] + \
            ["Err_" + x for x in "InvalidName DuplicateName FolderNotFound ShortcutNotFound CycleDetected FolderNotEmpty TooDeep PathTooLong ReorderMismatch EntityNotFound EntityInUse InvalidRuleFile InvalidArchive".split()]:
    used.add(what)
# both branches of a ternary key choice: T(x ? "A" : "B"), NotifyKey(x ? "A" : "B", ...)
for p, s in cs_pres.items():
    for a, b in re.findall(r'\b(?:T|F|NotifyKey)\([^;()]*?\?\s*"([A-Za-z0-9_]+)"\s*:\s*"([A-Za-z0-9_]+)"', s): used |= {a, b}
    for a, b, c in re.findall(r'ConfidenceLevel\.High => "(\w+)", ConfidenceLevel\.Medium => "(\w+)", _ => "(\w+)"', s): used |= {a, b, c}
    for a, b in re.findall(r'\? "(NewFolderTitle)" : "(NewSubfolderTitle)"', s): used |= {a, b}
    for a, b, c in re.findall(r'\? "(LocShared)" : [^;]*?\? "(LocManaged)" : "(LocDesktop)"', s): used |= {a, b, c}
used = {k for k in used if not k.endswith("_")}   # "Err_" + code: the concrete keys are listed above
for k in sorted(used - keys):
    if k in ("Item[]",): continue
    err(f"C# uses missing string key: {k}")

# ---------- XAML ----------
all_keys = set()
for p in xamls:
    all_keys |= set(re.findall(r'x:Key="([^"]+)"', read(p)))
all_keys |= {"BoolToVis", "InvBoolToVis", "NullToCollapsed", "ZeroToVisible", "ToastBrushConverter"}

def props_of_viewmodels():
    names = set()
    for s in cs_pres.values():
        names |= set(re.findall(r'public\s+(?:static\s+|required\s+|override\s+|virtual\s+)*[\w<>\[\],\.\?\s]+?\s+(\w+)\s*(?:\{|=>)', s))
        for rec in re.findall(r'record\s+\w+\(([^)]*)\)', s):
            names |= set(re.findall(r'\w+(?:<[^>]+>)?\??\s+(\w+)(?:,|$)', rec.strip() + ","))
    names |= {"Count", "Length", "Text", "Kind"}
    return names
vm_props = props_of_viewmodels()

handlers_by_class = {}
for p, s in cs_app.items():
    for cls in re.findall(r"partial class (\w+)", s):
        handlers_by_class.setdefault(cls, set()).update(re.findall(r"\b(?:void|async void)\s+(\w+)\s*\(", s))

EVENTS = ["Click", "Loaded", "Drop", "DragOver", "PreviewMouseMove", "PreviewMouseLeftButtonDown", "SelectionChanged", "MouseLeftButtonDown", "TextChanged", "Checked", "Unchecked", "Closed", "Closing"]
for p in xamls:
    raw = read(p); rel = os.path.relpath(p, APP)
    try: xml.dom.minidom.parseString(raw.encode("utf-8"))
    except Exception as e: err(f"{rel}: not well-formed XML: {e}"); continue
    cm = re.search(r'x:Class="([\w\.]+)"', raw)
    if cm:
        cls = cm.group(1).split(".")[-1]
        if cls not in handlers_by_class: err(f"{rel}: no code-behind class {cls}")
        for ev in EVENTS:
            for h in re.findall(r'\b' + ev + r'="(\w+)"', raw):
                if h not in handlers_by_class.get(cls, set()): err(f"{rel}: handler '{h}' ({ev}) not found in {cls}")
    for k in re.findall(r"\{(?:StaticResource|DynamicResource)\s+([\w\.]+)\}", raw):
        if k not in all_keys: err(f"{rel}: resource key not found: {k}")
    for k in re.findall(r"\{loc:T\s+(\w+)\}", raw):
        if k not in keys: err(f"{rel}: missing string key: {k}")
    if "Themes" not in rel:
        for b in re.findall(r"\{Binding\s*([^}]*)\}", raw):
            head = b.split(",")[0].strip()
            if head.startswith("Path="): head = head[5:]
            if not head or "=" in head.split(".")[0] or head.startswith("["): continue      # relative/ElementName/Source-only bindings
            for part in head.split("."):
                part = re.sub(r"\[.*\]", "", part)
                if part and part not in vm_props: err(f"{rel}: binding path segment '{part}' (in '{head}') is not a property of any view model")

# theme dictionaries must define the same keys
dark = set(re.findall(r'x:Key="(\w+)"', read(os.path.join(APP, "Themes", "Dark.xaml"))))
light = set(re.findall(r'x:Key="(\w+)"', read(os.path.join(APP, "Themes", "Light.xaml"))))
for k in sorted(dark ^ light): err(f"theme key only in one theme: {k}")

# every translated text that is never used (informational)
unused = sorted(keys - used - set(re.findall(r"\{loc:T\s+(\w+)\}", "".join(read(p) for p in xamls))))
if unused: warn(f"{len(unused)} string keys are not referenced: {', '.join(unused[:12])}{' …' if len(unused) > 12 else ''}")

print(f"XAML files: {len(xamls)}, string keys: {len(keys)}, view-model property names known: {len(vm_props)}")
for w in warnings: print("warning:", w)
for e in errors: print("ERROR:", e)

# every {x:Type prefix:Name} in XAML must be declared in the namespace the prefix points to (else MC3066 on Windows)
import glob as _g, os as _o
_src = _o.path.join(_o.path.dirname(_o.path.abspath(__file__)), "..", "..", "src")
_declared = set()
for _f in _g.glob(_src + "/**/*.cs", recursive=True):
    _t = open(_f, encoding="utf-8").read()
    _ns = re.search(r"^namespace\s+([\w.]+)", _t, re.M)
    if _ns:
        for _n in re.findall(r"^public\s+(?:sealed\s+|abstract\s+|static\s+|partial\s+)*(?:class|record|enum|struct)\s+(\w+)", _t, re.M):
            _declared.add((_ns.group(1), _n))
_missing = []
for _f in _g.glob(_src + "/VeyraUI.App/**/*.xaml", recursive=True):
    _t = open(_f, encoding="utf-8").read()
    _prefixes = dict(re.findall(r'xmlns:(\w+)="clr-namespace:([\w.]+)', _t))
    for _p, _n in re.findall(r"\{x:Type (\w+):(\w+)\}", _t):
        if _p in _prefixes and (_prefixes[_p], _n) not in _declared:
            _missing.append(f"{_o.path.basename(_f)}: {_p}:{_n} is not in {_prefixes[_p]}")
if _missing:
    print("\n".join("ERROR: " + m for m in _missing)); print(f"UI LINT: {len(_missing)} XAML type problem(s)"); sys.exit(1)

print("UI LINT:", "OK" if not errors else f"{len(errors)} problem(s)")
sys.exit(1 if errors else 0)
