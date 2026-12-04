# Ownership v3 sample trial

MIST-2208 measured the integration compiler at `df7a7b6c8e8a3d03f9d784e1829d06236d0ba25a` on macOS arm64 with .NET SDK 10.0.113. The trial used the exact `samples/` tree and stdout baseline from `aa16b2f07`. `git diff --stat 862a73993 HEAD -- samples/` was empty before the import. The sample tree was restored before committing the report.

The solution built with **0 warnings and 0 errors**. Format verification exited 0 with no diagnostics. `AllFeaturesV2` reported **24 compile errors** across six samples, with empty stdout. Six standalone samples exactly matched their baseline sections. The same six samples that produced diagnostics in the aggregate run also failed alone. `ResultFoundation` ran with three missing drops. `ClrRefReadonly` has no standalone entry point.

## Commands

Run from the worktree root, where `dotnet` resolves to `/Users/lynxstar/.dotnet/dotnet`. `DOTNET_USE_POLLING_FILE_WATCHER=1` was set for the CLI runs and tests, following the repository's macOS test guidance.

```bash
git merge-base --is-ancestor df7a7b6c8 HEAD
git diff --stat 862a73993 HEAD -- samples/
git submodule update --init --recursive
git restore --source=aa16b2f07 --worktree -- samples/
dotnet build Mist.slnx
dotnet run --project Source/Mist.CLI --no-build -- run samples/AllFeaturesV2 --quiet > TestResults/ov3-trial.out 2> TestResults/ov3-trial.err
diff TestResults/ov3-trial.out samples/__baselines__/AllFeaturesV2.out

# The standalone command was run once per sample in the results table, with separate stdout and stderr capture.
dotnet run --project Source/Mist.CLI --no-build -- run "samples/$name" --quiet
diff -u "TestResults/ov3-trial/$name.expected.out" "$stdout"

dotnet test Test/Mist.Tests/Mist.Tests.csproj --filter 'FullyQualifiedName~Sample|FullyQualifiedName~AllFeatures|FullyQualifiedName~Baseline|FullyQualifiedName~Book' --results-directory "$PWD/TestResults/ov3-trial" --logger 'trx;LogFileName=filtered.trx'
dotnet format Mist.slnx --verify-no-changes
git diff --unified=0 862a73993 aa16b2f07 -- samples/__baselines__/AllFeaturesV2.out
git diff --no-renames --unified=0 862a73993 aa16b2f07 -- samples/
git restore --source=HEAD --worktree -- samples/
rm -- samples/Ownership/ExchangeDemos.mist
git status --short -- samples/
```

To verify the temporary import, a separate index was seeded from `aa16b2f07`, updated from `samples/` and diffed against that tree. The diff was empty. The normal index was clean. The standalones used the CLI built by the solution. Their stdout and stderr were captured separately under `TestResults/ov3-trial/`. Each runnable sample's successful stdout was compared byte for byte with its section of the v3 baseline.

## AllFeaturesV2 diagnostics

The run exited 1 with 24 errors and empty stdout. The stdout comparison exited 1 against the 2764-line v3 baseline. The program did not reach execution.

The messages below retain the compiler's file position, severity, ID and text. Rule paths starting with `Rules/` are relative to `Source/Mist/ProgramAnalysis/`. Packet IDs refer to [inventory A](inventory-A.md) or [inventory C](inventory-C.md). Requirement numbers refer to [ownership v3](../requirements.md).

### DropSemantics (2)

- `samples/DropSemantics/Program.mist:47:16` — error `MIST0263`

  > 'Drop' returns owned but this value is not: field 'Value' is storage other references reach. An owned return is a construction, a clone, a call returning owned, a move from an owned binding, or a value of a type that cannot change.

  (b) `Rules/OwnershipAnalyzer.cs` checks the return through legacy field provenance and rejects the implicit field `Value`. Requirements 1.5 and 1.8 make the field and return owning, and 9.2 allows the type's own `Drop()` to return its field. R9 replaces this return check.

- `samples/DropSemantics/Program.mist:40:22` — error `MIST0486`

  > Cannot store owned value 'value' in non-owning field 'Value': the field would retain an alias outside the value's ownership and lifetime guarantees.

  (b) `Rules/OwnershipFlow.Judge.cs` routes the store to `Rules/OwnershipFlow.Stores.cs` because the legacy `OwnedSlots.OwnedSlot` does not see `Value` as owning. Requirement 1.5 makes the instance field of this linear or affine type owned. A8 records the slot rewrite and R9 retires the legacy body rule.


### NewtypeClones (6)

- `samples/NewtypeClones/Program.mist:97:5` — error `MIST0186`

  > 'Tiger' does not fill slot 'owned Tiger Clone()' of 'IClonable': its 'Clone' does not return owned, and a call through the slot hands its caller a value nothing else holds.

  (a) A4. The tip still declares the slot as `owned T Clone()` in `Source/Standard/IClonable.mist`. `Rules/ConformanceAnalyzer.cs` reports the mismatch for the ordinary class. At `aa16b2f07`, `Source/Standard/IClonable.mist` declares `T Clone()`. The R4 `Source/Mist/ProgramAnalysis/SlotSignatures.cs` limits the implicit owned-return obligation to a Clone slot specialized to an Owned_Value. Requirements 6.2 and 6.8 allow the ordinary Fresh filler.

- `samples/NewtypeClones/Program.mist:126:5` — error `MIST0186`

  > 'Lion' does not fill slot 'owned Lion Clone()' of 'IClonable': its 'Clone' does not return owned, and a call through the slot hands its caller a value nothing else holds.

  (a) A4. The tip still declares the slot as `owned T Clone()` in `Source/Standard/IClonable.mist`. `Rules/ConformanceAnalyzer.cs` reports the mismatch for the ordinary class. At `aa16b2f07`, `Source/Standard/IClonable.mist` declares `T Clone()`. The R4 `Source/Mist/ProgramAnalysis/SlotSignatures.cs` limits the implicit owned-return obligation to a Clone slot specialized to an Owned_Value. Requirements 6.2 and 6.8 allow the ordinary Fresh filler.

- `samples/NewtypeClones/Program.mist:197:5` — error `MIST0186`

  > 'Cell' does not fill slot 'owned Cell<T> Clone()' of 'IClonable': its 'Clone' does not return owned, and a call through the slot hands its caller a value nothing else holds.

  (a) A4. The tip still declares the slot as `owned T Clone()` in `Source/Standard/IClonable.mist`. `Rules/ConformanceAnalyzer.cs` reports the mismatch for the ordinary class. At `aa16b2f07`, `Source/Standard/IClonable.mist` declares `T Clone()`. The R4 `Source/Mist/ProgramAnalysis/SlotSignatures.cs` limits the implicit owned-return obligation to a Clone slot specialized to an Owned_Value. Requirements 6.2 and 6.8 allow the ordinary Fresh filler.

- `samples/NewtypeClones/Program.mist:266:5` — error `MIST0186`

  > 'Lynx' does not fill slot 'owned Lynx Clone()' of 'IClonable': its 'Clone' does not return owned, and a call through the slot hands its caller a value nothing else holds.

  (a) A4. The tip still declares the slot as `owned T Clone()` in `Source/Standard/IClonable.mist`. `Rules/ConformanceAnalyzer.cs` reports the mismatch for the ordinary class. At `aa16b2f07`, `Source/Standard/IClonable.mist` declares `T Clone()`. The R4 `Source/Mist/ProgramAnalysis/SlotSignatures.cs` limits the implicit owned-return obligation to a Clone slot specialized to an Owned_Value. Requirements 6.2 and 6.8 allow the ordinary Fresh filler.

- `samples/NewtypeClones/Program.mist:311:5` — error `MIST0186`

  > 'Node' does not fill slot 'owned Node<T> Clone()' of 'IClonable': its 'Clone' does not return owned, and a call through the slot hands its caller a value nothing else holds.

  (a) A4. The tip still declares the slot as `owned T Clone()` in `Source/Standard/IClonable.mist`. `Rules/ConformanceAnalyzer.cs` reports the mismatch for the ordinary class. At `aa16b2f07`, `Source/Standard/IClonable.mist` declares `T Clone()`. The R4 `Source/Mist/ProgramAnalysis/SlotSignatures.cs` limits the implicit owned-return obligation to a Clone slot specialized to an Owned_Value. Requirements 6.2 and 6.8 allow the ordinary Fresh filler.

- `samples/NewtypeClones/Program.mist:336:5` — error `MIST0186`

  > 'Link' does not fill slot 'owned Link Clone()' of 'IClonable': its 'Clone' does not return owned, and a call through the slot hands its caller a value nothing else holds.

  (a) A4. The tip still declares the slot as `owned T Clone()` in `Source/Standard/IClonable.mist`. `Rules/ConformanceAnalyzer.cs` reports the mismatch for the ordinary class. At `aa16b2f07`, `Source/Standard/IClonable.mist` declares `T Clone()`. The R4 `Source/Mist/ProgramAnalysis/SlotSignatures.cs` limits the implicit owned-return obligation to a Clone slot specialized to an Owned_Value. Requirements 6.2 and 6.8 allow the ordinary Fresh filler.


### OpenUnions (1)

- `samples/OpenUnions/Program.mist:197:5` — error `MIST0186`

  > 'Held' does not fill slot 'owned Held<K> Clone()' of 'IClonable': its 'Clone' does not return owned, and a call through the slot hands its caller a value nothing else holds.

  (a) A4. The tip still declares the slot as `owned T Clone()` in `Source/Standard/IClonable.mist`. `Rules/ConformanceAnalyzer.cs` reports the mismatch for the ordinary class. At `aa16b2f07`, `Source/Standard/IClonable.mist` declares `T Clone()`. The R4 `Source/Mist/ProgramAnalysis/SlotSignatures.cs` limits the implicit owned-return obligation to a Clone slot specialized to an Owned_Value. Requirements 6.2 and 6.8 allow the ordinary Fresh filler.


### Ownership (7)

- `samples/Ownership/ExchangeDemos.mist:95:29` — error `MIST0264`

  > Cannot move this value into owned binding 'old': it is neither fresh, moved from an owned binding, nor of a type that cannot change. An owned destination takes only what nothing else holds: a construction, a clone, a call returning owned, a move from an owned binding, or a value of a type that cannot change.

  (a) R8. `=:` yields ownership of the old slot value under 8.5 and 8.7. The glossary and 7.3 define a `borrowed ref` parameter an owning slot. `aa16b2f07:Source/Mist/ProgramAnalysis/Origins.cs` classifies this `ReplaceExpression` as owned when the slot holds an Owned_Value. The tip propagates the slot's old provenance and `Rules/OwnedDestinations.cs` refuses the result.

- `samples/Ownership/ExchangeDemos.mist:101:30` — error `MIST0264`

  > Cannot move this value into owned binding 'old': it is neither fresh, moved from an owned binding, nor of a type that cannot change. An owned destination takes only what nothing else holds: a construction, a clone, a call returning owned, a move from an owned binding, or a value of a type that cannot change.

  (a) R8. `=:` yields ownership of the old slot value under 8.5 and 8.7. The glossary and 7.3 define a `borrowed ref` parameter an owning slot. `aa16b2f07:Source/Mist/ProgramAnalysis/Origins.cs` classifies this `ReplaceExpression` as owned when the slot holds an Owned_Value. The tip propagates the slot's old provenance and `Rules/OwnedDestinations.cs` refuses the result.

- `samples/Ownership/ExchangeDemos.mist:151:29` — error `MIST0264`

  > Cannot move this value into owned binding 'rest': it is neither fresh, moved from an owned binding, nor of a type that cannot change. An owned destination takes only what nothing else holds: a construction, a clone, a call returning owned, a move from an owned binding, or a value of a type that cannot change.

  (a) R8. `:=` yields ownership of the old slot value under 8.4 and 8.7. `aa16b2f07:Source/Mist/ProgramAnalysis/Origins.cs` classifies this `ReplaceExpression` as owned when the slot holds an Owned_Value. The tip propagates the slot's old provenance and `Rules/OwnedDestinations.cs` refuses the result.

- `samples/Ownership/ExchangeDemos.mist:157:28` — error `MIST0264`

  > Cannot move this value into owned binding 'top': it is neither fresh, moved from an owned binding, nor of a type that cannot change. An owned destination takes only what nothing else holds: a construction, a clone, a call returning owned, a move from an owned binding, or a value of a type that cannot change.

  (a) R8. `:=` yields ownership of the old slot value under 8.4 and 8.7. `aa16b2f07:Source/Mist/ProgramAnalysis/Origins.cs` classifies this `ReplaceExpression` as owned when the slot holds an Owned_Value. The tip propagates the slot's old provenance and `Rules/OwnedDestinations.cs` refuses the result.

- `samples/Ownership/ExchangeDemos.mist:198:16` — error `MIST0263`

  > 'Rotate' returns owned but this value is not: it is neither fresh, moved from an owned binding, nor of a type that cannot change. An owned return is a construction, a clone, a call returning owned, a move from an owned binding, or a value of a type that cannot change.

  (a) R8. `=:` yields ownership of the old slot value under 8.5 and 8.7. `aa16b2f07:Source/Mist/ProgramAnalysis/Origins.cs` classifies this `ReplaceExpression` as owned when the slot holds an Owned_Value. The tip propagates the slot's old provenance and `Rules/OwnershipAnalyzer.cs` refuses the result.

- `samples/Ownership/ExchangeDemos.mist:235:29` — error `MIST0238`

  > The 'owned' specifier cannot be applied to 'log' of linear type 'Logger': a substructural type carries its own discipline.

  (b) `Rules/DisciplineAnalyzer.cs` rejects an explicit owned local of a linear type. Linear types are Owned_Types (glossary), and 21.4 permits an owned local as a move destination. R3 includes removing this check.

- `samples/Ownership/ExchangeDemos.mist:236:36` — error `MIST0238`

  > The 'owned' specifier cannot be applied to 'rotated' of linear type 'Page': a substructural type carries its own discipline.

  (b) `Rules/DisciplineAnalyzer.cs` rejects an explicit owned local of a linear type. Linear types are Owned_Types (glossary), and 21.4 permits an owned local as a move destination. R3 includes removing this check.


### ResourceTransfer (1)

- `samples/ResourceTransfer/Program.mist:68:16` — error `MIST0486`

  > Cannot store owned value 'kept' in non-owning field 'Kept': the field would retain an alias outside the value's ownership and lifetime guarantees.

  (b) `Rules/OwnershipFlow.Judge.cs` routes the store to `Rules/OwnershipFlow.Stores.cs` because the legacy `OwnedSlots.OwnedSlot` does not see `Kept` as owning. Requirement 1.5 makes the instance field of this linear or affine type owned. A8 records the slot rewrite and R9 retires the legacy body rule.


### SubstructuralFieldDiscipline (7)

- `samples/SubstructuralFieldDiscipline/Program.mist:125:16` — error `MIST0263`

  > 'Drop' returns owned but this value is not: field 'Value' is storage other references reach. An owned return is a construction, a clone, a call returning owned, a move from an owned binding, or a value of a type that cannot change.

  (b) `Rules/OwnershipAnalyzer.cs` checks the return through legacy field provenance and rejects the implicit field `Value`. Requirements 1.5 and 1.8 make the field and return owning, and 9.2 allows the type's own `Drop()` to return its field. R9 replaces this return check.

- `samples/SubstructuralFieldDiscipline/Program.mist:121:52` — error `MIST0486`

  > Cannot store owned value 'value' in non-owning field 'Value': the field would retain an alias outside the value's ownership and lifetime guarantees.

  (b) `Rules/OwnershipFlow.Judge.cs` routes the store to `Rules/OwnershipFlow.Stores.cs` because the legacy `OwnedSlots.OwnedSlot` does not see `Value` as owning. Requirement 1.5 makes the instance field of this linear or affine type owned. A8 records the slot rewrite and R9 retires the legacy body rule.

- `samples/SubstructuralFieldDiscipline/Program.mist:134:52` — error `MIST0486`

  > Cannot store owned value 'value' in non-owning field 'Value': the field would retain an alias outside the value's ownership and lifetime guarantees.

  (b) `Rules/OwnershipFlow.Judge.cs` routes the store to `Rules/OwnershipFlow.Stores.cs` because the legacy `OwnedSlots.OwnedSlot` does not see `Value` as owning. Requirement 1.5 makes the instance field of this linear or affine type owned. A8 records the slot rewrite and R9 retires the legacy body rule.

- `samples/SubstructuralFieldDiscipline/Program.mist:206:20` — error `MIST0263`

  > 'Resolve' returns owned but this value is not: 'Drop' does not return owned. An owned return is a construction, a clone, a call returning owned, a move from an owned binding, or a value of a type that cannot change.

  (a) R8. `await task` consumes the owned linear `ValueTask<T>` and the bound operation takes its result through `Drop`. The tip's `Origins.Of` lacks the `TaskSources.Consumed` case, so `Rules/OwnershipAnalyzer.cs` asks whether the bound `Drop` declares an owned return. The case in `aa16b2f07:Source/Mist/ProgramAnalysis/Origins.cs` recognizes that result as owned. Requirements 5.4 and 9.5 permit the await.

- `samples/SubstructuralFieldDiscipline/Program.mist:203:40` — error `MIST0264`

  > Cannot move this value into owned binding 'pending': it is neither fresh, moved from an owned binding, nor of a type that cannot change. An owned destination takes only what nothing else holds: a construction, a clone, a call returning owned, a move from an owned binding, or a value of a type that cannot change.

  (a) R8. `:=` yields ownership of the old slot value under 8.4 and 8.7. Requirement 9.5 shows this exact take before await. `aa16b2f07:Source/Mist/ProgramAnalysis/Origins.cs` classifies this `ReplaceExpression` as owned when the slot holds an Owned_Value. The tip propagates the slot's old provenance and `Rules/OwnedDestinations.cs` refuses the result.

- `samples/SubstructuralFieldDiscipline/Program.mist:199:76` — error `MIST0486`

  > Cannot store owned value 'task' in non-owning field 'Pending': the field would retain an alias outside the value's ownership and lifetime guarantees.

  (b) `Rules/OwnershipFlow.Judge.cs` routes the store to `Rules/OwnershipFlow.Stores.cs` because the legacy `OwnedSlots.OwnedSlot` does not see `Pending` as owning. Requirement 1.5 makes the instance field of this linear or affine type owned. A8 records the slot rewrite and R9 retires the legacy body rule.

- `samples/SubstructuralFieldDiscipline/Program.mist:299:57` — error `MIST0264`

  > Cannot move this value into owned parameter 'task': it is neither fresh, moved from an owned binding, nor of a type that cannot change. An owned destination takes only what nothing else holds: a construction, a clone, a call returning owned, a move from an owned binding, or a value of a type that cannot change.

  (a) R8. `async valuetask { return 7; }` creates the task passed to the owned constructor parameter. `aa16b2f07:Source/Mist/ProgramAnalysis/Origins.cs` recognizes it using `TaskSources.Fresh` (`Source/Mist/ProgramAnalysis/TaskSources.cs`). The helper exists on the tip, but `Origins.Of` lacks its case and `Rules/OwnedDestinations.cs` rejects the source. Requirement 5.4 permits `ValueTask<int>`.

## Standalone runs

Each matching run had empty stderr. Baseline line numbers refer to the imported `AllFeaturesV2.out`. The failed runs below had empty stdout. Where diagnostics match the aggregate run, the link provides the complete list and causes.

| Sample | Exit | Result |
| --- | ---: | --- |
| AsyncDropChaining | 0 | Identical to baseline lines 1760–1787 (28 lines). |
| AutomaticClone | 0 | Identical to baseline lines 2746–2764 (19 lines). |
| ClrRefReadonly | — | `Program.mist:8` supplies `RunDemo`. Its project has no entry point. Aggregate baseline lines 2302–2305 were unreachable. |
| DropSemantics | 1 | Same 2 diagnostics as [DropSemantics](#dropsemantics-2). |
| FullAccessibilityModel | 0 | Identical to baseline lines 308–316 (9 lines). |
| NewtypeClones | 1 | Same 6 diagnostics as [NewtypeClones](#newtypeclones-6). |
| OpenUnions | 1 | Same 1 diagnostic as [OpenUnions](#openunions-1). |
| Ownership | 1 | Same 7 diagnostics as [Ownership](#ownership-7). |
| Purity | 0 | Identical to baseline lines 2274–2294 (21 lines). |
| ReadonlyLocals | 0 | Identical to baseline lines 1344–1367 (24 lines). |
| RefParameters | 0 | Identical to baseline lines 974–987 (14 lines). |
| ResourceTransfer | 1 | Same 1 diagnostic as [ResourceTransfer](#resourcetransfer-1). |
| ResultFoundation | 0 | See the [standalone ResultFoundation result](#standalone-resultfoundation). |
| SubstructuralFieldDiscipline | 1 | Same 7 diagnostics as [SubstructuralFieldDiscipline](#substructuralfielddiscipline-7). |

### Standalone ResultFoundation

The sample exited 0 with empty stderr and 55 stdout lines against its 58-line baseline section (lines 2576–2633). Its full stdout diff follows. The hunk line numbers are relative to the sample section.

```diff
--- ResultFoundation baseline at aa16b2f07
+++ ResultFoundation standalone trial
@@ -48,11 +48,8 @@
 drop=1
 error=failed
 payload=2
-drop=2
 success=2
 inspected=3
-drop=3
 fresh=5
 drop=5
 snapshot=4
-drop=4
```

All three lines come from `samples/ResultFoundation/Resources.mist:16`, where `Token.Drop()` prints its ID.

| Missing line | Mist source site | Cause |
| --- | --- | --- |
| `drop=2` (baseline line 2626) | `Resources.mist:37–40` moves the payload into `token` and returns. | (a) P5. The emitted branch returns without releasing the pattern owner. The old branch's `Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.PatternOwners.cs` emits the ownership hand-off and branch-exit release. Requirements 10.3 and 19.1–2 make the bound `token` responsible for the drop on return. |
| `drop=3` (baseline line 2629) | `Resources.mist:60–69` reads the payload through a plain pattern. The union owns it until block exit. | (a) P2. `DropInsertion.DropsAtScopeExit` on the tip checks the outer type's discipline. At `aa16b2f07`, `Source/Mist/Backends/CSharpTranspiler/Lowering/DropInsertion.cs` also checks union members. The emitted union carrier has a `Drop()` for its `Token` variant, but the block has no union release. Requirements 10.1 and 19.1 keep that release with the union. |
| `drop=4` (baseline line 2633) | `Resources.mist:79–82` moves the payload into `token` and exits the branch. | (a) P5. The emitted branch ends without releasing the pattern owner. The old branch's `Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.PatternOwners.cs` emits this release under Requirements 10.3 and 19.1–2. |

The explicit `token.Drop()` at `Resources.mist:74` produced `drop=5`. The emitted code supporting the diagnosis is in `samples/ResultFoundation/out/ResultFoundation/Resources.cs:48–115` and `samples/ResultFoundation/out/__Unions.g.cs:52–58` in the trial worktree. [Inventory B](inventory-B.md)

## Requirement 17.2 source changes

These are findings from the sample sources at `aa16b2f07`. The runner results above establish which demonstrations executed on the integration tip.

| Requirement 17.2 row | Evidence in the v3-form samples |
| --- | --- |
| `Ownership/Program.mist` | Yes. `NonOwnedBindingDemo` and `OwnedFieldDemo` are gone. `Container` now holds an `Engine` (lines 87–105). `ExchangeDemos.mist:23` takes `pair.Left` with `:=` and line 34 refills it with `=:`. It has field lending (lines 40–58), slot borrowing (91–131), exchange (215–243) and both pattern forms (245–278). `Program.mist:588–607` calls the demonstrations. |
| `Ownership/StructCopyDemo.mist` | Yes. The entire demonstration of an owned field on an ordinary struct is deleted. |
| `AutomaticClone` | Yes. `Program.mist:49–79` declares the former ordinary holders `Margin`, `Box<T>` and `Holder<T>` owned. `Style` is owned at line 19. |
| `Purity/Program.mist` | Yes. `Seeded`, `Counted` and `Turned` create ordinary locals (lines 44, 53 and 183). `Size(frozen List<int>)` and its calls are removed. `Run` now calls `Seeded` and `Counted` directly (lines 59–63). This removes the G1 demonstration. |
| `NewtypeClones` and `OpenUnions` | Yes. `NewtypeClones/Program.mist:97,126,197,266,311,336` and `OpenUnions/Program.mist:197` use unqualified return types for their ordinary classes' `Clone()` methods. Their return expressions construct fresh values (Requirement 6.2). |
| `DropSemantics` and `ResourceTransfer` | Yes. `DropSemantics/Program.mist:38,44,128,134,291` and `ResourceTransfer/Program.mist:66,75,240` spell out the owned parameters and results required by 1.7 and 1.8. `AsyncDropChaining/Program.mist:61` makes the same change for `DropChainBox.Drop()`. |
| `SubstructuralFieldDiscipline` | Yes. `LinearHoldsPlain`, `AffineHoldsPlain`, `LinearHoldsRelevant` and `LinearTaskHolder<T>` and their calls are gone. `Program.mist:196–208` makes the `ValueTask<T>` field optional, takes it with `:=` then moves the task out with an owned pattern before awaiting it (9.5). |
| `ResultFoundation/Resources.mist` | Yes. `Make` and `Consume` use `owned Token \| string` at lines 22 and 35. `OwnedError`, `PropagateOwnedError` and the other `Result` demonstrations carrying owned payloads are removed. Lines 37, 61, 71 and 79 exercise lease or move inspection of the replacement union (14.3 and 19). |

## Comment line counts

The counts come from the added and removed lines of `git diff --no-renames --unified=0 862a73993 aa16b2f07 -- samples/`. A line counts when its first non-blank characters are `//`. Replacing a comment counts as one addition and one removal.

| File under `samples/` | Added | Removed |
| --- | ---: | ---: |
| `AGENTS.md` | 0 | 0 |
| `AsyncDropChaining/Program.mist` | 0 | 0 |
| `AutomaticClone/Program.mist` | 0 | 0 |
| `DropSemantics/Program.mist` | 0 | 0 |
| `NewtypeClones/Program.mist` | 0 | 0 |
| `OpenUnions/Program.mist` | 0 | 0 |
| `Ownership/ExchangeDemos.mist` | 0 | 0 |
| `Ownership/Program.mist` | 1 | 41 |
| `Ownership/StructCopyDemo.mist` | 0 | 0 |
| `Purity/Program.mist` | 1 | 4 |
| `ReadonlyLocals/Program.mist` | 0 | 0 |
| `ResourceTransfer/Program.mist` | 1 | 1 |
| `ResultFoundation/Resources.mist` | 0 | 0 |
| `SubstructuralFieldDiscipline/Program.mist` | 4 | 15 |
| `__baselines__/AllFeaturesV2.out` | 0 | 0 |

## Remaining uses the v3 spec refuses

These are source audit findings at `aa16b2f07`. The trial compiler still registered the legacy body rules.

- `samples/Ownership/Program.mist:329–330` passes a mutable owned `Vec2` to `AcceptOwned` and then reads `v` again. Requirement 6.6 makes the copy from an owner a move, and the Moved row of 21.2 refuses the read.
- `samples/ResourceTransfer/Program.mist:340–342` replaces `holder` inside the `with(holder)` that installed its `Token`. Requirement 20.1 specifically removes the earlier permission to reinitialize the holder inside that scope.

## Baseline changes under Requirement 17.3

The baseline diff from 862a73993 to aa16b2f07 has 47 additions and 71 removals across five samples. The following hunks list every changed line.

### SubstructuralFieldDiscipline

```diff
@@ -1626,5 +1625,0 @@
---- 3. Linear container holds relevant field ---
-  LinearHoldsRelevant.Drop()
-  RelevantToken(3).Drop()
---- 4. Linear container holds unrestricted field ---
-  LinearHoldsPlain.Drop()
@@ -1634,2 +1628,0 @@
---- 6. Affine container holds unrestricted field ---
-  AffineHoldsPlain.Drop()
@@ -1654,4 +1646,0 @@
---- 13. Linear satisfies relevant constraint ---
-  RelevantBoxWithLinear.Drop()
-  RelevantBox<T>.Drop()
-  LinearToken(13).Drop()
@@ -1662,4 +1650,0 @@
---- 15. Task<T> stored in linear container ---
-  LinearTaskHolder<T>.Resolve()
-  result=99
-  LinearTaskHolder<T>.Drop()
```

### Ownership

```diff
@@ -1893,8 +1877,0 @@
-[non-owned-binding] readonly method=10
-[non-owned-binding] describe=Widget(10, alpha)
-[non-owned-binding] field from method=Widget(10, label-1)
-[non-owned-binding] field from move=Widget(10, label-2)
-[non-owned-binding] field from clone=Widget(10, shared-label)
-[non-owned-binding] shared still usable=shared-label
-[non-owned-binding] after move=Widget(10, shared-label)
-[non-owned-binding] unrestricted mutable call=Widget(99, shared)
@@ -1905,4 +1882,4 @@
-[provenance] initial=Container(Inner=Widget(1, first))
-[provenance] after replace=Container(Inner=Widget(2, second))
-[provenance] c2=Container(Inner=Widget(3, third))
-[iclonable] shared=Config(Timeout=30, Host=localhost)
+[provenance] initial=Container(Inner=Engine(Rpm=1, Temp=10))
+[provenance] after replace=Container(Inner=Engine(Rpm=2, Temp=20))
+[provenance] c2=Container(Inner=Engine(Rpm=3, Temp=30))
+[iclonable] source=Config(Timeout=30, Host=localhost)
@@ -1910 +1887 @@
-[iclonable] shared after modify=Config(Timeout=60, Host=localhost)
+[iclonable] source after modify=Config(Timeout=60, Host=localhost)
@@ -1912,5 +1889,3 @@
-[iclonable] implicit clone=Config(Timeout=60, Host=localhost)
-[iclonable] shared after second modify=Config(Timeout=90, Host=localhost)
-[iclonable] implicit clone unaffected=Config(Timeout=60, Host=localhost)
-[iclonable] vault from shared=Vault(Setting=Config(Timeout=90, Host=localhost))
-[iclonable] shared after host change=Config(Timeout=90, Host=remote)
+[iclonable] source after second modify=Config(Timeout=90, Host=localhost)
+[iclonable] vault from source=Vault(Setting=Config(Timeout=90, Host=localhost))
+[iclonable] source after host change=Config(Timeout=90, Host=remote)
@@ -1949 +1924 @@
-[move] after owned-to-unrestricted=Engine(Rpm=4000, Temp=110)
+[move] after owned-to-inferred=Engine(Rpm=4000, Temp=110)
@@ -1956,9 +1930,0 @@
-[owned-field] initial=Document(v1: Hello, world)
-[owned-field] after update=Document(v2: Updated content)
-[owned-field] after bump=Document(v3: Updated content)
-[owned-field] direct assign=Document(v3: Direct assignment)
-[owned-field] cloned=Document(v3: Cloned content)
-[owned-field] shared still alive=Cloned content
-[owned-field] version set=Document(v99: Cloned content)
-[owned-field] shared write=Document(v2: shared-updated)
-[owned-field] shared clone-read=shared-updated
@@ -1968,11 +1934,12 @@
-[partial-move] extracted=alpha
-[partial-move] right still live=beta
-[partial-move] cloned from right=beta
-[partial-move] right after clone=beta
-[partial-move] left restored=restored
-[partial-move] both live, left=restored, right=beta
-[field-lending] frozen left=alpha
-[field-lending] right during freeze=beta
-[field-lending] right after write=modified-during-freeze
-[field-lending] left after freeze ends=alpha
-[field-lending] both live again, left=alpha, right=modified-during-freeze
+[partial-move] taken=Engine(Rpm=100, Temp=10)
+[partial-move] left holds its default=Engine(Rpm=0, Temp=0)
+[partial-move] right still live=Engine(Rpm=200, Temp=20)
+[partial-move] clone of right changed=Engine(Rpm=1200, Temp=120)
+[partial-move] right after clone=Engine(Rpm=200, Temp=20)
+[partial-move] left restored=Engine(Rpm=105, Temp=10)
+[partial-move] replaced default=Engine(Rpm=0, Temp=0)
+[field-lending] frozen left=Engine(Rpm=300, Temp=30)
+[field-lending] right during freeze=Engine(Rpm=400, Temp=40)
+[field-lending] right after write=Engine(Rpm=450, Temp=45)
+[field-lending] frozen left unchanged=Engine(Rpm=300, Temp=30)
+[field-lending] left written after freeze ends=Engine(Rpm=301, Temp=30)
@@ -1982 +1949 @@
-[this-tier] shared summary=Account(Bob, balance=200)
+[this-tier] inferred summary=Account(Bob, balance=200)
@@ -1989,2 +1956,24 @@
-[struct-copy] original plain=7, owned=1
-[struct-copy] original plain=99, owned=1
+[slot-borrow] rotated out Session(1)
+[slot-borrow] caller's local now holds Session(2)
+[slot-borrow] rotated out Session(1)
+[slot-borrow] desk's field now holds Session(2)
+[slot-borrow] narrowed to Session(3)
+[slot-borrow] cleared Session(3)
+[slot-borrow] tested again after the call: empty
+[exchange] popped 3, 2, 1; empty after=True
+[exchange] swapped left=Engine(Rpm=20, Temp=2) right=Engine(Rpm=10, Temp=1)
+[exchange] replace result used: Page(1) out, Page(2) in
+[page] Page(2) released
+[exchange] after the replace statement
+[exchange] replace result dropped: Page(3) in
+[page] Page(1) released
+[page] Page(3) released
+[exchange] logger scope ended
+[pattern] leased Page(7)
+[pattern] lender still holds Page(7)
+[pattern] consumed Page(7)
+[page] Page(7) released
+[pattern] after the moving pattern
+[pattern] moved Page(8) into the branch
+[page] Page(8) released
+[pattern] after the branch
```

### Purity

```diff
@@ -2287,2 +2275,0 @@
-[core] Size(xs)=2
-[core] Size(xs) after Add=3
```

### ResultFoundation

```diff
@@ -2638,5 +2624,0 @@
-nested payload=8
-drop=8
-success=8
-owned error=9
-drop=9
@@ -2650,4 +2631,0 @@
-payload=6
-drop=6
-success=6
-owned=7
```

### AutomaticClone

```diff
@@ -2770,3 +2748 @@
-  local: shared=99 mine=1
-  plain parameter copy=1099 shared=99
-  borrowed parameter copy=2099 shared=99 label=a
+  borrowed parameter copy=2099 source=99 label=a
```

## Filtered tests

The filter ran 16 cases and exited 1, with 13 passed and 3 failed. The full console log and TRX are `TestResults/ov3-trial/filtered.log` and `TestResults/ov3-trial/filtered.trx` in the trial worktree. Failure messages below use repo-relative paths.

- `Mist.Tests.Integration.BodyBindingIntegrationTests.SimpliestSample_BindsWithNoSentinels` passed (Tier 3).
- `Mist.Tests.Integration.MemoizationCorrectnessAndPerformanceTests.AllFeaturesV2_ParsesWithinPerformanceTarget` passed (Tier 3).
- `Mist.Tests.Integration.MemoizationCorrectnessAndPerformanceTests.AllFeaturesV2_ParsesWithoutErrors_WithExpandedMemoization` passed (Tier 3).
- `Mist.Tests.Integration.SamplesCompileAndMatchBaselineTest.CSharpReferences_RunsFromACleanTree` passed (Tier 5).
- `Mist.Tests.Integration.SamplesCompileAndMatchBaselineTest.EnumReadonlyRestriction_CompilesAndProducesExpectedOutput` passed (Tier 5).
- `Mist.Tests.Integration.SamplesCompileAndMatchBaselineTest.Testing_RunsUnderTheTestCommand` passed (Tier 5).
- `Mist.Tests.Parsing.NullablePrefixParsingTests.PointMistSample_ParsesWithNonEmptyNamespaceBody` passed (unclassified).
- `Mist.Tests.ProgramAnalysis.ConstructedDefaultRefusalTests.SampleShapeOverAConstructedBase_IsAdmitted(shape: "class-base-reached-through-constructors")` passed (Tier 2).
- `Mist.Tests.ProgramAnalysis.ConstructedDefaultRefusalTests.SampleShapeOverAConstructedBase_IsAdmitted(shape: "fieldless-base-closed-by-a-parameter")` passed (Tier 2).
- `Mist.Tests.ProgramAnalysis.ConstructedDefaultRefusalTests.SampleShapeOverAConstructedBase_IsAdmitted(shape: "fieldless-base-closed-by-a-value")` passed (Tier 2).
- `Mist.Tests.ProgramAnalysis.ConstructedDefaultRefusalTests.SampleShapeOverAConstructedBase_IsAdmitted(shape: "struct-base-reached-through-constructors")` passed (Tier 2).
- `Mist.Tests.ProgramAnalysis.Facts.BagBookkeepingTests.AConstantFactAddedOnBothPathsIsHeldAndStaysCommonWhenThePathsJoin` passed (Tier 1).
- `Mist.Tests.ProgramAnalysis.Facts.BagBookkeepingTests.FactsAboutOneValueGivenTogetherMeetRatherThanReplaceEachOther` passed (Tier 1).

### `Mist.Tests.Integration.SamplesCompileAndMatchBaselineTest.AllFeaturesV2_CompilesRunsAndMatchesBaseline` (Tier 6)

```text
AllFeaturesV2 failed to compile/run (exit code 1).
Stderr:
samples/NewtypeClones/Program.mist(97,5): error MIST0186: 'Tiger' does not fill slot 'owned Tiger Clone()' of 'IClonable': its 'Clone' does not return owned, and a call through the slot hands its caller a value nothing else holds.
samples/NewtypeClones/Program.mist(126,5): error MIST0186: 'Lion' does not fill slot 'owned Lion Clone()' of 'IClonable': its 'Clone' does not return owned, and a call through the slot hands its caller a value nothing else holds.
samples/NewtypeClones/Program.mist(197,5): error MIST0186: 'Cell' does not fill slot 'owned Cell<T> Clone()' of 'IClonable': its 'Clone' does not return owned, and a call through the slot hands its caller a value nothing else holds.
samples/NewtypeClones/Program.mist(266,5): error MIST0186: 'Lynx' does not fill slot 'owned Lynx Clone()' of 'IClonable': its 'Clone' does not return owned, and a call through the slot hands its caller a value nothing else holds.
samples/NewtypeClones/Program.mist(311,5): error MIST0186: 'Node' does not fill slot 'owned Node<T> Clone()' of 'IClonable': its 'Clone' does not return owned, and a call through the slot hands its caller a value nothing else holds.
samples/NewtypeClones/Program.mist(336,5): error MIST0186: 'Link' does not fill slot 'owned Link Clone()' of 'IClonable': its 'Clone' does not return owned, and a call through the slot hands its caller a value nothing else holds.
samples/OpenUnions/Program.mist(197,5): error MIST0186: 'Held' does not fill slot 'owned Held<K> Clone()' of 'IClonable': its 'Clone' does not return owned, and a call through the slot hands its caller a value nothing else holds.
samples/DropSemantics/Program.mist(47,16): error MIST0263: 'Drop' returns owned but this value is not: field 'Value' is storage other references reach. An owned return is a construction, a clone, a call returning owned, a move from an owned binding, or a value of a type that cannot change.
samples/DropSemantics/Program.mist(40,22): error MIST0486: Cannot store owned value 'value' in non-owning field 'Value': the field would retain an alias outside the value's ownership and lifetime guarantees.
samples/SubstructuralFieldDiscipline/Program.mist(125,16): error MIST0263: 'Drop' returns owned but this value is not: field 'Value' is storage other references reach. An owned return is a construction, a clone, a call returning owned, a move from an owned binding, or a value of a type that cannot change.
samples/SubstructuralFieldDiscipline/Program.mist(121,52): error MIST0486: Cannot store owned value 'value' in non-owning field 'Value': the field would retain an alias outside the value's ownership and lifetime guarantees.
samples/SubstructuralFieldDiscipline/Program.mist(134,52): error MIST0486: Cannot store owned value 'value' in non-owning field 'Value': the field would retain an alias outside the value's ownership and lifetime guarantees.
samples/SubstructuralFieldDiscipline/Program.mist(206,20): error MIST0263: 'Resolve' returns owned but this value is not: 'Drop' does not return owned. An owned return is a construction, a clone, a call returning owned, a move from an owned binding, or a value of a type that cannot change.
samples/SubstructuralFieldDiscipline/Program.mist(203,40): error MIST0264: Cannot move this value into owned binding 'pending': it is neither fresh, moved from an owned binding, nor of a type that cannot change. An owned destination takes only what nothing else holds: a construction, a clone, a call returning owned, a move from an owned binding, or a value of a type that cannot change.
samples/SubstructuralFieldDiscipline/Program.mist(199,76): error MIST0486: Cannot store owned value 'task' in non-owning field 'Pending': the field would retain an alias outside the value's ownership and lifetime guarantees.
samples/SubstructuralFieldDiscipline/Program.mist(299,57): error MIST0264: Cannot move this value into owned parameter 'task': it is neither fresh, moved from an owned binding, nor of a type that cannot change. An owned destination takes only what nothing else holds: a construction, a clone, a call returning owned, a move from an owned binding, or a value of a type that cannot change.
samples/Ownership/ExchangeDemos.mist(95,29): error MIST0264: Cannot move this value into owned binding 'old': it is neither fresh, moved from an owned binding, nor of a type that cannot change. An owned destination takes only what nothing else holds: a construction, a clone, a call returning owned, a move from an owned binding, or a value of a type that cannot change.
samples/Ownership/ExchangeDemos.mist(101,30): error MIST0264: Cannot move this value into owned binding 'old': it is neither fresh, moved from an owned binding, nor of a type that cannot change. An owned destination takes only what nothing else holds: a construction, a clone, a call returning owned, a move from an owned binding, or a value of a type that cannot change.
samples/Ownership/ExchangeDemos.mist(151,29): error MIST0264: Cannot move this value into owned binding 'rest': it is neither fresh, moved from an owned binding, nor of a type that cannot change. An owned destination takes only what nothing else holds: a construction, a clone, a call returning owned, a move from an owned binding, or a value of a type that cannot change.
samples/Ownership/ExchangeDemos.mist(157,28): error MIST0264: Cannot move this value into owned binding 'top': it is neither fresh, moved from an owned binding, nor of a type that cannot change. An owned destination takes only what nothing else holds: a construction, a clone, a call returning owned, a move from an owned binding, or a value of a type that cannot change.
samples/Ownership/ExchangeDemos.mist(198,16): error MIST0263: 'Rotate' returns owned but this value is not: it is neither fresh, moved from an owned binding, nor of a type that cannot change. An owned return is a construction, a clone, a call returning owned, a move from an owned binding, or a value of a type that cannot change.
samples/ResourceTransfer/Program.mist(68,16): error MIST0486: Cannot store owned value 'kept' in non-owning field 'Kept': the field would retain an alias outside the value's ownership and lifetime guarantees.
samples/Ownership/ExchangeDemos.mist(235,29): error MIST0238: The 'owned' specifier cannot be applied to 'log' of linear type 'Logger': a substructural type carries its own discipline.
samples/Ownership/ExchangeDemos.mist(236,36): error MIST0238: The 'owned' specifier cannot be applied to 'rotated' of linear type 'Page': a substructural type carries its own discipline.
```

### `Mist.Tests.Integration.SpecProofCodeMatchesSampleTest.EveryExpectedOutputBlock_AppearsAsASlice_OfTheBaseline` (Tier 2)

```text
A spec claims output its sample does not produce. The SAMPLE is authoritative -- update the spec to match the baseline, per .kiro/steering/sample-proof-code.md:
ownership-v2 block 0 expected output is not a slice of AllFeaturesV2.out
purity block 0 expected output is not a slice of AllFeaturesV2.out
substructural-field-discipline block 0 expected output is not a slice of AllFeaturesV2.out
```

### `Mist.Tests.Integration.SpecProofCodeMatchesSampleTest.EveryProofCodeBlock_AppearsVerbatim_InItsDesignatedSample` (Tier 2)

```text
Proof code has drifted from its sample. The SAMPLE is authoritative -- update the spec to match it, per .kiro/steering/sample-proof-code.md:
drop-semantics block 0 is not verbatim in samples/DropSemantics/Program.mist
ownership-v2 block 0 is not verbatim in samples/Ownership/Program.mist
purity block 0 is not verbatim in samples/Purity/Program.mist
substructural-field-discipline block 0 is not verbatim in samples/SubstructuralFieldDiscipline/Program.mist
```
