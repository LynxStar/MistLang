# Main provenance clarification

The experiment starts from then-current HEAD/origin main `e9098e4e533886ceac2b2734c17a5c3422ed6c14`, as initially read and recorded by the 04:33 UTC capture. During the operator-response wait, the shared remote-tracking reference advances to `fb6231b72c5fb132665bf366de8ae83964e3d465` (commit time 2026-12-11 05:24:44 UTC). The operator directs resumption in the same Session/worktree. All subsequent controls and paired measurements keep the predeclared e9098e4e project source fixed, with only the bounded A/B preparer difference, rather than mixing source populations. Each capture records its actual origin_main value, source checkpoint and Source/Test diff. This is not a speed claim for the later main revision.

**Metadata clarification:** `manifest.json.gz` field `origin_main_at_start` is misnamed: its value fb6231b is the remote-tracking reference at manifest collection. The actual starting main is e9098e4e. Both identities remain explicit in this clarification and the complete attempt stream. The immutable manifest and 7.26 MB normalized capture are preserved without another large evidence-blob version; no numerical result changes.

The clean worker checkpoint 08640eac5 contains the reverted trial and original complete evidence. This clarification is added afterward and does not change any file hashed by that manifest, Source/Test, or measured input. Verification against the final checkpoint still checks the original immutable evidence hashes and recomputes the same results. Preserve the original candidate d4de5857d and reverted checkpoint as reachable history during delivery; do not cherry-pick only the final reversion if that would strand the candidate reference. Only the later shared deliver stage may integrate with the concurrent destination and push normally to origin refs/heads/main. Use the preserved experimental checkpoint for measurement recomputation; unrelated main additions do not acquire these timings by containment.

Changed source/test paths on the concurrent main, outside this experiment's measured population:

```text
A	Test/Mist.Tests/Backend/AmbientNameArityTests.cs
A	Test/Mist.Tests/Backend/ClrCatchArgumentPreparationTests.cs
A	Test/Mist.Tests/Backend/DefaultConstantZeroBitsTests.cs
A	Test/Mist.Tests/Common/Diagnostics/DiagnosticPolicyOverridePrecedenceTests.cs
A	Test/Mist.Tests/Construction/ExtensionRegistryAccumulationTests.cs
A	Test/Mist.Tests/Driver/RidGraphLeafEntryTests.cs
A	Test/Mist.Tests/Parsing/ArgumentListProjectionTests.cs
A	Test/Mist.Tests/ProgramAnalysis/ClrCallbackDisposalSelectionTests.cs
A	Test/Mist.Tests/ProgramAnalysis/Facts/BooleanInitializerPolarityTests.cs
A	Test/Mist.Tests/ProgramAnalysis/RefinedFloatingZeroTests.cs
A	Test/Mist.Tests/ProgramAnalysis/SlotBorrowDiagnosticAttributionTests.cs
A	Test/Mist.Tests/Semantics/PartiallyNamedTupleFieldsTests.cs
A	Test/Mist.Tests/Semantics/PureReferenceNonFunctionTests.cs
```
