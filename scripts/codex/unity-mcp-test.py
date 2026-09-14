"""Run tests in an already-open Editor via its local Unity MCP bridge."""
import argparse
import json
import pathlib
import socket
import struct
import time
import re
import hashlib
import uuid


def restore_playmode_options(current, original):
    """Restore only the two fields the bridge owns, preserving other Editor settings."""
    for key in (b"m_EnterPlayModeOptionsEnabled", b"m_EnterPlayModeOptions"):
        pattern = rb"(?m)^([ \t]*" + key + rb":)[^\r\n]*"
        before = re.search(pattern, original)
        after = re.search(pattern, current)
        if before is None or after is None:
            raise RuntimeError("Missing Editor play-mode option; cannot safely restore test settings")
        current = current[:after.start()] + before.group(0) + current[after.end():]
    return current


def restore_settings_file(path, original, attempts=5):
    """Atomically restore our two fields; retry transient Windows file contention."""
    for attempt in range(attempts):
        temporary = path.with_name(path.name + "." + uuid.uuid4().hex + ".tmp")
        try:
            current = path.read_bytes()
            restored = restore_playmode_options(current, original)
            if current == restored:
                return
            temporary.write_bytes(restored)
            # Re-read after staging so another settings save is not overwritten.
            if path.read_bytes() == current:
                temporary.replace(path)
                observed = path.read_bytes()
                if observed == restore_playmode_options(observed, original):
                    return
        except OSError:
            if attempt == attempts - 1:
                raise
        finally:
            if temporary.exists():
                temporary.unlink()
        time.sleep(.2)
    raise RuntimeError("Editor settings kept changing during play-mode option restoration")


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


def call(port, command, params=None):
    with socket.create_connection(("127.0.0.1", port), timeout=30) as sock:
        stream = sock.makefile("rb")
        if stream.readline() != b"WELCOME UNITY-MCP 1 FRAMING=1\n":
            raise RuntimeError("Unsupported Unity MCP handshake")
        payload = json.dumps({"type": command, "params": params or {}}).encode()
        sock.sendall(struct.pack(">Q", len(payload)) + payload)
        header = stream.read(8)
        if len(header) != 8:
            raise ConnectionError("Truncated Unity MCP response during Editor reload")
        size = struct.unpack(">Q", header)[0]
        if size > 32 * 1024 * 1024:
            raise RuntimeError("Unity MCP response exceeds 32 MiB")
        reply = json.loads(stream.read(size))
        if reply.get("status") == "error":
            raise RuntimeError(reply)
        result = reply.get("result", reply)
        if not result.get("success", True):
            raise RuntimeError(result)
        return result.get("data", result)


def wait_for_editor_test_cleanup(port):
    # RunFinished may arrive before Unity leaves the test scene and restores its
    # Editor options. Starting another run in that gap can report a stale empty
    # result. Inspect the actual framework job as well as the play-mode flag.
    deadline = time.monotonic() + 60
    code = '''var active = typeof(UnityEditor.TestTools.TestRunner.Api.TestRunnerApi)
        .GetMethod("IsRunActive", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        if (active == null) throw new System.InvalidOperationException("Cannot inspect Test Framework lifecycle");
        return UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode || (bool)active.Invoke(null, null);'''
    while time.monotonic() < deadline:
        try:
            response = call(port, "execute_code", {"action": "execute", "code": code})
        except (TimeoutError, ConnectionError, OSError):
            # Import/compile can initiate another reload while cleanup is queried.
            # Retain the same deadline and require an observed idle response.
            time.sleep(1)
            continue
        if response.get("result") is False:
            return
        time.sleep(1)
    raise RuntimeError("Unity Test Framework is still active or unavailable; do not start another run or restore its scene override")


def ensure_editor_compiled(port):
    """Compiler state includes IL postprocessor failures that have no error-CS message."""
    state = call(port, "execute_code", {"action": "execute", "code":
        "return new { failed = UnityEditor.EditorUtility.scriptCompilationFailed, "
        "ready = !UnityEditor.EditorApplication.isCompiling && !UnityEditor.EditorApplication.isUpdating };"}).get("result", {})
    if state.get("failed") is not False or state.get("ready") is not True:
        raise RuntimeError("Editor compilation is failed, busy or unknown; refusing stale assemblies")


def refresh_test_domain(port):
    """Observe a real assembly reload before testing either mode against captured source."""
    token = uuid.uuid4().hex
    key = "UnityMcpVerification.TestReload"
    # AppDomain.Id stays at 1 in this Unity runtime across assembly reloads.
    # The beforeAssemblyReload event executes synchronously before the bridge
    # can process a subsequent main-thread query; SessionState survives reload.
    code = f'''UnityEditor.SessionState.EraseString("{key}");
        UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += () =>
            UnityEditor.SessionState.SetString("{key}", "{token}");
        UnityEditor.AssetDatabase.Refresh(UnityEditor.ImportAssetOptions.ForceSynchronousImport);
        UnityEditor.Compilation.CompilationPipeline.RequestScriptCompilation(); return true;'''
    if call(port, "execute_code", {"action": "execute", "code": code}).get("result") is not True:
        raise RuntimeError("Could not request test assembly preparation")
    deadline = time.monotonic() + 120
    while time.monotonic() < deadline:
        time.sleep(1)
        try:
            state = call(port, "execute_code", {"action": "execute", "code":
                f'return new {{ token = UnityEditor.SessionState.GetString("{key}", ""), '
                "failed = UnityEditor.EditorUtility.scriptCompilationFailed, "
                "ready = !UnityEditor.EditorApplication.isCompiling && !UnityEditor.EditorApplication.isUpdating };"}).get("result", {})
        except (TimeoutError, ConnectionError, OSError):
            continue
        if state.get("failed"):
            raise RuntimeError("Compiler errors during test preparation")
        if state.get("token") == token and state.get("ready") is True:
            wait_for_editor_test_cleanup(port)
            return
    raise RuntimeError("Editor assemblies did not reload; refusing a potentially stale test run")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("mode", choices=["editmode", "playmode"])
    parser.add_argument("project")
    parser.add_argument("--port", type=int, required=True)
    parser.add_argument("--assemblies", default="")
    parser.add_argument("--filter", default="")
    parser.add_argument("--categories", default="")
    parser.add_argument("--timeout", type=int, default=600)
    parser.add_argument("--job", help="Resume monitoring an existing job after transport interruption")
    args = parser.parse_args()
    root = pathlib.Path(args.project).resolve()
    info = call(args.port, "get_project_info")
    if pathlib.Path(info["projectRoot"]).resolve() != root:
        raise RuntimeError(f"Port {args.port} belongs to {info['projectRoot']}, not {root}")
    if not args.job:
        wait_for_editor_test_cleanup(args.port)
        ensure_editor_compiled(args.port)
        refresh_test_domain(args.port)
    ensure_editor_compiled(args.port)
    def fingerprints():
        return {str(p.relative_to(root)): hashlib.sha256(p.read_bytes()).hexdigest()
                for folder in ("Assets/Runtime", "Assets/Scripts", "Assets/Tests") for p in (root / folder).rglob("*.cs")}
    source_hashes = fingerprints()
    output = root / "Logs" / "codex-tests"
    output.mkdir(parents=True, exist_ok=True)
    receipt = output / f"{args.mode}-mcp-sources.json"
    editor_settings = root / "ProjectSettings/EditorSettings.asset"
    settings_backup = output / f"{args.mode}-editor-settings-before.asset"
    if not args.job:
        settings_backup.write_bytes(editor_settings.read_bytes())
    if args.job:
        source_hashes = json.loads(receipt.read_text(encoding="utf-8"))
        if fingerprints() != source_hashes:
            raise RuntimeError("Current sources differ from the resumed test run")
    params = {"mode": "EditMode" if args.mode == "editmode" else "PlayMode"}
    for key, value in [("assemblyNames", args.assemblies), ("groupNames", args.filter), ("categoryNames", args.categories)]:
        if value:
            params[key] = value.split(";")
    job = {"job_id": args.job} if args.job else call(args.port, "run_tests", params)
    if not args.job:
        receipt.write_text(json.dumps(source_hashes, indent=2), encoding="utf-8")
    print(f"Unity {info['unityVersion']}: {root.name}, job {job['job_id']}", flush=True)
    deadline = time.monotonic() + args.timeout
    while time.monotonic() < deadline:
        try:
            result = call(args.port, "get_test_job", {"job_id": job["job_id"], "includeDetails": True, "includeFailedTests": True})
        except (TimeoutError, ConnectionError, OSError) as error:
            print(f"Waiting for Editor: {error}", flush=True)
            time.sleep(2)
            continue
        (output / f"{args.mode}-mcp-results.json").write_text(json.dumps(result, indent=2), encoding="utf-8")
        if result["status"] not in ("running", "queued"):
            wait_for_editor_test_cleanup(args.port)
            restore_settings_file(editor_settings, settings_backup.read_bytes())
            ensure_editor_compiled(args.port)
            if fingerprints() != source_hashes:
                raise RuntimeError("Sources changed during the test run; results cannot validate the current files")
            summary = (result.get("result") or {}).get("summary", {})
            progress = result.get("progress") or {}
            print(json.dumps({"job_id": result["job_id"], "status": result["status"],
                              "summary": summary, "progress": progress}, indent=2), flush=True)
            if not validate_result(result):
                raise SystemExit(1)
            return
        time.sleep(2)
    raise RuntimeError(f"Timed out monitoring {job['job_id']}; Editor job may still be running")


if __name__ == "__main__":
    main()
