# Reproduction and independent review

Use an isolated checkout whose caller/compiler inputs match manifest source `44314c04628c6b68864c4110b6f78a50319fc22d`. Initialize the pinned Storm submodule. This evidence-only checkpoint changes no production/test files. Use the host SDK at `/Users/lynxstar/.dotnet/dotnet`; prepend its directory to PATH for child processes. Set `DOTNET_USE_POLLING_FILE_WATCHER=1` and `MSBUILDDISABLENODEREUSE=1`. Debug/net10.0, default xUnit scheduling and all existing class fixtures/lazies remain unchanged. No property tests occur in the selected population; no seed/trial override is installed.

`probe.py run` takes `/tmp/mist-performance-runner.lock`, refuses a busy dotnet/testhost/MSBuild runner, performs an untimed successful zero-warning `dotnet build Mist.slnx`, then runs the complete class-closure filter through the ledger with `LEDGER_NO_BUILD=1`. It inherits ledger stdout without piping/redirection and records wrapper elapsed, all observed competing processes and built identities. Outside jobs can still start later; such elapsed samples are excluded. Compiler-server service processes are retained separately in the final script; earlier control3 also counted its own preparation compiler service as outside activity. Do not terminate other processes. Wait for busy prerequisites, keeping deferrals, rather than timing beside them.

```bash
export PATH="/Users/lynxstar/.dotnet:$PATH"
export DOTNET_USE_POLLING_FILE_WATCHER=1
export MSBUILDDISABLENODEREUSE=1
git submodule update --init --recursive
dotnet build Mist.slnx
dotnet run --project tools/test-ledger/inventory-probe -- index "$PWD" "$PWD/TestResults/caller2496/source"
python3 tools/test-ledger/results/44314c04-d5dead48/analyze.py census
python3 tools/test-ledger/results/44314c04-d5dead48/probe.py run --label control
python3 tools/test-ledger/results/44314c04-d5dead48/probe.py apply
python3 tools/test-ledger/results/44314c04-d5dead48/probe.py run --label attribution --instrument
python3 tools/test-ledger/results/44314c04-d5dead48/probe.py restore
dotnet build Mist.slnx
dotnet format Mist.slnx --verify-no-changes
python3 tools/test-ledger/results/44314c04-d5dead48/baseline.py
python3 tools/test-ledger/results/44314c04-d5dead48/analyze.py normalize
python3 tools/test-ledger/results/44314c04-d5dead48/analyze.py recompute
python3 tools/test-ledger/results/44314c04-d5dead48/verify.py
git diff --check
```

These commands describe a fresh reproduction, not permission to overwrite existing captures. `apply` refuses an existing backup, `restore` refuses unexpected concurrent edits, and run labels cannot be reused. Use `--scratch TestResults/<owned-fresh-directory>` for another capture; no raw capture is written into the bundle. If a run defers, preserve it under its label and choose a new one. Recompute uses `attribution` as the primary site-count capture; name the successful decisive review capture accordingly. Additional instrumented attempts independently retain their entire rows and freshness results.

Independent review preserves the accepted bundle. After running a fresh decisive capture with `probe.py --scratch` in the reviewer worktree, copy `source.json.gz`, `ownership.json.gz`, `historical.json.gz` and `filter.txt` to an ignored review-output directory. Run `analyze.py normalize --scratch <review-scratch> --output <review-output>` and `analyze.py recompute --output <review-output>`. This validates the unchanged accepted extractor against reviewer-owned raw XML and compares every definition/entry/result attribute, counters/multiplicities/outcomes and exact timestamp/duration strings; audit decisive rows in that raw capture independently. Audit source, patch and byte-identical reversion; do not migrate or repair any test. The reviewer may reuse worker builds/format only for the identical restored input state, and must rerun the decisive attribution probe as the stage requires.

After the local checkpoint exists, `python3 tools/test-ledger/results/44314c04-d5dead48/verify.py --checkpoint HEAD` checks every file with Git, reconstructs the bundle and accepted dependencies from `git show`, and recomputes `historical.json.gz` and `derived.json.gz` byte-for-byte without raw files. It also checks historical case preservation, all sites, complete input repetition and measured freshness. This is not independent review; that is a later workflow step.

The worker used `control3`, `attribution`, `restored-final`, and `identity-attribution` as its four executed labels after four busy deferrals. A fresh second apply used `--scratch TestResults/caller2496-repeat`; the second capture wrote to primary scratch using `--label identity-attribution --instrument`, then restored from the repeat backup. Its named reason was missing first-capture binary hashes. Preparation builds are recorded in each attempt. No full-suite reprofile or optional candidate was run. Existing baseline/extractor validation is reused only for the exact accepted script/schema and historical population.
