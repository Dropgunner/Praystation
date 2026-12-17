"""Capture platform evidence from a built review checkout. Never start a model."""
import datetime
import json
from pathlib import Path
import re
import subprocess
import sys

base = "4d032e87c49955a3f03c020e70bdfca6072af855"
now = datetime.datetime.now(datetime.timezone.utc)
out = Path("blueprint-out/data") / now.strftime("report-team-%Y%m%dT%H%M%S%fZ.json")
out.parent.mkdir(parents=True, exist_ok=True)
checks = []


def check(name, ok, detail):
    checks.append(dict(name=name, passed=ok, detail=detail))


def git(*args):
    return subprocess.check_output(["git", *args], text=True).strip()


def anchor(path, text):
    lines = Path(path).read_text().splitlines()
    line = next((i for i, s in enumerate(lines, 1) if text in s), 0)
    check(text, bool(line), f"{path}:{line}")


launcher = "Tools/play_praystation_engineer_practice.sh"
server = "Content.Server/Praystation/"
check("Launcher parses", subprocess.call(["bash", "-n", launcher]) == 0, launcher)
anchor(launcher, "net.max_connections=1")
anchor(launcher, "net.bindto=127.0.0.1")
anchor("Content.Server/Chat/Systems/ChatSystem.PrivateAPI.cs", "player?.AttachedEntity == source")
anchor(server + "PowerDrillSystem.Speech.cs", "player.Owner != drill.Engineer")
anchor(server + "LocalHandoff.cs", "http://127.0.0.1:11434/api/generate")
anchor(server + "PowerDrillSystem.cs", "_hands.TryDrop(npc")
anchor(server + "EngineerPracticeSystem.Interview.cs", "private void RecordCredit")
anchor("Content.IntegrationTests/Tests/Round/JobTest.cs", "InterviewLocalSpeech(")
check("Raw evidence ignored", subprocess.call(["git", "check-ignore", "-q", str(out)]) == 0, "/blueprint-out/")
dll = "bin/Content.IntegrationTests/Content.IntegrationTests.dll"
for method, expected in [("InterviewSpeechVeto", 1), ("InterviewStartsAtDeskAndEndsWithCredit", 2)]:
    test = "Content.IntegrationTests.Tests.Round.JobTest." + method
    result = subprocess.run(["dotnet", "vstest", dll, "--TestCaseFilter:FullyQualifiedName=" + test,
                             "--Logger:console;verbosity=normal"], text=True, stdout=subprocess.PIPE,
                            stderr=subprocess.STDOUT)
    count = len(re.findall(r"^\s*Passed " + method + r"\b", result.stdout, re.M))
    check(method, result.returncode == 0 and count == expected, f"{count}/{expected} passed, exit {result.returncode}")

paths = ["Content.Client", "Content.Shared", "Content.Server", "Content.IntegrationTests", "Resources", "Tools/play_praystation_engineer_practice.sh"]
stats = git("diff", "--numstat", base, "HEAD", "--", *paths).splitlines()
report = dict(time=now.isoformat(), revision=git("rev-parse", "HEAD"), base=base,
              engine=git("ls-tree", "HEAD", "RobustToolbox").split()[2], changes=stats, checks=checks)
out.write_text(json.dumps(report, indent=2) + "\n")
print(out)
for item in checks:
    print("PASS" if item["passed"] else "FAIL", item["name"], item["detail"])
sys.exit(int(not all(item["passed"] for item in checks)))
