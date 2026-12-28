# MIST-4700 CLI command vocabulary

Four consumers in four files previously carried their own lists of seven commands. All seven commands now have one declaration in `CliCommands`. Each entry gives the command word, positional role, lex and diagnostic-control allowances, help description, and handler. The two definitions of `mist 0.318.0` now share `CliCommands.VersionText`.

- `CliArgumentParser.ParseCore` looks up the first positional token by its exact spelling. It applies the selected entry's positional roles and checks whether the command permits lex mode. An unmatched first token still selects the default build command and stays in the project-folder position.
- `DiagnosticControlParser.Parse` uses the word lookup to leave a command token following bare `--warnings-as-errors` for the second pass. Its command validation reads the diagnostic-control allowance and word from the selected entry.
- `CliHelp.Write` formats the ordered entries and uses their diagnostic-control allowances in the options guide.
- `Program.Dispatch` calls the handler from the selected entry. `CliHost` uses the word in diagnostic output, and `DiagnosticOutput` uses the shared version string in JSON.

## Compatibility

No behavior correction was required. Flag consumption and its error order remain in the respective parsing passes, including the separate whitespace check for `--rid`. The no-command path still writes help, inspect can still omit its type name at parse time, and version still ignores its extra positional arguments.

### Original project corpus

On base `911735199`, the original and refactored CLIs ran all 472 projects
with `run --quiet`. Each project matched across exit status, stdout and
stderr.

| Group | Projects | Exit status counts on each build |
| --- | ---: | --- |
| Samples | 125 | 118 exited 0, 7 exited 1 |
| Staged programs | 293 | 250 exited 0, 41 exited 1, 1 exited 7, 1 exited 134 |
| Staged facts | 39 | 14 exited 0, 25 exited 1 |
| Architecture programs | 15 | 5 exited 0, 10 exited 1 |

Another 73 CLI invocations covered command-shaped folders, case
sensitivity, missing option values, diagnostic controls, help, and
dispatch. Seventy-two matched across all three outputs. The remaining
invocation, `mist test samples/Testing --quiet`, passed all five cases on
both builds. Its only differences were the reported restore time
(121 ms and 95 ms) and test time (12 ms and 7 ms).

### Rebased verification

On base `e720f5981`, 25 CLI comparisons matched in exit status, stdout and
stderr, including all 16 architecture projects, three library builds,
`AllFeaturesV2`, and five CLI probes. The new
`PureQualifiedSlotContextMismatch` project exited 1 on both builds and
printed the same MIST0144 and MIST0133 diagnostics.
`AllFeaturesV2` matched all 112,314 bytes of its stdout baseline with
empty stderr. Bare help matched all 1,860 bytes. Both `mist version`
and JSON diagnostics reported `mist 0.318.0`.

Main then advanced to `409b4a060` with test-only changes. With .NET SDK
10.0.103, the delivery build reported zero warnings and errors, the
format check was clean, and the full ledger run
`20261228-055303-3-swZHrv` passed 29,037 tests across four assemblies.

## Tests and state

One Tier 1 representative promotion case replaces the old seven command-word rows. The existing help-to-parser consistency case moves from Tier 1 to Tier 2 and checks both parsing passes over the help entries. The independent help, parser and diagnostic-control tests remain. No tests were added or removed at Tiers 3–6.

There are no added fields or settable properties assigned after declaration or construction. The only `ThreadStatic|ThreadLocal|AsyncLocal` match under `Source/Mist` names a type in emitted code in `TreeBuilder.Contexts.cs`. There is no such compiler field.

## For the owner

None.
