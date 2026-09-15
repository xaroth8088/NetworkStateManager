"""Keep the complete getting-started snippets identical to the compiled PlayMode fixture."""
import argparse
from pathlib import Path
import re

root = Path(__file__).resolve().parents[2]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--update", action="store_true", help="Refresh the fixture after editing the guide")
args = parser.parse_args()
blocks = re.findall(r"```csharp\n(.*?)\n```", (root / "docs/getting-started.md").read_text(), re.S)
if len(blocks) < 2 or "public sealed class CounterSession" not in blocks[1]:
    raise ValueError("Missing complete usage examples")
expected = "// Compiled usage guide fixture. Update with scripts/codex/check-usage-example.py --update.\n"
for block in blocks[:2]:
    expected += "namespace NSM.Tests.Documentation\n{\n" + block + "\n}\n"
target = root / "Assets/Tests/PlayMode/GettingStartedExample.cs"
if args.update:
    target.write_text(expected, encoding="utf-8")
elif target.read_text(encoding="utf-8") != expected:
    raise ValueError("Usage guide and compiled fixture differ; run with --update, then rerun PlayMode tests")
print("Usage guide matches the compiled PlayMode fixture.")
