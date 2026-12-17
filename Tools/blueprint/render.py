"""Render a self-contained platform report from one successful local run."""
from html import escape
import json
from pathlib import Path
import sys

data = json.loads(Path(sys.argv[1]).read_text())
checks = data["checks"]
if not checks or not all(c["passed"] for c in checks):
    sys.exit("Resolve failing checks before replacing the report")
rows = "".join(f"<tr><td>{escape(c['name'])}</td><td>{escape(c['detail'])}</td><td>Pass</td></tr>" for c in checks)
stats = [line.split("\t") for line in data["changes"]]
growth = " ".join(f"<li>{escape(path)} <b>+{add} / −{remove}</b></li>" for add, remove, path in stats)
page = """<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>Praystation · Local Interview collaboration blueprint</title>
<style>
:root{color-scheme:light dark;--ink:#173042;--paper:#f0f4f4;--card:white;--line:#b6cbd0;--accent:#00665b}
@media(prefers-color-scheme:dark){:root{--ink:#e0eaf0;--paper:#0e1a25;--card:#172b39;--line:#415a69;--accent:#73e4c3}}
body{max-width:980px;margin:auto;padding:4vw;background:var(--paper);color:var(--ink);font:17px/1.55 system-ui;overflow-wrap:anywhere}
header{background:#112939;color:white;padding:4%;border-top:6px solid #4dd7b4}h1{font-size:clamp(30px,5vw,54px);line-height:1.1}
nav,a,b,h2,summary{color:var(--accent)}nav{padding:20px 0}a{margin-right:16px}section,details{padding:2%;background:var(--card);border:1px solid var(--line);margin-bottom:16px}
table{width:100%;table-layout:fixed;font:14px/1.6 monospace}th,td{text-align:left;padding:8px;border-bottom:1px solid var(--line)}th:last-child{width:12%}
summary{cursor:pointer}code,pre{white-space:pre-wrap;word-break:break-word}svg{width:100%;max-width:700px}select{font:inherit}
</style>
<header>PRAYSTATION　/　ENGINEERING　·　@DATE@ UTC
<h1>One room, three parallel changes</h1>
<p>Local Interview · collaboration blueprint · source @SHA@</p>
<strong>@COUNT@ checks passed　/　@FILES@ runtime and test paths changed</strong></header>
<nav><a href="#map">System map</a><a href="#ledger">Review priorities</a><a href="#proof">Evidence</a><a href="#run">Reproduce</a></nav>
<section id="map"><h2>How the handoff reaches the world</h2>
<svg viewBox="0 0 540 96" role="img" aria-label="Attached Local speaker to eligibility checks to loopback model to server revalidation and hands">
<path d="M64 27H470" stroke="currentColor" stroke-width="2"/>
<g fill="#19987d"><circle cx="64" cy="27" r="10"/><circle cx="202" cy="27" r="10"/><circle cx="340" cy="27" r="10"/><circle cx="470" cy="27" r="10"/></g>
<g font-size="16" text-anchor="middle" fill="currentColor"><text x="64" y="68">Local line</text><text x="202" y="68">Speaker gate</text><text x="340" y="68">Local Qwen</text><text x="470" y="68">Hands check</text></g></svg>
<p>The server filters the speaker and vocabulary before local inference. Examine <code>OnLocalSpeech</code> for the entry gate and <code>TryDrop</code> for the physical transfer. A model answer alone cannot prove a drop. The connected repair test checks the fixture first without power and again after the breaker, then checks credit.</p>
<details><summary>Growth against @BASE@ · additions and deletions by path</summary><ul>@GROWTH@</ul>Engine pin <code>@ENGINE@</code>. Excludes documentation and report tooling.</details></section>
<section id="ledger"><h2>Review priorities</h2>
<p>Proposed workflow for this fork. GitHub enforcement, ownership and project configuration were not audited or changed.</p>
<p>One parent issue → one assigned sub-issue per result → isolated contributor branch → independent reproduction → maintainer merge. Block overlapping edits before coding. Keep board priority separate from labels.</p>
<label>Filter briefs <select id="filter"><option value="">All priorities</option><option>High</option><option>Medium</option><option>Low</option></select></label>
<article data-rank="High"><h3>Now · A / High risk · Small</h3>Speech crosses a privacy boundary. The veto test covers refusals and quotes. Add a separate LocalAddressTest.cs for stale replies and bystanders before extending vocabulary. Reject any unauthorized transfer.</article>
<article data-rank="Medium"><h3>Next · B / Medium risk · Small</h3>Closing the form requires another interaction. Edit only power-drill.ftl to clarify recovery. Both credit outcomes must still pass. Text visibility needs a rendered check.</article>
<article data-rank="Low"><h3>Later · C / Low risk · Small</h3>The Bash syntax check cannot prove an invalid mode exits before startup. Add test_launcher.py with an invalid argument and require exit 2. Keep the launcher itself unchanged.</article>
<p>These priorities indicate review order, not dependencies. All three scopes can proceed separately. The complete briefs live in <code>Documentation/Praystation/Team.md</code>.</p></section>
<section id="proof"><h2>Evidence ledger</h2><p>Line numbers identify source checks, not executed behavior. The final rows report test cases run by VSTest.</p>
<table><thead><tr><th>Check</th><th>Evidence</th><th>Result</th></tr></thead><tbody>@ROWS@</tbody></table>
<h3>Outside this run</h3>Live inference, GUI rendering, visual accessibility, unaided player discovery and branch protection. The connected tests simulate decisions. This is a first platform report, with no prior visual baseline.</section>
<section id="run"><h2>Reproduce from the repository root</h2><pre>git submodule update --init --recursive
dotnet build Content.IntegrationTests
python3 Tools/blueprint/check.py
python3 Tools/blueprint/render.py PATH_TO_JSON</pre>Use the printed JSON path. Keep it local. See Tools/blueprint/README.md for offline build options.</section>
<script>document.querySelector('select').onchange=function(){document.querySelectorAll('article').forEach(a=>a.hidden=!!this.value && a.dataset.rank!==this.value)}</script></html>"""
for key, value in dict(DATE=data["time"][:10], SHA=data["revision"], COUNT=len(checks),
                       FILES=len(stats), BASE=data["base"][:12], ENGINE=data["engine"],
                       GROWTH=growth, ROWS=rows).items():
    page = page.replace("@" + key + "@", str(value))
Path("docs/blueprint/praystation-blueprint.html").write_text(page + "\n")
