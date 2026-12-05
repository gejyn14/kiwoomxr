#!/usr/bin/env python3
"""Bounded source preflight; not a substitute for Unity compile or headset tests."""
import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
QUEST = ROOT / "quest"
errors = []
manifest = json.loads((QUEST / "Packages/manifest.json").read_text())
expected = {
    "com.meta.xr.sdk.core": "205.0.0",
    "com.meta.xr.sdk.interaction": "205.0.0",
    "com.meta.xr.sdk.interaction.ovr": "205.0.0",
    "com.unity.xr.openxr": "1.18.0",
    "com.unity.xr.management": "4.5.3",
    "com.unity.ugui": "2.0.0",
}
for package, version in expected.items():
    if manifest["dependencies"].get(package) != version:
        errors.append(f"Unexpected version: {package}")
if "m_EditorVersion: 6000.0.67f1\n" not in (QUEST / "ProjectSettings/ProjectVersion.txt").read_text():
    errors.append("Unexpected Unity editor version")
source = QUEST / "Assets/SpatialTrading"
for path in source.rglob("*.asmdef"):
    json.loads(path.read_text())
for path in (source / "Domain").glob("*.cs"):
    text = path.read_text()
    if re.search(r"^using (Unity|Oculus|Meta|System.Net)", text, re.MULTILINE):
        errors.append(f"Domain boundary violation: {path.name}")
# Financial networking is confined to the reusable gateway adapter; no broker wire details or order execution in Quest.
for path in list((source / "Runtime").rglob("*.cs")) + list((source / "Domain").glob("*.cs")):
    text = path.read_text()
    if re.search(r"DllImport|CONFIRM_ORDER|OrderExecutor|api\.kiwoom\.com|/oauth2/token|\b(?:ka|kt|au)\d{5}\b", text):
        errors.append(f"Financial boundary violation: {path.name}")
    # The gateway's two adapters: the stream socket and the news article request.
    if re.search(r"UnityWebRequest|HttpClient|ClientWebSocket", text) and path.name not in ("GatewayStream.cs", "ArticleClient.cs"):
        errors.append(f"Networking outside gateway interface: {path.name}")
# Check filenames only. Never read, print, or copy private credential files.
private_files = sum(1 for path in (QUEST / "Assets").rglob("*") if path.is_file() and
                    re.search(r"appkey|secretkey|access.?token|\.env$|credentials", path.name, re.IGNORECASE))
if private_files:
    errors.append(f"Private configuration filenames detected under Unity Assets: {private_files}")
if errors:
    raise SystemExit("\n".join(errors))
print("Source preflight PASS: version pins, pure domain, isolated gateway networking, no broker wire details/order execution/private config in Assets.")
print("Scope: static source checks only; Unity/Android/headset behavior is not established.")
