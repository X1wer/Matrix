# SPDX-FileCopyrightText: 2026 Mátrix contributors
# SPDX-License-Identifier: GPL-3.0-or-later
"""Project checks that the compiler does not make (the texts have a check of their own: check_strings.py).

Run: python -X utf8 -I tools/check_project.py

1. The promises of the program hold in the source: no network access, nothing is written to the registry, no
   administrator rights are asked for, no Microsoft Office is driven, and the program references no packages.
2. The parts are apart: the common parts know nothing of the spreadsheet, and what calculates knows nothing of windows.
3. C# sources have no \\uXXXX escape above U+007F (tools may turn them into raw characters; a raw U+2028 breaks the
   line for the compiler), and every source names its licence.
4. No debug data in the release build: it would hold the path of the build folder.
"""
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
SRC = ROOT / "src"
errors: list[str] = []


def own(path: pathlib.Path) -> bool:
    return not {"obj", "bin"} & set(path.parts) and "_wpftmp" not in path.name  # left there while a build runs


sources = {p: p.read_text(encoding="utf-8") for p in SRC.rglob("*") if p.suffix in (".cs", ".xaml", ".manifest", ".csproj") and own(p)}

forbidden = {
    "network access": r"\bHttpClient\b|System\.Net\.(?:Http|WebSockets|Mail)|\bnew Socket\(|\bSocketsHttpHandler\b|\bWebRequest\b|\bWebClient\b|\bTcpClient\b|\bUdpClient\b|\bDns\.",
    "writing to the registry": r"\bCreateSubKey\b|\bDeleteSubKey|\bDeleteValue\b|OpenSubKey\([^)]*,\s*(?:writable:\s*)?true|Registry\.SetValue",
    "asking for administrator rights": r"\brunas\b|requireAdministrator|highestAvailable",
    "driving Microsoft Office": r"Microsoft\.Office\.|GetTypeFromProgID|Excel\.Application",
    "a package in the program": r"<PackageReference\b",
}
for path, text in sources.items():
    where = path.relative_to(ROOT).as_posix()
    for what, pattern in forbidden.items():
        for m in re.finditer(pattern, text):
            errors.append(f"{where}:{text.count(chr(10), 0, m.start()) + 1}: {what}: {m.group(0)}")
    if "SPDX-License-Identifier: GPL-3.0-or-later" not in text[:400]:
        errors.append(f"{where}: no licence line")
    if path.suffix == ".cs":
        for m in re.finditer(r"\\u([0-9A-Fa-f]{4})", text):
            if int(m.group(1), 16) > 0x7F:
                errors.append(f"{where}:{text.count(chr(10), 0, m.start()) + 1}: escape above U+007F: {m.group(0)}")

apart = {
    "Matrix.Common": r"Matrix\.(?:Shell|Sheets|App)\b|System\.Windows\b|UseWPF",
    "Matrix.Sheets": r"Matrix\.(?:Shell|App)\b|using Matrix\.Sheets\.UI|System\.Windows\b|UseWPF",
    "Matrix.Shell": r"Matrix\.(?:Sheets|App)\b",
}
for project, pattern in apart.items():
    for path, text in sources.items():
        if project in path.relative_to(SRC).parts[:1]:
            text = re.sub(r'InternalsVisibleTo Include="[^"]*"', "", text)
            for m in re.finditer(pattern, text):
                errors.append(f"{path.relative_to(ROOT).as_posix()}:{text.count(chr(10), 0, m.start()) + 1}: {project} must not know {m.group(0)}")

props = (ROOT / "Directory.Build.props").read_text(encoding="utf-8")
if "<DebugType>none</DebugType>" not in props:
    errors.append("Directory.Build.props: DebugType none is missing")
errors += [f"{p.relative_to(ROOT).as_posix()}: sets DebugType itself" for p, t in sources.items() if p.suffix == ".csproj" and "<DebugType>" in t]

print("\n".join(errors) if errors else f"check_project: OK ({len(sources)} files)")
sys.exit(1 if errors else 0)
