# Ownership v3 test migration

MIST-2225 starts at `8ca26dadd`. The tests invoke the new check directly using hand-built models, signatures, or use rows. The production registration and sample baseline still come from the switch branch.

## Cases by test class

Counts are xUnit cases, including theory rows. **Check** counts the migrated cases and their replacement rows that exercise ownership v3. **Neutral** counts cases redirected to the rule responsible for their invariant. **Removed** counts original cases retired with their legacy premise or duplicate coverage of the same decision. Cases that already used an independent rule and were left alone are outside these counts. The four recipient fixture classes and the argument grant class count cases in their new homes.

| Test class | Check | Neutral | Removed | Scope and requirements |
| --- | ---: | ---: | ---: | --- |
| `OwnedReturnProvenanceTests` | 5 | 0 | 3 | Fresh values and explicit returns still transfer, and leases report MIST0508 at the return operand (1.3, 1.8, 21.3). Static owned storage and the two explicitly owned scalar literals lose their premises (1.4, 1.10, 15.1). |
| `PurityRefusalTests` | 1 | 0 | 0 | Returning a borrowed `this` as owned is refused at the operand (21.3, 21.6). |
| `PurityRoundFourTests` | 0 | 0 | 2 | Retired the admissions for moving a field out of a live owner (9.1, 15.1). |
| `PurityRoundThreeTests` | 10 | 0 | 4 | The constructor, method argument, and store cases now distinguish a fresh or owned value from a lease (1.3, 21.3, 21.9). Removed the shared owned-field initializers, default entry, and shared owned return (1.6, 1.8, 1.10, 15.1). |
| `PurityRoundFiveTests` | 9 | 0 | 2 | Retains clone provenance, the capture boundary of a constructor, the ownership alias boundary, and field and tuple transfers (2.1, 6, 9.4, 21.3, 21.6). Removed the two field-move admissions (9.1, 15.1). |
| `CallBoundaryOwnershipTests` | 22 | 0 | 0 | Receives the move and lend cases from `OwnershipRefusalTests`. Fourteen non-loop cases require a single later-use error. The field-write case ends at the write. The return after it was a second operation already covered by the return cases. The loop case requires both the back-edge and return errors. A released grant or replacement leaves it usable (21.1–7). |
| `SameCallOwnershipTests` | 17 | 0 | 6 | Tests argument and receiver grants through the new check (21.4, 21.7, 21.8). Removed partial field moves and cases that rely on passing an owned type to an untiered parameter (1.7, 9.1, 15.1). |
| `InferredLoanTests` | 16 | 0 | 4 | Kept source provenance, release points and incompatible demands (13, 21.9). The first readonly-ref failure reports once. A different refusal on the same call remains visible, including after an inference retry. Replaced ordinary owned inference and removed shared-owned inputs and the field extraction premise (1.4, 1.7, 9.1, 13.3, 15.1). |
| `InstalledConversionTests` | 18 | 0 | 0 | Conversions preserve the installed place, which is protected until it leaves the scope (20.1, 20.8). MIST0479 identifies the drop inside the installation. |
| `InstalledIdentityTests` | 38 | 0 | 36 | Keeps ownership versus lease installations, context and pattern aliases, nesting, and repeated scope checks (20.1, 20.8). Installed loans and pattern aliases of the installed place report MIST0479 for a consuming call. Retires branch, loop and alias variants that require reassigning the active owning location, and bare-ref alias shapes on owned storage (9.4, 20.1). |
| `InstalledSelectionTests` | 18 | 0 | 0 | Selection and fresh-alternative cases check each possible grant or transfer (13, 20.1, 21.2). An installed drop is MIST0479 through either selection shape. |
| `LendSourceDecisionTests` | 16 | 0 | 13 | Fourteen Tier 2 rows build locals, parameters, their fields and receiver fields, then check the holder carried on the lend and its verdict (21.3, 21.9). Construction and owned call results retain two Tier 1 decisions. Legacy shared receivers, untiered returns, captures used to declassify a source, and owned statics or arrays lose their premises (1.6–1.10, 2.5, 5.5, 15.1). |
| `LendSourceRefusalTests` | 10 | 0 | 20 | Lease-tier crossings, constructor-chain positions, temporary arguments, and lease locals go through the check (9.4, 21.3). Removed shapes requiring owned array elements, owned statics, ordinary parents with owned fields, untiered results, or captured owned locals (1.6–1.11, 2.5, 5.5, 15.1). Ordinary readonly refs are covered by the neutral frame rule. |
| `LentEscapeDecisionTests` | 0 | 8 | 21 | Constructor-chain argument positions use `CallArguments`. The capture rules receive scope names directly. Three rows for `Captures.Of` were retired because only the v2 ownership walk calls it. `UsesTableNestedRowsTests` already covers lambda and local-function signatures that do and do not produce capture refusals. Replaced the old unqualified-parameter retention table and destination-lifetime classifier with actual argument and owning-slot judgments in `LentEscapeRefusalTests` and `Ownership/UsesTableStoreRowsTests` (1.7, 2.1, 9.4, 21.4). |
| `LentEscapeRefusalTests` | 17 | 1 | 36 | Keeps lease moves at destinations, alias capture, relending and copyable field data. Lease moves and alias captures require one diagnostic over the complete result. The unwritten alias reports MIST0569 at its first impossible move. Ordinary ref reads use `EscapeAnalyzer`. Removed ordinary-ownership and shared-owner shapes, array/property owned storage, and bare-ref intermediaries on owned locations (1.4–1.12, 2.5, 5.5, 9.4, 15.1). |
| `LoanConsumptionTests` | 19 | 0 | 5 | Holds the inability of direct, transitive, and pattern leases to consume. Removed the old installed-value consumption branch and the admission for replacing a slot held by an active loan (9.4, 20.1, 21.2). |
| `MixedSelectionTests` | 20 | 1 | 4 | Includes alternative sources and cleanup ownership for the branch taken. Installed drops through switch and coalesce report MIST0479. `SelectedPlaces` checks empty-place resolution. Removed array alternatives that could not hold the owned value and multiple variants of the removed shared-owned interpretation (5.5, 13.3, 20.1). |
| `WithInstalledValueTests` | 17 | 0 | 2 | Preserves owning context protections, admitted reads and grants, and the post-pop move report. Direct, nested and pattern-alias drops report MIST0479. Removed instantiations that required reassigning an active holder (20.1, 20.8). |
| `LocalTiersPlanTests` | 7 | 1 | 3 | The three rows modeling ownership through `Result` were replaced by three rows over a supported owned union, under 14 G2. Checked tiers and installed ownership determine who ends the value (13, 20.1). The ordinary readonly alias remains under the neutral lifetime plan. |
| `AnalysisContextGraphTests` | 1 | 0 | 0 | The new check consumes the entered compile's graph and supplies the binding's tier. |
| `BareRefDecisionTests` | 15 | 0 | 11 | Asks the call row about the actual parameter tier and owned or copyable storage. Removed obsolete ordinary owned, shared-owned, and bare-ref tier-demotion cases (1.4, 1.6, 1.12, 9.4, 13, 15.1). |
| `BareRefRefusalTests` | 16 | 0 | 2 | Checks the argument site, chain arguments, and no second diagnostic for a subsequent valid lend. The implicit reading receiver case reports MIST0623 and names its field and lease. Removed shared-parent owned extraction and the obsolete inference that bare ref makes an owned local shared (1.6, 9.4, 13.1, 15.1). |
| `CloneRefusalSiteTests` | 0 | 3 | 0 | Unavailable explicit clone lookup and reason text belong to the operator analyzer (6). |
| `CompoundAssignmentAnalysisTests` | 3 | 0 | 1 | Preserves the move write-site and ordinary operator result, with the read and write split checked at v3 use rows. Removed an owned ordinary operator destination (1.4, 1.11, 21.4). |
| `OwnedDestinationDecisionTests` | 11 | 0 | 26 | Checks chain arguments, transparent conversion, owning field stores across promise scopes, and assignment into two existing owning bindings. The assignment must judge the second operand as a move into the second binding (21.3, 21.4, 21.7). Removed property slots, owned fields on ordinary holders, static or unbound/default legacy origins, and promises that suppressed ownership checks (1.5, 1.6, 1.10, 1.11, 15.1, 21.5). |
| `OwnedValueStoreTests` | 75 | 0 | 47 | Tests local, receiver, field, selected, and ordinary-ref storage plus post-move and no-cascade behavior. All five ordinary ref alias rows require MIST0486 naming the destination field and preserve the source for a subsequent move (2.1, 2.2, 2.4). Removed owned properties, owned fields through shared owners, and bare mutable aliases of owned storage or owned values reached through such aliases (1.6, 1.11, 9.4, 15.1). |
| `OwnedSharedDestinationReportsTests` | 6 | 0 | 0 | Tier 2 checks for MIST0621 at the source of a refused pass, local binding, return or Add argument. The enclosing body permits a subsequent owning move (2.1, 2.2, 2.4). |
| `OwnedStructCopyReportsTests` | 2 | 0 | 0 | Tier 2 checks for MIST0506 at an inserted struct copy with an unavailable clone and a refused owned field, and admission with a declared clone (6.5, 6.6). |
| `OwnershipDecisionTests` | 33 | 0 | 28 | Checks moves, scoped grants, same-call interference, receiver calls, relevant and linear tasks, and error suppression. Replaces source-text admission combinations with a hand-built body per ownership decision (5.4, 13, 21). Removed ordinary binding ownership, partial field moves, and untiered owned inputs (1.4, 1.7, 9.1, 15.1). Independent shape coverage for ref structs, stack allocation and readonly construction remains in `RefStructPositionSiteTests`, `FrameScopeDecisionTests` and `ReadonlyContextGapTests`. |
| `OwnershipRefusalTests` | 83 | 60 | 45 | The remainder of the existing cases has independent discipline and lifetime assertions. The ordinary copy, array, readonly, frame and declaration cases use neutral rules. Move, field, call-boundary, and receiver/capture cases also live in the four recipient classes in this table. Removed ordinary written ownership, partial moves, shared extraction, unqualified owned parameters, and array handoffs (1.4, 1.6–1.8, 5.5, 9.1, 13, 15.1). For a conflicting grant, the check reports the use (21.2–21.4). For an attempted partial move, it reports the move itself (9.1). |
| `DisciplinedValueLifetimeTests` | 0 | 4 | 0 | The independent lifetime plan still checks that the source owes no release after the transfer. Its shared fixture uses a borrowed receiver parameter to keep constructor failure outside the operation under test (21.3, 21.4). |
| `RefAliasDecisionTests` | 6 | 2 | 7 | Checks the slot at its alias or ref-return row. Ordinary refs have no ownership refusal. Removed ordinary explicit ownership and return-chain proofs that assumed the callee body could legalize aliasing of owned storage (1.4, 9.4, 21.5). |
| `RefAliasRefusalTests` | 6 | 2 | 1 | Keeps refused alias creation and ref returns, and the neutral ref pass. Extends coverage to both implicit and explicit receivers. Retires aliasing a location reached only through a ref already illegal at the callee (9.4). |
| `ResultFlowTests` | 0 | 0 | 6 | The independent refinement, carrier and propagation cases remain. Removed the direct move/lease cases that require applying generic discipline to `Result` (14 G2). |
| `StructCopyFlowTests` | 7 | 2 | 4 | Holds the difference between actual ownership transfer and a borrowed or cloned value. Unavailable clone diagnostics use the operator rule. Ordinary copy ownership and shared-field clone placements lose their premises (1.4, 6, 7.1, 15.1). |
| `OwnedProvenanceTests` | 4 | 0 | 4 | Four owned newtype conversion cases replace the four legacy ordinary or ownership-modified conversion body cases (1.4, 1.11, 6.5, 15.1, 21.11). The direct binder marker tests remain in their existing tier. |
| `ThisLendInferenceTests` | 4 | 0 | 2 | Explicit lease levels and an ordinary struct with no receiver level. An explicit readonly-ref input replaces the plain owned input case. Removed the callee field summary (1.7, 21.5, 21.6, 21.10). |
| `ThisTierDecisionTests` | 5 | 5 | 0 | `BodyTiers.Written` supplies declared holder decisions. `WrittenTiers` supplies the display of the syntax, with empty text for no written level. |
| `ThisTierInferenceTests` | 21 | 0 | 2 | The signature pass proves the required level for ordinary versus owned receivers, recursive calls, writes, and loans (21.6). Compound reads and writes go directly to their use rows at Tier 1. Static fields leave the receiver at its floor. Removed the two cases whose contract was a cross-member field summary (21.5, 21.10). |
| `LocalOwnershipDecisionTests` | 8 | 0 | 1 | Uses recorded grants and refusals to test the local holder decision directly at Tier 1. The old shared candidate and boolean precedence assumptions are replaced by the four-tier downgrade with no shared tier (13.1–13.3, 21.9). |
| `DisciplinedLendDecisionTests` | 0 | 0 | 3 | Fourteen cases move to `ArgumentGrantDecisionTests` after consolidating the undeclared-name default. Relevant and ordinary bindings and an untiered owned parameter lose their old grant premises (1.4, 1.7, 3, 15.1). |
| `ArgumentGrantDecisionTests` | 14 | 0 | 0 | One Tier 1 fact calls `BodyTiers.Of` on an undeclared local in an empty body and expects `Owner`. Thirteen Tier 2 cases check whether the holder allows the use emitted for the argument. Frozen locals cannot grant a borrow through conversions or selection, borrowed locals can, and parameters grant only the rights their written tier allows (21.3, 21.4). |
| `OwnershipMoveAndLoanTests` | 24 | 0 | 0 | Moves and conflicting loans formerly run through `OwnershipRefusalTests`. A loop back-edge use reports MIST0227 at the use, like the other moved-place refusals (21.1–21.2). |
| `FieldLoanOwnershipTests` | 17 | 0 | 0 | Retains the checks on a held field, a sibling, and the whole owner. Uses a true owning field of an owned type, uses an explicit Clone call, and exercises the no-partial-move rule at the operand (1.5, 6, 9.1, 21.1–21.4). |
| `ReceiverAndCaptureOwnershipTests` | 20 | 0 | 0 | Preserves receiver mismatch, body level, constructor grants, and owned and leased capture tests from `OwnershipRefusalTests` (2.5, 21.3, 21.5, 21.6). A field write through a reading lease reports MIST0570. A lend of `this` above its written tier reports MIST0232 at the operand. |

## Check findings

1. **Ordinary fields reached through a ref alias report MIST0486.** The report-mappings merge supplies the bound destination field at the refusal. `OwnedValueStoreTests.ARefAliasOfOrdinaryStorageRefusesAnOwnedValueWithoutConsumingIt` checks one error at offset 37 and a later admitted move at offset 73 in each row. Four rows cover direct and chained qualified aliases with simple and coalescing stores. The fifth aliases the unqualified `Value` field on `this`.
2. **An assignment that deconstructs into an instance field misses the write when inferring the receiver level.** Requirement 21.6 and owned-fields Requirement 17 require `borrowed` for `(N, spare) = (1, 2)` on an owned instance, including the `this.N` spelling. `ThisTierInferenceTests.WritingAFieldNeedsBorrowedOnlyWhenTheReceiverTypeIsOwned` expects `Borrowed` for both rows. The signature pass returns `ReadonlyRef` for each. The original judgment returned `Borrowed`.
3. **A tuple assignment misses the existing owning destinations.** For `(first, second) = (new Engine(), ext)`, with `first` and `second` already owning and `ext` frozen, Requirements 21.3, 21.4 and 21.7 require the store to judge each target and to refuse the move of `ext` into `second`. `OwnedDestinationDecisionTests.EachOwningTargetOfATupleAssignmentIsJudgedAgainstItsOwnElement` expects one refusal at the assignment step, at the `ext` operand, and a replacement use for each local. The check refuses `ext` at the tuple-literal step and produces one replacement use for the tuple target expression. The original judgment reported MIST0264 naming `second`.

## Acceptance searches

```sh
git grep -n -w -E 'OwnershipFlow|OwnershipAnalyzer|TierAnalyzer|OwnedDestinations|LocalOwnership|ThisTiers|RefAliases|WithScopes|InferenceUses' -- Test
git grep -n -F 'Mist.ProgramAnalysis.Rules.Place' -- Test
```

Both commands produced zero bytes of output and exited 1. The tests use `Mist.ProgramAnalysis.Ownership.Place` for the new check's place identities.

## Sample trial

The CLI trial exited 1 at the compilation gate with empty stdout. The baseline diff therefore exited 1. The checked migration checkpoints reproduced the starting tip's nine diagnostics exactly after removing absolute worktree prefixes.

| Diagnostic | Sample sites | Ownership v3 requirements |
| --- | --- | --- |
| MIST0263 | `DropSemantics/Program.mist:47:16`, `SubstructuralFieldDiscipline/Program.mist:124:16` and `206:20` | Implicit owning fields and moves within `Drop()` (1.5, 1.8, 9.2). The task-result site uses 5.4 and 9.5. |
| MIST0486 | `DropSemantics/Program.mist:40:22`, `SubstructuralFieldDiscipline/Program.mist:120:52`, `133:52` and `199:76`, `ResourceTransfer/Program.mist:68:16` | Fields of owned types already own their contents (1.5). |
| MIST0264 | `SubstructuralFieldDiscipline/Program.mist:297:57` | A fresh task can be passed owned (1.3, 5.4). |

## Verification

The focused checkpoints ran at their test tiers with `dotnet test Test/Mist.Tests/Mist.Tests.csproj --no-build --filter …`. Each checkpoint's build and sample trial used the solution and CLI entry points. Commands ran through `/usr/sbin/taskpolicy -a`.

| Checkpoint | Focused cases | Result |
| --- | --- | --- |
| `1a92a3bd3` | Owned-return provenance | 5 passed |
| `6f098cdbe` | Purity refusals | 53 passed |
| `ec07eecb5` | Owned returns, purity refusals and round four | 114 passed |
| `5feca09db` | Purity round three | 39 passed |
| `4437b08fb` | Purity round five | 62 passed |
| `49d449c8e` | Disciplined moves, compound assignment and ownership refusals | 291 passed |
| `cf1306bd7` | Call boundary, same-call and ownership refusals | 270 passed |
| `e3cd7c7ab` | Loans, lending, installation and lifetime plans | 244 passed |
| `d7bd9f490` | Stores, destinations, ref, copy and provenance | 498 passed, four report failures listed above |
| `918325698` | Receiver and local tier decisions and inference | 65 passed, two tuple-assignment failures listed above |
| `e51075637` | Retired fixture readers, ordinary field aliases and capture decisions | 336 passed, four report failures listed above |
| `a02633ebd` | Per-target tuple and ref alias stores (Tier 2) | 80 passed, five ref alias report failures and one tuple assignment failure |
| `5a9298434` | Declared-holder argument grants (Tier 1) | 15 passed |

The two intermediate revisions `b5fb40948` and `3dfd6d854` supplied the focused results for `d7bd9f490` and `918325698`. The amendments removed unused imports and a redundant cast. The complete ledger covers the amended code.

The four accepted starting-tip exceptions are the Tier 6 `AllFeaturesV2_CompilesRunsAndMatchesBaseline` failure, `CultureInvariantEmissionTests.AProgramRunUnderTheTurkishCulture_PrintsTheInvariantText`, and the `optional-engine` and `optional-int` rows of `OwnedJudgmentAgreementTests.AdmitsFieldTypesWithoutCloneDerivation`. The culture test hits MIST0554 at the written owned `List<string>` local. The two optional field tests throw when their fixture passes a null clone derivation to the union judgment. The original-tip confirmation for the last three is in `TestResults/ledger/20261204-114039`.

The migration before review recorded 18,181 passes and 10 accounted-for failures from 18,191 cases on the test code in `e51075637`. That run's ledger is `TestResults/ledger/20261204-124310/` in the earlier Implement worktree.

The full project reran on `5a9298434` with `LEDGER_NO_BUILD=1 /usr/sbin/taskpolicy -a tools/test-ledger/run.sh Test/Mist.Tests/Mist.Tests.csproj` after a zero-warning solution build. It recorded **18,192 total, 18,180 passed, 12 failed, and zero skipped**. The twelve failures are the four accepted starting-tip cases and the eight cases under Check findings. The ledger wrapper exited 1 after 110 seconds. Its summary, failure details, and TRX are in `TestResults/ledger/20261204-125728/`. Format verification exited 0.
