#!/usr/bin/env python3
"""Run the per-task test gate (docs/AGENT.md section 4) for what the branch changed.

Prints one line per step; full output goes to log files, and only a failing step
shows its last lines. This keeps the gate to one short tool result for the agents.

The dotnet, web and script steps run as three groups side by side. Steps within a
group run in order: the dotnet steps share build folders, and vitest uses every core.

Usage, from the repo root:
  python scripts/gate.py                              gates for the diff against origin/develop
  python scripts/gate.py --integration FooTests Bar   also run these integration classes (Docker)
  python scripts/gate.py --all                        every gate, whatever changed
  python scripts/gate.py --list                       show the selected steps, run nothing
"""
import argparse
import os
import re
import subprocess
import sys
import tempfile
import time
from concurrent.futures import ThreadPoolExecutor

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
WEB = os.path.join(ROOT, "src", "wa.web")
TAIL_LINES = 40


def git(*args):
    return subprocess.run(["git", *args], cwd=ROOT, check=True, capture_output=True,
                          text=True, encoding="utf-8").stdout.splitlines()


def changed_files(base):
    """Committed, staged, unstaged and untracked changes since the merge base."""
    fork = git("merge-base", base, "HEAD")[0]
    return set(git("diff", "--name-only", fork)) | set(git("ls-files", "--others", "--exclude-standard"))


def select(files, run_all, integration):
    def hit(pattern):
        return run_all or any(re.search(pattern, f) for f in files)

    web = hit(r"^src/wa\.web/|^scripts/check-bundle-budget")
    dotnet = hit(r"^(src|tests)/(?!wa\.web/).*\.(cs|csproj|props|targets|slnx|json|editorconfig)$|^global\.json$|(^|/)\.editorconfig$")
    steps = []
    if dotnet:
        for suite in ("domain", "application", "workers"):
            steps.append((f"{suite}.unit", f"dotnet test tests/wa.{suite}.unit --nologo -v minimal", ROOT))
    if integration:
        flt = "|".join(f"FullyQualifiedName~{name}" for name in integration)
        steps.append(("api.integration (filtered)",
                      f'dotnet test tests/wa.api.integration --nologo -v minimal --filter "{flt}"', ROOT))
    if dotnet:
        steps.append(("dotnet format", "dotnet format src/wa.slnx --verify-no-changes", ROOT))
    if web:
        for name, command in (("web lint", "npm run lint"), ("web tests", "npm run test:run"),
                              ("web build", "npm run build"),
                              ("bundle budget", "node ../../scripts/check-bundle-budget.mjs && node ../../scripts/check-bundle-budget.mjs selftest")):
            steps.append((name, command, WEB))
    if web or hit(r"^scripts/check-(theme|contrast)"):
        steps.append(("theme tokens", "node scripts/check-theme-tokens.mjs", ROOT))
        steps.append(("contrast", "node scripts/check-contrast.mjs && node scripts/check-contrast.mjs selftest", ROOT))
    if web or dotnet or hit(r"^scripts/check-telemetry-pii"):
        steps.append(("telemetry pii",
                      "node scripts/check-telemetry-pii.mjs && node scripts/check-telemetry-pii.mjs selftest", ROOT))
    if hit(r"^infra/bicep/"):
        steps.append(("bicep", f"az bicep build --file infra/bicep/main.bicep --stdout > {os.devnull}", ROOT))
    return steps


def summary(text):
    """The test counts from dotnet test or vitest output, or an empty string."""
    dotnet = re.findall(r"Failed:\s*(\d+), Passed:\s*(\d+), Skipped:\s*(\d+)", text)
    if dotnet:
        failed, passed, skipped = (sum(int(row[i]) for row in dotnet) for i in range(3))
        return f"{passed} passed, {failed} failed, {skipped} skipped"
    vitest = re.findall(r"^\s*Tests\s+(.+)$", text, re.M)
    return vitest[-1].strip() if vitest else ""


def run_step(step, logs):
    """Run one step; returns whether it passed and the lines to print."""
    name, command, cwd = step
    start = time.time()
    env = {**os.environ, "NO_COLOR": "1", "FORCE_COLOR": "0"}
    result = subprocess.run(command, cwd=cwd, shell=True, env=env, stdin=subprocess.DEVNULL,
                            stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    text = re.sub(r"\x1b\[[0-9;]*m", "", result.stdout.decode("utf-8", "replace"))
    log = os.path.join(logs, re.sub(r"\W+", "-", name) + ".log")
    with open(log, "w", encoding="utf-8") as handle:
        handle.write(text)
    # A filter that matches nothing exits 0, which must not read as a pass.
    empty = "No test matches the given testcase filter" in text
    passed = result.returncode == 0 and not empty
    note = "no test matched the filter" if empty else summary(text)
    report = f"{'PASS' if passed else 'FAIL'} {name} ({time.time() - start:.0f}s) {note}".rstrip()
    if not passed:
        tail = "\n".join(line[:300] for line in text.splitlines()[-TAIL_LINES:])
        report += f"\n--- last {TAIL_LINES} lines of {log}\n{tail}\n---"
    return passed, report


def run_group(group, logs):
    """Run the steps of one group in order; returns how many failed."""
    failures = 0
    for step in group:
        passed, report = run_step(step, logs)
        failures += not passed
        print(report + "\n", end="", flush=True)
    return failures


def main():
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    parser = argparse.ArgumentParser(description="Run the per-task gate with short output.")
    parser.add_argument("--base", default="origin/develop")
    parser.add_argument("--integration", nargs="+", default=[], metavar="CLASS")
    parser.add_argument("--all", action="store_true")
    parser.add_argument("--list", action="store_true")
    args = parser.parse_args()

    steps = select(changed_files(args.base), args.all, args.integration)
    if not steps:
        print("gate: no changed file needs a gate")
        return 0
    if args.list:
        for name, command, _ in steps:
            print(f"{name}: {command}")
        return 0

    logs = tempfile.mkdtemp(prefix="gate-")
    groups = {}
    for step in steps:
        key = "web" if step[2] == WEB else "dotnet" if step[1].startswith("dotnet") else "scripts"
        groups.setdefault(key, []).append(step)
    with ThreadPoolExecutor(len(groups)) as pool:
        failures = sum(pool.map(lambda group: run_group(group, logs), groups.values()))
    print(f"gate: {'PASS' if not failures else f'FAIL ({failures} of {len(steps)} steps)'}; logs in {logs}")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
