# Union conversion and tuple proofs

Type unions requirement 6 governs assignability. A recorded entry describes which tag a
conversion can take. It does not prove the refinements on that tag. Binding records all
leaf obligations, even on ruled-out entries, so analysis can prove a different alternative.
Neither decision reports diagnostics. The original expression and its node stay with each
leaf for the consuming rule. No source out parameters or yield methods occur here.

| Source in Construction/Binding | Mist contract | Lifetime, identity and failure | Evaluation and storage |
|---|---|---|---|
| UnionConversion.Bind and its local selected and passes | UnionSelection.Bind(IMistType source, IUnionType target, IReadOnlyList<IUnionCandidate> entries, IUnionFacts facts) returns IReadOnlyList<EntryOutcome> | One decision per ordered entry. Explicit literal targets and members allow semantic identity. Shapes use reference identity for distinctness. Missing evidence leaves unbound members possible. | Borrow the entries during the call. Filter by width before spelling, then check proof, exact spelling and unique narrowest. Temporary lists bounded by member count. |
| UnionEntry with Outcome, UnionConversion | IUnionCandidate exposes Constituent, Shape and Slots. EntryOutcome is an enum. | Shared C# records own the finished lists. WithOutcome changes only the outcome, preserving slot references and record equality. The conversion retains the exact source and target. | Build each slot list once before selection. No model mutation. |
| TupleSlot.Bind and Takes | ITupleLeaf.Free and Reached, callbacks for satisfaction and acceptance | Borrow the original leaf. The existing pairing and nested union proof operations stay with the expression model. | Flatten in element order once per matching source and member. Nested alternatives retain short circuit evaluation. |
| TupleChoices.Bind, TupleChoice | TupleSelection.Required(IUnionCandidate entry, Standard.Func<ITupleLeaf, bool> satisfies) returns IReadOnlyList<ITupleLeaf>? | Absent rejects the fit. Empty accepts without obligations. The shared record retains the entry and original leaves. | Reject unreachable slots before asking for proofs. Collect only unmet nonfree slots in order. |
| TupleChoices.Tuples, Settled, Preferred | TupleSelection.IsTuple(IMistType type), Settled(IReadOnlyList<ITupleFit> fits, bool literal) returns IMistType?, Preferred(IReadOnlyList<ITupleFit> fits) returns ITupleFit? | Borrow the fits. Return the same constituent or choice, absent on ambiguity. | Keep the caller's lazy Where projection. Settlement counts in one pass. Preference collects tuple members and removes mutually reachable peers. |
| TupleChoices.Rivals, Selected, MostSpecific, IsWithin | TupleSelection.Rivals(IReadOnlyList<IUnionCandidate> entries, IReadOnlyList<ITupleFit> fits, bool byBase, Standard.Func<ITupleLeaf, bool> takes, Standard.Func<List<IMistType>, bool> resolves) returns IReadOnlyList<IMistType>. MostSpecific(IReadOnlyList<IMistType> members) returns IMistType? | Compare entries by reference. Recurse through equal-width tuples. Return first most specific or absence. Empty rivals means no unresolved competition. | Lists bounded by entries. Ask for representation resolution last. ITupleRelations supplies normalization and leaf reachability. |

## Materialization

Apple arm64, .NET 10, Release scratch harness over Debug assemblies. After 1,000 warmups,
10,000 calls measured by GC.GetAllocatedBytesForCurrentThread. A held (Int32, String)
enters a union of that pair, its reverse and String without representation. One fit settles.
Before the port the pair's flattened slots cost 1,064 B per array, union binding 10,128 B,
binding fits from that conversion 784 B and consuming Tuples to a list 160 B. Counts include
classification and the consumer's own materialization. No unbounded sequence is made eager.

## Bridge removal

UnionSelection.ProgramModelSeed.cs and TupleSelection.ProgramModelSeed.cs leave when the
default compiler bootstraps from Mist. UnionConversion.cs and TupleChoices.cs keep the
concrete expression and record storage until the model moves. UnionFacts.cs goes when
Mist can call representation and classifier facts directly. TupleSlot.cs loses its leaf
bridge when expressions and nested slot pairing move. No adapter owns Stage 5 policy.

The same probe over the default twin measures 1,064 B, 9,768 B, 640 B and 152 B respectively.
The output lists are bounded by the original union and flattened slot counts.

## Proof

UnionSelectionTests exercises the entry and rival decisions directly at Tier 1 and nested
literal binding through tuple proof selection at Tier 2. UnionConversionTests covers spelling,
width and proof strength. RecordedUnionEntryTests checks the analysis consumer and refusals.
The two builds run these same callers with the seed files included or excluded by discovery.
