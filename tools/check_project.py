# SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
# SPDX-License-Identifier: GPL-3.0-or-later
"""Project checks that the compiler does not make.

Run: python -X utf8 -I tools/check_project.py

1. The Hungarian and English interface texts have the same keys, none is empty, and every key the code or the XAML
   asks for exists (also the composed ones: "Tool_" + tool, "Group_" + group, "Badge_" + label).
2. The placeholders ({0}, {1}...) of each text are the same in both languages.
3. PDFsharp stays at 6.2.4, its last MIT version (6.5 and later are AGPL-3.0); no other AGPL library is referenced.
4. C# sources have no \\uXXXX escape above U+007F (tools may turn them into raw characters; a raw U+2028 breaks the
   line for the compiler).
"""
import json
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
APP = ROOT / "src" / "PdfEzermester.App"
errors: list[str] = []


def load(lang: str) -> dict[str, str]:
    return json.loads((APP / "Localization" / f"Strings.{lang}.json").read_text(encoding="utf-8"))


hu, en = load("hu"), load("en")
for missing in sorted(set(hu) - set(en)):
    errors.append(f"missing in English: {missing}")
for missing in sorted(set(en) - set(hu)):
    errors.append(f"missing in Hungarian: {missing}")
for lang, texts in (("hu", hu), ("en", en)):
    for key, value in texts.items():
        if not value.strip():
            errors.append(f"empty text: {lang} {key}")
for key in set(hu) & set(en):
    a = sorted(set(re.findall(r"\{\d+\}", hu[key])))
    b = sorted(set(re.findall(r"\{\d+\}", en[key])))
    if a != b:
        errors.append(f"placeholders differ in {key}: hu {a} en {b}")

used: set[str] = set()
for path in APP.rglob("*"):
    if path.suffix not in (".cs", ".xaml") or "obj" in path.parts or "bin" in path.parts:
        continue
    text = path.read_text(encoding="utf-8")
    used.update(re.findall(r"\{l:T (\w+)\}", text))
    used.update(re.findall(r"Loc\.(?:Get|F)\(\"(\w+)\"", text))
    for a, b in re.findall(r"\?\s*\"(\w+)\"\s*:\s*\"(\w+)\"", text):
        used.update((a, b))
tools = ["ImagesToPdf", "WordToPdf", "ExcelToPdf", "PptToPdf", "PdfToImages", "PdfToWord", "PdfToExcel", "PdfToPpt",
         "Merge", "Split", "Organize", "Edit", "Numbers", "Watermark"]
used.update(f"Tool_{t}" for t in tools)
used.update(f"Tool_{t}_Sub" for t in tools)
used.update(f"Group_{g}" for g in ("Create", "Convert", "Pages"))
used.update(f"Badge_{b}" for b in ("Pdf", "Word", "Excel", "Ppt", "Image"))
for prefix in ("WordToPdf", "ExcelToPdf", "PptToPdf", "PdfToWord", "PdfToExcel", "PdfToPpt"):
    used.update((f"{prefix}_Explain", f"{prefix}_Limits"))
for key in sorted(k for k in used if k not in hu and re.fullmatch(r"[A-Z][A-Za-z]+_\w+", k)):
    errors.append(f"used but not defined: {key}")

for csproj in ROOT.rglob("*.csproj"):
    if "obj" in csproj.parts:
        continue
    text = csproj.read_text(encoding="utf-8")
    for name, version in re.findall(r'<PackageReference Include="([^"]+)" Version="([^"]+)"', text):
        lower = name.lower()
        if lower.startswith("pdfsharp") or lower.startswith("migradoc"):
            if version != "[6.2.4]":
                errors.append(f"{csproj.name}: {name} must stay at exactly [6.2.4] (6.5+ is AGPL-3.0), found {version}")
        if lower.startswith(("itext", "mupdf", "ghostscript", "questpdf")):
            errors.append(f"{csproj.name}: {name} is not allowed (AGPL or non-free licence)")

for cs in (ROOT / "src").rglob("*.cs"):
    if "obj" in cs.parts or "bin" in cs.parts:
        continue
    for n, line in enumerate(cs.read_text(encoding="utf-8").splitlines(), 1):
        for m in re.finditer(r"(?<!\\)\\u([0-9A-Fa-f]{4})", line):
            if int(m.group(1), 16) > 0x7F and "Regex" not in line and "GeneratedRegex" not in line:
                errors.append(f"{cs.relative_to(ROOT)}:{n}: \\u{m.group(1)} escape (use the number, see CLAUDE.md)")

if errors:
    print("\n".join(errors))
    sys.exit(1)
print(f"ok: {len(hu)} texts in both languages, licences and sources checked")
