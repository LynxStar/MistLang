# Ownership v3 switch branch sample trial

MIST-2220 measured the compiler at `34ad04080` on macOS arm64 with .NET SDK 10.0.113. The sample import is `4b04bd4a9`, and the two demonstration fixes are `73ca9226e`. Both solution builds exited 0 with zero warnings and errors. Format verification at `73ca9226e` exited 0 with empty output. AllFeaturesV2 exited 1 at both sample commits with identical stderr, 24 errors across seven samples, and empty stdout. The stdout diff exited 1 against the 2,764-line imported baseline and again against the 2,758-line corrected baseline. Execution did not reach the sample programs.

## Verification commands

Commands were run from the isolated worktree root. In the sample and test commands, `DOTNET_USE_POLLING_FILE_WATCHER=1` enables the macOS polling watcher. The ledger runs the specified project and filter with `dotnet test --no-build`, a TRX logger and the solution binaries freshly built at the checkpoint.

```sh
/usr/sbin/taskpolicy -a dotnet build Mist.slnx
/usr/sbin/taskpolicy -a env DOTNET_USE_POLLING_FILE_WATCHER=1 dotnet run --project Source/Mist.CLI --no-build -- run samples/AllFeaturesV2 --quiet > "$trial/ov3-trial.out" 2> "$trial/ov3-trial.err"
diff "$trial/ov3-trial.out" samples/__baselines__/AllFeaturesV2.out
/usr/sbin/taskpolicy -a env DOTNET_USE_POLLING_FILE_WATCHER=1 LEDGER_NO_BUILD=1 tools/test-ledger/run.sh Test/Mist.Tests/Mist.Tests.csproj --filter 'FullyQualifiedName~Sample|FullyQualifiedName~AllFeatures|FullyQualifiedName~Baseline|FullyQualifiedName~Book|FullyQualifiedName~SpecProof'
/usr/sbin/taskpolicy -a dotnet format Mist.slnx --verify-no-changes
```

The actual `$trial` paths were `TestResults/ov3-switch/import` and `TestResults/ov3-switch/demos`. Each directory holds `build.log`, stdout, stderr, `stdout.diff` and exit status files. Format output and status are `TestResults/ov3-switch/format.log` and `TestResults/ov3-switch/format.exit`.

## Sample changes

The import matched `aa16b2f07` in both the index and working tree before the comment adjustment. The import commit retains the exact 2,764-line baseline from that revision. It adds `samples/Ownership/ExchangeDemos.mist`, removes `samples/Ownership/StructCopyDemo.mist` and imports the sample changes described by [Requirement 17](../requirements.md#requirement-17-samples-book-and-baseline). The imported 47 additions and 71 deletions from the switch base are listed in [the earlier baseline diff](https://github.com/LynxStar/MistLang/blob/8d39fa99e/specs/ownership-v3/port/samples-trial.md#baseline-changes-under-requirement-173) from the same starting baseline. The source audit in [the earlier trial](https://github.com/LynxStar/MistLang/blob/8d39fa99e/specs/ownership-v3/port/samples-trial.md#requirement-172-source-changes) covers the imported demonstrations.

The complete final sample-tree diff against `aa16b2f07` is confined to four files.

- `SubstructuralFieldDiscipline/Program.mist` drops the imported headings “Linear container: linear and affine fields”, “Constraint satisfaction: linear satisfies affine”, “1. Linear container holds linear and affine fields” and “5. Constraint satisfaction: linear satisfies affine”. The declarations, section output and existing proof comments already say what those headings convey. The operator amended the acceptance criterion to preserve the following three still-accurate comments from `34ad04080` verbatim. The first two describe the retained `LinearValueTaskHolder<T>` declaration and the third describes its section 16 use.

  ```text
  // PROOF: ValueTask<T> is linear — it can be stored in a linear container
  // PROOF: linear containers hold linear fields (Requirement 1 AC 1)
              // PROOF: ValueTask<int> is linear, linear container holds linear fields
  ```
- `Ownership/Program.mist:329` passes `v.Clone()` to `AcceptOwned`. Requirements 6.1, 6.3 and 6.8 give the concrete `Vec2` clone an owned result and a readonly view of the receiver. Its two `int` fields meet [ownership-v2 Criterion 8.6](../../ownership-v2/requirements.md#requirement-8-iclonable-interface--shared-to-owned-bridge) for deriving `Clone()`. The move under 6.6 and 21.2 consumes that fresh copy, leaving `v` live for the final read. Both values describe as `Vec2(3, 4)` by inspection, preserving the five `[value-tiers]` lines at baseline lines 1907–1911. The compile failures below prevent runtime confirmation.
- `ResourceTransfer/Program.mist` removes `ReassignHolder` and the section 15 heading and call. The demonstration replaces the holder of an installed value inside its `with` scope, which Requirement 20.1 refuses.
- `__baselines__/AllFeaturesV2.out` removes exactly the section 15 output below, lines 2423–2428 in `aa16b2f07`. The heading came from the caller, the two reads came from the demonstration body, `Token(29)` was released on leaving the `with`, and `Token(30)` was released on leaving the method after its final print.

  ```text
  --- 15. Reassigning the holder leaves the installed instance in context ---
    SeeInstalled sees Token(29)
    holder now sees Token(30)
    Token(29) released
    owning with left
    Token(30) released
  ```

Against `34ad04080`, `Ownership/Program.mist`, `Purity/Program.mist` and `ResourceTransfer/Program.mist` each add one comment line. The other sample files add zero.

## Change from the earlier 24 errors

The [MIST-2208 trial](https://github.com/LynxStar/MistLang/blob/8d39fa99e/specs/ownership-v3/port/samples-trial.md) ran the unadjusted import on `df7a7b6c8`. Both trials report 24 errors. Eighteen have the same file, message and column, six disappeared and six appeared. Neither demonstration edit changes the diagnostic set.

- The four `MIST0264` errors in `Ownership/ExchangeDemos.mist` at 95:29 and 101:30 (`old`), 151:29 (`rest`) and 157:28 (`top`), and the `MIST0263` at 198:16 (`Rotate`), disappear. The `MIST0264` at `SubstructuralFieldDiscipline/Program.mist:203:40` (`pending`) disappears too. The R8 exchange-result arm landed in `1da2f5528`. `Origins.Of` now recognizes a replacement of an Owned_Value as owned, including the optional task slot, so the return and destination rules accept the result under 1.3, 8.4, 8.5 and 8.7.
- Six `MIST0238` errors appear. `30adcccfb` ports the A4 union discipline answer in `ResultTransfers.Discipline`. It gives the affected unions their linear members' discipline, which triggers the legacy `OwnedSubstructuralBinding` check in `Rules/DisciplineAnalyzer.cs`. The sites are `Ownership/ExchangeDemos.mist:254:28` (`kept`) and `271:29` (`other`), `SubstructuralFieldDiscipline/Program.mist:203:40` (`pending`), and `ResultFoundation/Resources.mist:56:36`, `60:36` and `78:36` (three `result` declarations). The two earlier `MIST0238` errors on non-union locals remain.
- Four of the eighteen matching reports move with the comment adjustments in `SubstructuralFieldDiscipline/Program.mist`. The `MIST0263` at 125:16 moves to 124:16, the `MIST0486` at 121:52 moves to 120:52, the `MIST0486` at 134:52 moves to 133:52 and the `MIST0264` at 299:57 moves to 297:57. The other fourteen keep their file, line and column.

The earlier standalone `ResultFoundation` run reached execution and measured three missing drops. The current branch's three `MIST0238` errors block runtime comparison for that sample.

## AllFeaturesV2 diagnostics

Each entry preserves the compiler's file, line, column, ID and text. The worktree prefix is omitted. A4 is **Clone and discipline type judgments** and A8 is **Req 15 removals and descriptor switch-over**. [Inventory A](inventory-A.md)

R3 is **Declaration rules: owned fields, composites, disciplines, constraints**. R4 is **Declaration rules: declaration Tiers, async results, slot returns**. R8 is **Purity soundness** and R9 is **Switch-over**. [Inventory C](inventory-C.md)

Requirement numbers refer to [ownership v3](../requirements.md).

### DropSemantics (2)

```text
samples/DropSemantics/Program.mist(47,16): error MIST0263: 'Drop' returns owned but this value is not: field 'Value' is storage other references reach. An owned return is a construction, a clone, a call returning owned, a move from an owned binding, or a value of a type that cannot change.
samples/DropSemantics/Program.mist(40,22): error MIST0486: Cannot store owned value 'value' in non-owning field 'Value': the field would retain an alias outside the value's ownership and lifetime guarantees.
```

- `MIST0263` at 47:16 comes from [`Rules/OwnershipAnalyzer.cs`](../../../Source/Mist/ProgramAnalysis/Rules/OwnershipAnalyzer.cs). The legacy field origin makes `Value` look aliased. R9 retires that rule. Requirements 1.5 and 1.8 make the field and result owning, and 9.2 permits a type's own `Drop()` to move its field.
- `MIST0486` at 40:22 comes from [`Rules/OwnershipFlow.Stores.cs`](../../../Source/Mist/ProgramAnalysis/Rules/OwnershipFlow.Stores.cs). Its legacy slot classification misses the implicit owning field of a linear type under 1.5. R9 retires the rule and A8 supplies the revised owning-slot classification.

### NewtypeClones (6)

```text
samples/NewtypeClones/Program.mist(97,5): error MIST0186: 'Tiger' does not fill slot 'owned Tiger Clone()' of 'IClonable': its 'Clone' does not return owned, and a call through the slot hands its caller a value nothing else holds.
samples/NewtypeClones/Program.mist(126,5): error MIST0186: 'Lion' does not fill slot 'owned Lion Clone()' of 'IClonable': its 'Clone' does not return owned, and a call through the slot hands its caller a value nothing else holds.
samples/NewtypeClones/Program.mist(197,5): error MIST0186: 'Cell' does not fill slot 'owned Cell<T> Clone()' of 'IClonable': its 'Clone' does not return owned, and a call through the slot hands its caller a value nothing else holds.
samples/NewtypeClones/Program.mist(266,5): error MIST0186: 'Lynx' does not fill slot 'owned Lynx Clone()' of 'IClonable': its 'Clone' does not return owned, and a call through the slot hands its caller a value nothing else holds.
samples/NewtypeClones/Program.mist(311,5): error MIST0186: 'Node' does not fill slot 'owned Node<T> Clone()' of 'IClonable': its 'Clone' does not return owned, and a call through the slot hands its caller a value nothing else holds.
samples/NewtypeClones/Program.mist(336,5): error MIST0186: 'Link' does not fill slot 'owned Link Clone()' of 'IClonable': its 'Clone' does not return owned, and a call through the slot hands its caller a value nothing else holds.
```

All six `MIST0186` errors come from [`Rules/ConformanceAnalyzer.cs`](../../../Source/Mist/ProgramAnalysis/Rules/ConformanceAnalyzer.cs), which sees the legacy [Standard declaration](../../../Source/Standard/IClonable.mist) of `owned T Clone()`. A4 changes the slot to `T Clone() with readonly ref`. R4 supplies the slot-return judgment for owned specializations. Requirements 6.2 and 6.8 allow each ordinary class here to fill the slot with a Fresh result and no ownership tier.

### OpenUnions (1)

```text
samples/OpenUnions/Program.mist(197,5): error MIST0186: 'Held' does not fill slot 'owned Held<K> Clone()' of 'IClonable': its 'Clone' does not return owned, and a call through the slot hands its caller a value nothing else holds.
```

`MIST0186` at 197:5 has the same A4 and R4 cause as the six errors in [NewtypeClones](#newtypeclones-6). The legacy slot-return judgment in [`Rules/ConformanceAnalyzer.cs`](../../../Source/Mist/ProgramAnalysis/Rules/ConformanceAnalyzer.cs) demands `owned Held<K>` from the ordinary class.

### Ownership (4)

```text
samples/Ownership/ExchangeDemos.mist(235,29): error MIST0238: The 'owned' specifier cannot be applied to 'log' of linear type 'Logger': a substructural type carries its own discipline.
samples/Ownership/ExchangeDemos.mist(236,36): error MIST0238: The 'owned' specifier cannot be applied to 'rotated' of linear type 'Page': a substructural type carries its own discipline.
samples/Ownership/ExchangeDemos.mist(254,28): error MIST0238: The 'owned' specifier cannot be applied to 'kept' of linear type 'Page | void': a substructural type carries its own discipline.
samples/Ownership/ExchangeDemos.mist(271,29): error MIST0238: The 'owned' specifier cannot be applied to 'other' of linear type 'Page | void': a substructural type carries its own discipline.
```

All four `MIST0238` errors come from `OwnedSubstructuralBinding` in [`Rules/DisciplineAnalyzer.cs`](../../../Source/Mist/ProgramAnalysis/Rules/DisciplineAnalyzer.cs). R3 removes that legacy body check. Requirement 21.4 permits an owned binding as a move destination, including the linear locals and linear optionals here.

### ResourceTransfer (1)

```text
samples/ResourceTransfer/Program.mist(68,16): error MIST0486: Cannot store owned value 'kept' in non-owning field 'Kept': the field would retain an alias outside the value's ownership and lifetime guarantees.
```

`MIST0486` at 68:16 comes from [`Rules/OwnershipFlow.Stores.cs`](../../../Source/Mist/ProgramAnalysis/Rules/OwnershipFlow.Stores.cs), which treats `Kept` as non-owning. Requirement 1.5 makes the field owning. R9 retires the rule and A8 supplies the revised owning-slot classification.

### ResultFoundation (3)

```text
samples/ResultFoundation/Resources.mist(56,36): error MIST0238: The 'owned' specifier cannot be applied to 'result' of linear type 'Token | string': a substructural type carries its own discipline.
samples/ResultFoundation/Resources.mist(60,36): error MIST0238: The 'owned' specifier cannot be applied to 'result' of linear type 'Token | string': a substructural type carries its own discipline.
samples/ResultFoundation/Resources.mist(78,36): error MIST0238: The 'owned' specifier cannot be applied to 'result' of linear type 'Token | string': a substructural type carries its own discipline.
```

All three `MIST0238` errors come from `OwnedSubstructuralBinding` in [`Rules/DisciplineAnalyzer.cs`](../../../Source/Mist/ProgramAnalysis/Rules/DisciplineAnalyzer.cs). Requirement 19.1 gives the union the linear discipline of `Token`, and 19.2 and 21.4 allow its ownership to move into an owned local. R3 removes the legacy body check.

### SubstructuralFieldDiscipline (7)

```text
samples/SubstructuralFieldDiscipline/Program.mist(124,16): error MIST0263: 'Drop' returns owned but this value is not: field 'Value' is storage other references reach. An owned return is a construction, a clone, a call returning owned, a move from an owned binding, or a value of a type that cannot change.
samples/SubstructuralFieldDiscipline/Program.mist(120,52): error MIST0486: Cannot store owned value 'value' in non-owning field 'Value': the field would retain an alias outside the value's ownership and lifetime guarantees.
samples/SubstructuralFieldDiscipline/Program.mist(133,52): error MIST0486: Cannot store owned value 'value' in non-owning field 'Value': the field would retain an alias outside the value's ownership and lifetime guarantees.
samples/SubstructuralFieldDiscipline/Program.mist(206,20): error MIST0263: 'Resolve' returns owned but this value is not: 'Drop' does not return owned. An owned return is a construction, a clone, a call returning owned, a move from an owned binding, or a value of a type that cannot change.
samples/SubstructuralFieldDiscipline/Program.mist(199,76): error MIST0486: Cannot store owned value 'task' in non-owning field 'Pending': the field would retain an alias outside the value's ownership and lifetime guarantees.
samples/SubstructuralFieldDiscipline/Program.mist(297,57): error MIST0264: Cannot move this value into owned parameter 'task': it is neither fresh, moved from an owned binding, nor of a type that cannot change. An owned destination takes only what nothing else holds: a construction, a clone, a call returning owned, a move from an owned binding, or a value of a type that cannot change.
samples/SubstructuralFieldDiscipline/Program.mist(203,40): error MIST0238: The 'owned' specifier cannot be applied to 'pending' of linear type 'ValueTask<T> | void': a substructural type carries its own discipline.
```

- `MIST0263` at 124:16 comes from [`Rules/OwnershipAnalyzer.cs`](../../../Source/Mist/ProgramAnalysis/Rules/OwnershipAnalyzer.cs). The legacy field origin makes `Value` look aliased. R9 retires the rule. Requirements 1.5, 1.8 and 9.2 allow the owned field to be returned from its own `Drop()`.
- `MIST0486` at 120:52, 133:52 and 199:76 comes from [`Rules/OwnershipFlow.Stores.cs`](../../../Source/Mist/ProgramAnalysis/Rules/OwnershipFlow.Stores.cs). Its slot test treats the implicit owning fields `Value`, `Value` and `Pending` as non-owning. R9 retires the rule and A8 supplies the implicit owning slots of Requirement 1.5.
- `MIST0263` at 206:20 comes from [`Rules/OwnershipAnalyzer.cs`](../../../Source/Mist/ProgramAnalysis/Rules/OwnershipAnalyzer.cs). The legacy origin judgment sees the unqualified result of the linear task's `Drop()`, which the binder uses for `await task`. The `TaskSources.Consumed` case of the R8 port is still missing from [`Origins.cs`](../../../Source/Mist/ProgramAnalysis/Origins.cs). It recognizes the result as owned under Requirements 5.4 and 9.5. R9 retires this legacy return rule.
- `MIST0238` at 203:40 comes from `OwnedSubstructuralBinding` in [`Rules/DisciplineAnalyzer.cs`](../../../Source/Mist/ProgramAnalysis/Rules/DisciplineAnalyzer.cs). R3 removes the legacy body check. Requirement 9.5 specifies taking this optional task into an owned local before awaiting it.
- `MIST0264` at 297:57 comes from [`Rules/OwnedDestinations.cs`](../../../Source/Mist/ProgramAnalysis/Rules/OwnedDestinations.cs). The `TaskSources.Fresh` case of the R8 port is still missing from [`Origins.cs`](../../../Source/Mist/ProgramAnalysis/Origins.cs), so the legacy rule does not recognize the async block as a fresh task. Requirements 1.3 and 5.4 allow the new task as the owned argument. R9 retires this legacy destination rule.

## Standalone samples

At `73ca9226e`, each changed sample project was also run with the same CLI command, substituting its path for `samples/AllFeaturesV2`. The results are under `TestResults/ov3-switch/standalone`. The seven failing projects exited 1 with empty stdout and emitted exactly their respective errors listed above. The four runnable projects exited 0 with empty stderr and matched their final baseline sections byte for byte.

| Sample | Final baseline lines | Stdout lines |
| --- | ---: | ---: |
| AsyncDropChaining | 1760–1787 | 28 |
| AutomaticClone | 2740–2758 | 19 |
| Purity | 2274–2294 | 21 |
| ReadonlyLocals | 1344–1367 | 24 |

## Filtered tests

The base run at `34ad04080` passed all 16 cases (exit 0, `TestResults/ledger/20261204-084540`). The import and demonstration checkpoints each passed 13 and failed 3 (exit 1, `TestResults/ledger/20261204-084711` and `TestResults/ledger/20261204-084833`). Each ledger retains the console log, TRX and full failures.

| Failed test | Tier | Reason |
| --- | ---: | --- |
| `Mist.Tests.Integration.SamplesCompileAndMatchBaselineTest.AllFeaturesV2_CompilesRunsAndMatchesBaseline` | 6 | The CLI exits 1 with the 24 compile errors above, before the stdout assertion. |
| `Mist.Tests.Integration.SpecProofCodeMatchesSampleTest.EveryProofCodeBlock_AppearsVerbatim_InItsDesignatedSample` | 2 | The proof code for block 0 in each of `drop-semantics`, `ownership-v2`, `purity` and `substructural-field-discipline` differs from its imported sample. |
| `Mist.Tests.Integration.SpecProofCodeMatchesSampleTest.EveryExpectedOutputBlock_AppearsAsASlice_OfTheBaseline` | 2 | The expected output for block 0 in each of `ownership-v2`, `purity` and `substructural-field-discipline` is absent as a contiguous slice of the imported baseline. |

The two proof tests compare the proof text in the named specs against the migrated samples and baseline. The failures are already present at the import checkpoint, before the six-line baseline deletion.
