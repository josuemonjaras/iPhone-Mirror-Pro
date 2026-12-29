# SPDX-License-Identifier: GPL-3.0-only
"""Reúne en un solo archivo las licencias de las bibliotecas de Python que acompañan a IMPControl.exe."""
import importlib.metadata as metadata
import pathlib
import re
import sys

out = ["Bibliotecas incluidas en la carpeta Control de iPhone Mirror Pro y sus licencias.\n"]
base = pathlib.Path(sys.base_prefix, "LICENSE.txt")
if base.exists():
    out.append("=" * 78 + "\nPython " + sys.version.split()[0] + "\n\n" + base.read_text("utf-8", "replace"))
for d in sorted(metadata.distributions(), key=lambda d: d.metadata["Name"].lower()):
    m = d.metadata
    kinds = [c.split("::")[-1].strip() for c in m.get_all("Classifier") or [] if c.startswith("License")]
    kind = m.get("License-Expression") or ", ".join(kinds) or (m.get("License") or "").split("\n")[0] or "ver el proyecto"
    out.append("=" * 78 + f"\n{m['Name']} {d.version}  ({kind})\n{m.get('Home-page') or ', '.join(m.get_all('Project-URL') or [])}\n")
    for f in d.files or []:
        if re.search(r"licen[sc]e|copying|notice", f.name, re.I) and f.suffix.lower() in ("", ".txt", ".md", ".rst", ".bsd", ".apache", ".mit"):
            p = pathlib.Path(d.locate_file(f))
            if p.is_file():
                out.append(p.read_text("utf-8", "replace"))
pathlib.Path(sys.argv[1]).write_text("\n".join(out), "utf-8")
