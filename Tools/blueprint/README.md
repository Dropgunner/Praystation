# Reproduce the collaboration report

Run from a disposable checkout of the review branch with full history, Git, Bash, Python 3.9+ and the .NET 10 SDK from global.json. Use approved dependency sources or your local cache. No model or API key is needed.

```sh
git submodule update --init --recursive
dotnet build Content.IntegrationTests
python3 Tools/blueprint/check.py
```

With a populated cache, the build can instead use `dotnet restore Content.IntegrationTests --source "$HOME/.nuget/packages" -p:NuGetAudit=false` followed by `dotnet build Content.IntegrationTests --no-restore -m:3`. This offline build does not audit dependencies.

The script checks tracked source anchors and runs two exact test filters sequentially. A missing or skipped case fails the count. It prints a new ignored JSON path under blueprint-out/data. Run `python3 Tools/blueprint/render.py PATH_TO_JSON` to refresh the standalone report from a passing run. Keep raw results local. Build first because vstest uses the existing DLL. Test results cover the in-process client and server. Source anchors alone establish neither runtime privacy nor UI quality.

## Optional local checks outside the platform report

Only on an idle machine with a built checkout. On macOS set DOTNET_ROOT to the directory containing dotnet. The first command starts and stops the private server without opening a client. The second requires a **preinstalled**, running Ollama on 127.0.0.1:11434 with cloud disabled and `qwen2.5:3b-instruct` installed locally. Skip if unavailable. Do not download a model or stop another session.

```sh
bash Tools/play_praystation_engineer_practice.sh --check interview
dotnet vstest bin/Content.IntegrationTests/Content.IntegrationTests.dll --TestCaseFilter:FullyQualifiedName=Content.IntegrationTests.Tests.Round.JobTest.InterviewLocalSpeech
```

Require all four cases to run. The explicit filter matters because general test runs can skip local model tests. Record the installed model digest and pass, fail and skip counts separately from the report.
