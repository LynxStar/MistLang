# Preparing the staged emitter for landing

`spike/staged-land` combines the five-step working line at `52040a34a` with all thirteen MIST-4551 commits through `4ca766a6b`. The merge is `e4d0dd480`, the recursion fix is `9bdfe2d87` and the source probes are in `184c8e52d`. Publication is confined to this branch. The decision to land remains with the owner.

**All 37 new programs that ran on main give the same output here.** Of main’s 49 name-limit errors, 27 become a named stop and 22 programs run. Both compilers refuse the anonymous argument in binding. The [owner review](#before-landing) also covers differences already present on the working line.

## Merge resolution

The merge base was `4cccd11ff`. The twelve conflicts fell into three groups. Source paths below start at `Source/Mist/Backends/CSharpTranspiler/` and test paths at `Test/Mist.Tests/Backend/`.

| Conflicts | Paths | Resolution |
| --- | --- | --- |
| Six modify/delete in source | `Emitter/CSharpEmitterV2.cs`, `Lowering/SpecializationCycles.cs`, `Lowering/SpecializationGrowth.cs`, `Lowering/SpecializationUse.cs`, `Lowering/UnionSpecialization.cs`, `Lowering/UnionSpecialization.TupleNames.cs` | Kept each deletion. |
| Three location conflicts | `Lowering/CopyNameLength.cs`, `Lowering/UnionSpecialization.NameLimit.cs`, `Lowering/UnionSpecialization.Walk.cs` | Git suggested relocating each file into the parent folder. Removed all three there as well. |
| Three modify/delete in tests | `SpecializationGrowthDecisionTests.cs`, `UnionSpecializationBlockGetterTests.cs`, `UnionSpecializationGrowthTests.cs` | Kept each deletion. |

Git also added `CopyNameLengthTests.cs`, `SpecializationCyclesTests.cs` and `UnionSpecializationGrowthTests.Replay.cs` cleanly. Removed all three because their subjects went away with the old backend. Neither retired directory has tracked files. A search of Source and Test found no old entry point or namespace references.

The only first-parent changes in the merge are main’s four MIST0027 edits. I compared the added and removed lines with main’s delta from the merge base in the descriptor, `TextFreezeTable.cs`, `book/src/reference/diagnostics.md` and `specs/diagnostics/crosswalk.md`. All four match. “Specialized name too long” is the text main already issued. This task makes no further wording changes.

## Three recursive calls

Each of these new inputs prints `1` on main. Before the fix the working CLI refused `LandPlainCall` and `LandRefineWrap` with MIST0736 for Grow. On `LandRefineLoop` it aborted with a stack overflow in `TypeSubstitution.Apply` via `MemberWaits.Follow`. All three now exit 0 and print `1`.

* Stage 3 asks [RecursiveCalls](../../../../Source/Mist/Backends/CSharpTranspiler/Staged/Facts/RecursiveCalls.cs) whether a direct static self-call can reuse its body. A refinement over the same type adds no new storage. For a repeated unary wrapper the decision requires a single ordinary type parameter, fixed primitive inputs and result, and a restricted scalar body. It can read parameters, branch, compute with built-ins and recurse. A literal in a fixed alternative of an unread union local cannot reveal the growing argument. Taking the type as a value prevents sharing.
* The emitter supplies the same decision to the wait graph. Otherwise the graph follows the original substitutions even when the call already targets an existing copy. The optional projection changes which emitted body the edge reaches. The wait rules, argument transfer, analysis gate and diagnostics are unchanged. Without the projection the graph uses its original targets.
* The general growth guard remains in [ClosingPath](../../../../Source/Mist/Backends/CSharpTranspiler/Staged/Declarations/ClosingPath.cs). This small sharing rule cannot compile arbitrary polymorphic recursion. In particular the unconditionally recursive void `GrowingUse` still stops.
* No new field has a writer outside its constructor. `MemberWaits.sharesBody` is readonly and set only by that constructor. A tracked-source search under `Source/Mist` found zero thread-static, thread-local or async-local fields. The one `AsyncLocal` string in `TreeBuilder.Contexts` names a type in emitted user code. The [Storm parser exemption](caches.md) concerns generated output. The pinned submodule is unchanged.

## MIST-4551 probes

Each link opens a standalone source under [programs](../programs/). Use `mist run <project> --quiet` in the containing project, one directory above `λ` for the two byte probes. Values in order are complete stdout lines with exit 0 and empty stderr. Diagnostic cells mean exit 1 and empty stdout. For MIST0736 the second item names the unbounded specialization. Each project in a grouped row gave the indicated result.

The files on main use hand-built models. These probes use the smallest source equivalents I could exercise, reducing permutation widths while keeping distinct choices, guards and dead ends. The 20-step, 300-closing and four-level repeated tuple cases retain their sizes. The two alternative-use orders also cover the cycle test with several uses of the same edge. The nested field case covers a growing type’s own nested argument. The ASCII rows also cover the namespace test in `UnionSpecializationGrowthTests`.

The lexer accepts ASCII identifiers. For a multibyte name the byte probes infer `N.λ` from the folder. A one-byte intermediate control measured 1,023 UTF-8 bytes in the fully qualified name on main. The two retained versions fall one byte either side. Anonymous arguments stop at MIST0690 before either backend can measure them.

### CopyNameLengthTests

| Project | Shape | Main | Merged |
| --- | --- | --- | --- |
| [`LandNames`](../programs/LandNames/Program.mist) | Parameter, twice wrapped parameter, enclosing type, nested type of the box, tuple, function, union and named tuple, in order | `7`, `7`, `7`, `7`, `7`, `7`, `7`, `7` | `7`, `7`, `7`, `7`, `7`, `7`, `7`, `7` |
| [`LandPackNames`](../programs/LandPackNames/Program.mist) | Pack and spread after a fixed element | `7`, `7` | `7`, `7` |
| [`LandMerge`](../programs/LandMerge/Program.mist) | Two alternatives coincide after substitution | `7` | `7` |
| [`LandRefined`](../programs/LandRefined/Program.mist) | Refinement over the incoming parameter | `7` | `7` |
| [`LandOwned`](../programs/LandOwned/Program.mist) | Ownership-qualified type argument in a discipline slot | `7` | `7` |
| [`LandAnonymous`](../programs/LandAnonymous/Program.mist) | Anonymous argument through inference, rejected in binding | `MIST0690` | `MIST0690` |
| [`LandRepeated`](../programs/LandRepeated/Program.mist) | Four levels of eight repeated tuple elements | `MIST0027` | `7` |
| [`LandLong`](../programs/LandLong/Program.mist) | Nested argument crossing staged storage’s 160-byte threshold | `7` | `7` |
| [`LandAsciiFits`](../programs/LandAsciiFits/Program.mist) | ASCII name with namespace at 1,023 bytes | `7` | `7` |
| [`LandAsciiOver`](../programs/LandAsciiOver/Program.mist) | Same name with one more byte | `MIST0027` | `7` |
| [`LandBytesFits`](../programs/LandBytesFits/λ/Program.mist) | Inferred namespace `N.λ`, 1,022 bytes with namespace | `7` | `7` |
| [`LandBytesOver`](../programs/LandBytesOver/λ/Program.mist) | Two more ASCII bytes in the declaration, 1,024 bytes with namespace | `MIST0027` | `7` |

### SpecializationCyclesTests and SpecializationGrowthDecisionTests

| Project | Shape | Main | Merged |
| --- | --- | --- | --- |
| [`LandReorder`](../programs/LandReorder/Program.mist) | Two arguments swap with no growth | `1` | `1` |
| [`LandThree`](../programs/LandThree/Program.mist) | Wrap, forward, return to start | `MIST0027` | `MIST0736` `A` |
| [`LandTwoLoops`](../programs/LandTwoLoops/Program.mist) | Direct loop and independent mutual loop | `MIST0027` | `MIST0736` `Next` |
| [`LandRefineLoop`](../programs/LandRefineLoop/Program.mist) | Reapply the refinement to the parameter itself | `1` | `1` |
| [`LandRefineWrap`](../programs/LandRefineWrap/Program.mist) | Reapply a refinement over a wrapper around the parameter | `1` | `1` |
| [`LandEnclosing`](../programs/LandEnclosing/Program.mist) | Grow through the enclosing type of a nested argument | `MIST0027` | `MIST0736` `Grow` |
| [`LandTuple`](../programs/LandTuple/Program.mist), [`LandNamedTuple`](../programs/LandNamedTuple/Program.mist) | Grow through an unnamed or named tuple | `MIST0027` | `MIST0736` `Grow` |
| [`LandInput`](../programs/LandInput/Program.mist), [`LandResult`](../programs/LandResult/Program.mist) | Grow through the input or result of a function type | `MIST0027` | `MIST0736` `Grow` |
| [`LandOffset`](../programs/LandOffset/Program.mist) | Prefix a spread, then wrap the shifted element at index one | `MIST0027` | `MIST0736` `First<>` |
| [`LandWidth`](../programs/LandWidth/Program.mist) | First change the width, then grow at that width | `MIST0027` | `MIST0736` `Grow` |

### UnionSpecializationBlockGetterTests

| Project | Shape | Main | Merged |
| --- | --- | --- | --- |
| [`LandGetter`](../programs/LandGetter/Program.mist) | Copied receiver and deeper sibling property read | `7` | `7` |
| [`LandMethods`](../programs/LandMethods/Program.mist) | Deeper sibling method call | `7` | `7` |
| [`LandSiblings`](../programs/LandSiblings/Program.mist) | Union getter, plain getter and method reading the union getter at the same closing | `True`, `7`, `True` | `True`, `7`, `True` |
| [`LandDeeper`](../programs/LandDeeper/Program.mist) | Getter reading itself at a deeper closing | `MIST0027` | `MIST0736` `Deeper` |

### UnionSpecializationGrowthTests

| Project | Shape | Main | Merged |
| --- | --- | --- | --- |
| [`LandUnionCall`](../programs/LandUnionCall/Program.mist) | Direct call over a wrapped union | `MIST0027` | `MIST0736` `Grow` |
| [`LandField`](../programs/LandField/Program.mist) | Field requires the same owner over a wrapper | `MIST0027` | `MIST0736` `Grow<>` |
| [`LandGuardClass`](../programs/LandGuardClass/Program.mist) | Struct condition stops on a class wrapper | `7` | `7` |
| [`LandGuardStruct`](../programs/LandGuardStruct/Program.mist) | Struct condition still holds on the next wrapper | `MIST0027` | `7` |
| [`LandForward`](../programs/LandForward/Program.mist) | Two shifts bring a non-struct to the guard | `7` | `7` |
| [`LandKept`](../programs/LandKept/Program.mist) | Long element names retained | `MIST0027` | `7` |
| [`LandShared`](../programs/LandShared/Program.mist) | Same tuple also requested without element names | `7`, `7` | `7`, `7` |
| [`LandNestedField`](../programs/LandNestedField/Program.mist) | Field over the owner’s own nested type | `MIST0027` | `MIST0736` `Grow<>` |
| [`LandNestedCalled`](../programs/LandNestedCalled/Program.mist) | Called copied method over that nested type | `MIST0027` | `7` |
| [`LandNestedIdle`](../programs/LandNestedIdle/Program.mist) | Same method left uncalled | `7` | `7` |
| [`LandNestedNone`](../programs/LandNestedNone/Program.mist) | No growing use of the nested type | `True` | `True` |
| [`LandNestedUnion`](../programs/LandNestedUnion/Program.mist) | Union over a nested copy mentioned only by an unused generic method | `True` | `True` |
| [`LandFixedPack`](../programs/LandFixedPack/Program.mist) | Grow through the same fixed pack element | `MIST0027` | `MIST0736` `Grow<>` |
| [`LandSpread`](../programs/LandSpread/Program.mist) | Grow through an open spread | `MIST0027` | `MIST0736` `Grow<,>` |
| [`LandResetSpread`](../programs/LandResetSpread/Program.mist), [`LandResetPack`](../programs/LandResetPack/Program.mist) | Reset the open pack or the contributing fixed element | `True` | `True` |
| [`LandClrPack`](../programs/LandClrPack/Program.mist) | Fixed width without a union, one deeper use | `7` | `7` |
| [`LandMutual`](../programs/LandMutual/Program.mist) | Two methods grow through different argument positions | `MIST0027` | `MIST0736` `First` |
| [`LandUnionStable`](../programs/LandUnionStable/Program.mist) | Union accumulation reaches a fixed point | `1` | `1` |
| [`LandReset`](../programs/LandReset/Program.mist) | Wrap a parameter that the next call resets | `1` | `1` |
| [`LandFour`](../programs/LandFour/Program.mist) | Four nested unions through distinct methods | `4` | `4` |
| [`LandIndependent`](../programs/LandIndependent/Program.mist) | Three by ten by ten independent closings | `300` | `300` |
| [`LandPlainCall`](../programs/LandPlainCall/Program.mist) | Ordinary recursion without a union, one runtime step | `1` | `1` |
| [`LandUnused`](../programs/LandUnused/Program.mist) | Uninstantiated growing cycle | `7` | `7` |

### UnionSpecializationGrowthTests.Replay

| Project | Shape | Main | Merged |
| --- | --- | --- | --- |
| [`LandRelation`](../programs/LandRelation/Program.mist) | Constraint between two arguments fails after two admitted steps | `7` | `7` |
| [`LandSameOuter`](../programs/LandSameOuter/Program.mist) | Same outer names, one stopping and one continuing, with a sibling | `MIST0027` | `7`, `7` |
| [`LandTwenty`](../programs/LandTwenty/Program.mist) | Twenty shifts admitted by a struct condition | `7` | `7` |
| [`LandBranches`](../programs/LandBranches/Program.mist), [`LandSwap`](../programs/LandSwap/Program.mist) | Independent growth choices or growth beside a swap | `MIST0027` | `MIST0736` `Grow<,>` |
| [`LandViaB`](../programs/LandViaB/Program.mist), [`LandViaBridge`](../programs/LandViaBridge/Program.mist), [`LandViaTheDeclarationBetween`](../programs/LandViaTheDeclarationBetween/Program.mist) | Growing through a shorter or longer declaration beside a reordering | `MIST0027` | `MIST0736` `Grow<,>` |
| [`LandRotateTwo`](../programs/LandRotateTwo/Program.mist), [`LandRotateThree`](../programs/LandRotateThree/Program.mist) | Guarded growth after rotation with two or three reorderings | `MIST0027` | `7` |
| [`LandRotateTwoDead`](../programs/LandRotateTwoDead/Program.mist), [`LandRotateThreeDead`](../programs/LandRotateThreeDead/Program.mist) | Same rotations with an additional dead end | `MIST0027` | `7` |
| [`LandRoundTwo`](../programs/LandRoundTwo/Program.mist), [`LandRoundThree`](../programs/LandRoundThree/Program.mist) | Two different growing steps separated by reorderings | `MIST0027` | `7` |
| [`LandAdmitFirst`](../programs/LandAdmitFirst/Program.mist), [`LandAdmitLast`](../programs/LandAdmitLast/Program.mist) | Only one receiver admits the recursive method, in either order | `MIST0027` | `MIST0736` `Grow` |
| [`LandCreateDirect`](../programs/LandCreateDirect/Program.mist), [`LandCreateSwap`](../programs/LandCreateSwap/Program.mist) | A method argument creates the receiver for the next call, with and without reordering | `MIST0027` | `MIST0736` `Grow` |
| [`LandCreateStop`](../programs/LandCreateStop/Program.mist) | Guarded entry and reordering with a class wrapper | `14` | `14` |
| [`LandChoicesFirst`](../programs/LandChoicesFirst/Program.mist), [`LandChoicesLast`](../programs/LandChoicesLast/Program.mist) | Two alternatives at each of two steps, one pair passes both guards, in either order | `MIST0027` | `True` |
| [`LandChoicesStop`](../programs/LandChoicesStop/Program.mist) | No combination can pass both guards | `True` | `True` |
| [`LandScopeNever`](../programs/LandScopeNever/Program.mist) | Oversized method on an unreached receiver | `7` | `7` |
| [`LandScopeBefore`](../programs/LandScopeBefore/Program.mist), [`LandScopeDuring`](../programs/LandScopeDuring/Program.mist) | Receiver reached directly or through a maker | `MIST0027` | `7` |
| [`LandScopeBlocked`](../programs/LandScopeBlocked/Program.mist) | Only a receiver that fails the condition | `ok` | `ok` |
| [`LandScopeLater`](../programs/LandScopeLater/Program.mist) | A later closing admits the method | `MIST0027` | `7` |
| [`LandScopeMethodLongIdle`](../programs/LandScopeMethodLongIdle/Program.mist), [`LandScopeTypeLongIdle`](../programs/LandScopeTypeLongIdle/Program.mist) | Long nested method or type with no outer copy | `7` | `7` |
| [`LandScopeMethodLongUsed`](../programs/LandScopeMethodLongUsed/Program.mist), [`LandScopeTypeLongUsed`](../programs/LandScopeTypeLongUsed/Program.mist) | Long nested method or type with an outer copy | `MIST0027` | `7` |
| [`LandScopeMethodLoopIdle`](../programs/LandScopeMethodLoopIdle/Program.mist), [`LandScopeTypeLoopIdle`](../programs/LandScopeTypeLoopIdle/Program.mist) | Endless nested method or type chain, outer absent | `MIST0027` | `7` |
| [`LandScopeMethodLoopUsed`](../programs/LandScopeMethodLoopUsed/Program.mist) | Endless nested method chain, outer reached | `MIST0027` | `MIST0736` `Empty` |
| [`LandScopeTypeLoopUsed`](../programs/LandScopeTypeLoopUsed/Program.mist) | Endless nested type chain, outer reached | `MIST0027` | `MIST0736` `Inner<>` |

## Before landing

### What changes for programs

The MIST-4551 tables above give every new comparison. Main measures the specialized name including its namespace where applicable. Staged [shortens generated names](names.md) beyond 160 UTF-8 bytes and on collisions. It discovers concrete uses and can finish without writing unreachable siblings, methods or nested copies. It stops repeated growth on a path, including growing packs, with MIST0736. There is no guarantee it will reach the same edge first or accept every finite substitution sequence. Main can keep an ordinary generic open. Staged generally needs each reached closing. Generated type identity, reflection names and the presence of unused generic definitions in libraries can therefore differ. See [metadata](metadata.md) for the reached-copy and empty-library cases.

I also ran main on **all 365 existing projects**. All 125 samples matched. These are the 30 differences among the existing probes, grouped by cause. The [arguments](step5-arguments.md), [calls](step5-calls.md), [places](step5-places.md) and [writes](step5-writes.md) reports explain the rules. Their starting points already used staged emission. The main column here is from the separate build at `4ca766a6b`.

| Existing program or family | Main | Merged |
| --- | --- | --- |
| `GrowingUse`, an ordinary generic calling itself over a box | Builds | MIST0736 for Grow. Build only because executing the entry recurses forever. |
| `L00` conversion, `L03` interpolation and concatenation, `L05` tuple over an abstract, `L06` list pattern | `read after` | `read before` on the affected lines |
| `L01` throwing default construction before a later argument | Prints `bump ran` | Later argument never runs |
| `L02` property pattern beside a borrowed argument | `N 0, matched True` | `N 1, matched True` |
| `ConstructorThatThrows` during partial construction | Exit 134 without dropping handle 60 | Same exception and exit, additionally prints `Handle(60).Drop() called` |
| `StructMemberThatWaits` | `left=5 right=0 mine=3` | `left=5 right=7 mine=3` |
| `FunctionsWait`, `WaitsConstructor` | MIST0627 | `2 3 1 1`, `4` and `17`, `17` respectively |
| `SuppliedQueryBlock`, statement-bodied quoted lambda | MIST0003 | MIST0736 for a lambda expression tree requiring statements or unsupported expressions |
| `ArgumentContextPack`, context value inside the pack | MIST0132 | `1`, `0`, `2` |
| `ArgumentContextPackSuffix`, `ArgumentFrozenPackSuffix`, actual suffix parameters | `0` and `5` respectively | MIST0132 and MIST0138 respectively |
| `ArgumentRefReturnPack`, escaping reference after a pack | MIST0003 | MIST0657 in analysis |
| `ArgumentIndexerRef`, writable index key | MIST0626 | `2`, `2` |
| `CallDiscardedPropertyPure`, `CallDiscardedIndexPure` | MIST0139 | Each prints `True`. A discarded pattern needs no getter or index read. |
| `CallWaitingPattern`, `CallWaitingExtension`, indirect waits with a selected ref receiver | MIST0627 | MIST0209 |
| `CallWaitingConstructor`, index evidence across a wait | `7` | MIST0277 |
| `OutInitializes`, acquiring an uninitialized output destination | MIST0220 | `9` |
| `TakeSameIndex`, `TakeRefAlias`, self-take via folded offset or alias | Each prints `9` | MIST0519 |
| `ReturnedAfterRebind`, `CompoundReceiverAlias`, `ReturnedPackTail`, `PackRefTail` | Each prints `9` | MIST0272. A redirected or replaced receiver or a suffix after a pack can invalidate the refinement. |
| `AbstractAfterRebind`, exact abstract closing lost after rebinding | Exit 134, runtime binder exception | MIST0649 |

In particular, the earlier Step 5 starting outputs of `wait`, `7` for the pattern and extension cases and `other closing` for the abstract case do not describe current main. The discarded-read controls and switch observation still agree. Staged already had an escape refusal for the returned reference before Step 5 moved it to analysis.

The [rule review](rules.md) records further distinctions beyond the project sweep. Its source probes for an intrinsic struct base went from MIST0018 to MIST0736 naming the base. A readonly receiver returning a mutable reference and a linear child requiring synthesized cleanup beside a parent returning a token from Drop built on staged where the retiring emitter reported MIST0009 and MIST0572. Those were build observations only. Shifted pack projections, inaccessible CLR names, witnesses and promoted waits no longer have all the old per-representation checks. Unsupported statements, expressions, live references and stack-only values across waits can stop under MIST0736.

The four shared refusals survive for CLR flags on Mist declarations, foreign conformance, taking a captured closing as a type object and testing unobservable nested lengths. The [later storage review](limits.md) supersedes the early view-write and capacity results. Writable fields through unknown views work in the real probe. Delegate arity and packed enum size retain MIST0028 and MIST0733.

### Issued diagnostics with no remaining reporting site

I checked the [44-number inventory](rules.md#diagnostic-inventory) against source references outside the registry, descriptors and text tables. The only remaining reference to `BackendDiagnostics.UnsupportedStatement` is documentation. **34** numbers have no reporter. Retaining their catalog entries preserves issuance history.

| Area | Numbers |
| --- | --- |
| Templates, statements, expressions, pattern spelling, slices and internal fallback | MIST0001, MIST0007, MIST0008, MIST0010, MIST0011, MIST0012, MIST0014, MIST0017, MIST0022, MIST0024, MIST0424 |
| Signatures, struct flattening, constraints, slots and access | MIST0009, MIST0015, MIST0016, MIST0018, MIST0020, MIST0021, MIST0628, MIST0721, MIST0729 |
| Value routing, packs and specialization | MIST0023, MIST0025, MIST0026, MIST0027, MIST0499, MIST0500, MIST0502, MIST0678, MIST0734 |
| Drop, lending and wait positions | MIST0572, MIST0581, MIST0626, MIST0627, MIST0697 |

The remaining ten still have sites for at least some inputs. They are MIST0013, MIST0019, MIST0028, MIST0209, MIST0409, MIST0492, MIST0516, MIST0679, MIST0702 and MIST0733. A live number does not guarantee the old coverage or source location.

### Instructions and specifications touched by the switch

At `9d7e5c3a9` only root `AGENTS.md` changed. Line 10 points from `Emitter/` to `Staged/`. Line 20 replaces the v2 example `CSharpEmitterV2` with `AmbientTypeProviderV2`. The 15 changed files under `specs/` were as follows.

| Files in each directory | Directories |
| --- | --- |
| `requirements.md` only | `compiler-progress-output` |
| `design.md` only | `flags-enums`, `local-functions`, `native-runtime-assets`, `purity`, `runtime-dependent-values`, `target-platform` |
| Both `design.md` and `requirements.md` | `global-usings`, `inferred-namespaces`, `structured-context`, `variadics` |

The switch also refreshed 495 book companions. The diagnostic crosswalk change in this merge comes from main and is separate from those 15 files.

### Which assertions have no stand-in

The [switch audit](switch.md#which-checks-survive) counted 5,366 removed methods and 10,586 cases at the switch. The [per-test inventory](old-tests.tsv) identifies the retired implementation assertions, including exact C# spellings, helper layouts, temporary placement and internal failure paths. [Shape](shape.md), [metadata](metadata.md) and [behavior](coverage.md) map representative replacements. The counts predate main’s new tests.

* R04, R08 and R16 have no exact language bans for the intrinsic base, readonly/ref ambiguity and common virtual Drop result described above.
* R11’s artificial missing writable relay and R15’s mismatched generated lending cells have no equivalent. A real writable view and ordinary borrowing signatures have tests. A mismatched async source signature already gets MIST0184.
* R17’s factory, initializer and synchronous slice restrictions and R20’s full matrix of wait sites have no one-for-one replacement. Host safety, waiting receivers and liveness have direct tests. No test exhaustively verifies every Standard intrinsic against a template table. P29, P40 and P41 concern reached copies only.
* [ClosingNamesTests](../../../../Test/Mist.Tests/Backend/Staged/Storage/ClosingNamesTests.cs) and [ClosingPathTests](../../../../Test/Mist.Tests/Backend/Staged/Declarations/ClosingPathTests.cs) check naming and growth. No staged assertion checks main’s lower and upper byte estimates, exact final 1,023-byte cutoff, tuple name erasure, delayed name charging, exact copy sets, open CLR fallback, generated getter spelling, or MIST0027 count, stage, offset and message attribution. The cycle graph’s edge order, replay fairness, maximum copy counts and progress through large permutation sets also lack direct replacements. The source probes demonstrate outcomes on concrete inputs. They cannot establish those internal bounds or exercise arbitrary synthetic models.

## Verification

I used macOS arm64, `taskpolicy -a`, .NET SDK 10.0.113, the pinned Storm revision `b71f60543` and `DOTNET_USE_POLLING_FILE_WATCHER=1`. I saved the working CLI before merging and built main’s CLI in a separate detached worktree. The three builds had separate CLI outputs.

The comparison used `dotnet <mist.dll> run <absolute project> --quiet --output <out> --bin <bin>`. It built the three libraries (Testing, CSharpReferences/Lib and EfCoreMigrations/App.Data) and GrowingUse instead. The solution suite separately exercises `mist test` on Testing. The two bridge applications ran first with the corresponding CLI on PATH. The [CLR receiver fixture](../facts/CALLS.md#standard-pipeline-probes) was built with SDK 10’s Roslyn and the 10.0.13 reference pack. The two staged runs reused identical working and output paths, cleared per invocation. Exit status, stdout bytes and stderr bytes were checked independently without normalization.

| Projects at `52040a34a` | Count | Exit 0 on both | Exit 1 on both | Other exits on both | Exact triples |
| --- | ---: | ---: | ---: | --- | ---: |
| Samples including AllFeaturesV2 | 125 | 121 | 4 | None | 125 |
| Staged programs | 201 | 188 | 11 | ChosenExit 7, ConstructorThatThrows 134 | 201 |
| Facts programs | 39 | 14 | 25 | None | 39 |
| Total | 365 | 323 | 40 | Two | 365 |

ClrRefReadonly, Tuples, TypeAliases and TypeUnions still give MIST0108 when run separately. AllFeaturesV2 exited 0 with empty stderr on all three compilers. Its 3,863 lines and 112,314 bytes matched the unchanged `samples/__baselines__/AllFeaturesV2.out`, SHA-256 `2a07f1aea9bc67700f4085ec700e683ebd557c65060a595d0ef22d790739cb52`.

Of the 87 new projects, all 56 that succeeded on the working CLI still match exactly. Of the others, 27 still give byte-identical refusals and the three recursive programs above now succeed. The fourth change is in `LandTwoLoops`, where both stages of the comparison refuse with MIST0736. Sharing the first scalar recursion exposes the second growing loop, so the named construct changes from `First` to `Next`. The template stays the same.

`dotnet build Mist.slnx` finished with zero warnings and zero errors. `dotnet format Mist.slnx --verify-no-changes` exited 0 without diagnostics. New hand-built tests in [RecursiveCallTests](../../../../Test/Mist.Tests/Backend/Staged/Facts/RecursiveCallTests.cs) cover the refinement decision at Tier 1 and a scalar body with and without an observation of the type argument at Tier 2. The source probes are manual comparisons outside xUnit.

At `184c8e52d`, `taskpolicy -a tools/test-ledger/run.sh Mist.slnx` rebuilt the solution and ran the full suite. The test command exited 0 after 101 seconds. All 29,347 cases passed, with 28,033 in Mist, 333 in Mist.CLI, 935 in Storm.SourceGenerator and 46 in Storm.ConsumerIntegration. The four TRX files record zero skipped or failed cases and `failures.txt` is empty. The local run is `TestResults/ledger/20261228-001617-2-nLAqgU/`.
