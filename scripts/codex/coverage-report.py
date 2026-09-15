"""Merge only one fresh, source-verified Unity coverage run; never mix history."""
import argparse
import json
from pathlib import Path
import xml.etree.ElementTree as ET
from verification_sources import fingerprints
from verification_results import validate_result, nunit_summary


def summarize(reports, project):
    project = Path(project).resolve()
    points, methods, branches = {}, {}, {}
    for report in reports:
        root = ET.parse(report).getroot()
        if root.tag != "CoverageSession":
            raise ValueError(f"Not an OpenCover report: {report}")
        for module in root.findall("./Modules/Module"):
            if module.findtext("ModuleName") != "NetworkStateManager":
                continue
            files = {f.get("uid"): Path(f.get("fullPath")).resolve()
                     for f in module.findall("./Files/File")}
            for method in module.findall("./Classes/Class/Methods/Method"):
                name = method.findtext("Name")
                for point in method.findall("./SequencePoints/SequencePoint"):
                    file = files[point.get("fileid")]
                    if not file.is_relative_to(project / "Assets/Runtime"):
                        raise ValueError(f"Unexpected instrumented source: {file}")
                    relative = file.relative_to(project).as_posix()
                    # Unity's initial all-zero report omits source columns, while
                    # per-test reports populate them. IL offset + line identity is
                    # stable across both; columns would double-count unvisited code.
                    key = (relative, name, *(point.get(k) for k in ("sl", "el", "offset")))
                    visited = int(point.get("vc", "0")) > 0
                    points[key] = points.get(key, False) or visited
                    methods[(relative, name)] = methods.get((relative, name), False) or visited
                for branch in method.findall("./BranchPoints/BranchPoint"):
                    key = (name, branch.get("offset"), branch.get("path"), branch.get("sl"))
                    branches[key] = branches.get(key, False) or int(branch.get("vc", "0")) > 0
    if not points or not any(points.values()):
        raise ValueError("No visited runtime sequence points; empty coverage is not success")

    def metric(values):
        values = list(values)
        return {"covered": sum(values), "total": len(values),
                "percent": round(100 * sum(values) / len(values), 2)} if values else None

    per_file = {}
    for file in sorted({key[0] for key in points}):
        subset = {key: value for key, value in points.items() if key[0] == file}
        per_file[file] = {
            "sequence_points": metric(subset.values()),
            "uncovered_lines": sorted({int(key[2]) for key, value in subset.items() if not value}),
            "uncovered_methods": sorted(name for (path, name), value in methods.items() if path == file and not value),
        }
    return {"scope": "NetworkStateManager assembly, Assets/Runtime source; generated code and test assemblies excluded",
            "sequence_points": metric(points.values()), "methods": metric(methods.values()),
            "branches": metric(branches.values()),
            "branch_note": "Unavailable when Unity emits no branch instrumentation; never interpreted as 100%.",
            "files": per_file}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("run", type=Path)
    parser.add_argument("--project", required=True, type=Path)
    args = parser.parse_args()
    expected = json.loads((args.run / "sources.json").read_text(encoding="utf-8-sig"))
    current = fingerprints(args.project)
    changed = sorted(key for key in expected.keys() | current.keys() if expected.get(key) != current.get(key))
    if changed:
        raise ValueError(f"Verification inputs changed during coverage collection: {changed}")
    reports = sorted(args.run.glob("**/TestCoverageResults*.xml"))
    for mode in ("EditMode", "PlayMode"):
        if not any(mode in file.parts for file in reports):
            raise ValueError(f"Missing {mode} coverage in the fresh run")
    report = summarize(reports, args.project)
    report["report_files"] = len(reports)
    report["tests"] = {}
    for mode in ("editmode", "playmode"):
        receipt = args.run / f"{mode}-mcp-results.json"
        if receipt.exists():
            result = json.loads(receipt.read_text(encoding="utf-8"))
            if not validate_result(result):
                raise ValueError(f"Invalid {mode} test receipt")
            report["tests"][mode] = result["result"]["summary"]
        else:
            report["tests"][mode] = nunit_summary(args.run / f"{mode}-results.xml")
    (args.run / "coverage.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
    print(json.dumps({key: value for key, value in report.items() if key != "files"}, indent=2))
    if any(report[key]["covered"] != report[key]["total"] for key in ("sequence_points", "methods")):
        raise SystemExit("Runtime coverage is below 100%; inspect coverage.json for missing scenarios.")


if __name__ == "__main__":
    main()
