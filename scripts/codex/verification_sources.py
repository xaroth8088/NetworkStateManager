"""Fingerprint the source, configuration and fixtures that determine a test run."""
import argparse
import hashlib
import json
from pathlib import Path


def fingerprints(project):
    root = Path(project).resolve()
    paths = set()
    for folder in ("Assets/Runtime", "Assets/Tests", "scripts/codex"):
        paths.update(p for p in (root / folder).rglob("*") if p.suffix in (".cs", ".asmdef", ".prefab", ".py", ".ps1"))
    for relative in ("Assets/Runtime/package.json", "Assets/packages.config", "Assets/NuGet.config",
                     "Packages/manifest.json", "Packages/packages-lock.json", ".config/dotnet-tools.json",
                     "ProjectSettings/ProjectVersion.txt", "ProjectSettings/TimeManager.asset",
                     "ProjectSettings/DynamicsManager.asset", "ProjectSettings/ProjectSettings.asset"):
        if (root / relative).is_file():
            paths.add(root / relative)
    return {p.relative_to(root).as_posix(): hashlib.sha256(p.read_bytes()).hexdigest() for p in sorted(paths)}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("project", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    args.output.write_text(json.dumps(fingerprints(args.project), indent=2), encoding="utf-8")
