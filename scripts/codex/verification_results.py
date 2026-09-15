"""Validate complete, nonempty test receipts from Unity runners."""
import xml.etree.ElementTree as ET


def nunit_summary(path):
    root = ET.parse(path).getroot()
    counts = {key: int(root.get(key, "0")) for key in ("total", "passed", "failed", "skipped")}
    leaves = root.findall(".//test-case")
    names = [leaf.get("fullname") for leaf in leaves]
    if (root.tag != "test-run" or root.get("result") != "Passed" or not counts["total"]
            or counts["passed"] != counts["total"] or counts["failed"] or counts["skipped"]
            or len(leaves) != counts["total"] or len(set(names)) != len(names) or not all(names)
            or any(leaf.get("result") != "Passed" for leaf in leaves)):
        raise ValueError("NUnit receipt is empty, incomplete, skipped, failed or inconsistent")
    return counts


def validate_result(result):
    """Validate final test leaves, not just the bridge's callback counter.

    Unity MCP can receive duplicate PlayMode callbacks across domain reload.
    Accept identical duplicates only when the final unique leaves and summary
    account for every test; conflicting, missing or failed results fail closed.
    """
    final = result.get("result") or {}
    summary = final.get("summary") or {}
    progress = result.get("progress") or {}
    total = summary.get("total", 0)
    if (result.get("status") != "succeeded" or not total
            or summary.get("passed") != total or summary.get("failed", 0)
            or summary.get("skipped", 0) or progress.get("failures_so_far")):
        return False
    leaves = final.get("results") or []
    unique = {}
    for leaf in leaves:
        name = leaf.get("fullName")
        if not name or leaf.get("state") != "Passed":
            return False
        if name in unique and unique[name] != leaf:
            return False
        unique[name] = leaf
    return len(unique) == total and progress.get("completed") == len(leaves)


if __name__ == "__main__":
    import argparse
    import json
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("receipt")
    print(json.dumps(nunit_summary(parser.parse_args().receipt), indent=2))
