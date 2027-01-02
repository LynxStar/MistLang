# Index suffix binding

[Design](../design.md) and [requirements](../requirements.md) apply from the call in
`PostfixBinder` to the return of a bound expression. The grammar supplies one
expression followed by zero or more comma-expression pairs. See ranges-and-indices
8–10 and 12, variadics (value-level params) and unknown-readonly-semantics.

## Contract

There are no source out parameters, iterator methods or record copies in
`IndexBinder`. The following table includes the sequence operations and borrowed
records at the service boundary. No syntax key or structural copy identifies an entity.

| Source operation | Mist entry or step | Ownership, failure, order and cost |
|---|---|---|
| Bind and enum attempt tuple | `IFailureValue Bind(IndexSuffixPostfixSuffixNode node, IIndexSuffixSteps steps)` | One construction site per attempt. Single flags reads precede withholding. A child replays indices and keeps its own effects. Apply unless enums were requested and the value or attempt failed. Retry in the parent only then. |
| BindElement and IndexTarget.Tried | `IFailureValue Element(IndexSuffixPostfixSuffixNode node, IIndexSuffixSteps steps)` | Borrow the receiver and the targeted expression. Keep the trial record intact for selection and reselection. Check contextual storage and prior failures before built-in slicing, then projected lookup. Retry unanswered nonempty arrays only. |
| Any, Where and Select over indexers and syntax | `void Lookup(bool projected)`, `void BindArguments()` | Short-circuit the flattened-slot scan. Prefer reachable declarations unless none are reachable. Filter only for commas, preserving order. Materialize only the filtered candidates and written argument nodes needed by ArgumentBinder. Refusal at the first comma has zero width and retains only the receiver. |
| BoundArguments and ArrayArguments.Choose tuple | `void ChooseArguments()` | The site borrows ordered expressions and EmptySpread records, replacing arguments with the chosen reading. Prior failure keeps receiver then bound arguments. Missing selection uses OverloadFailure. |
| BindSelected, ReceiverSlots.Own tuples and TakeLast | `IFailureValue Selected(IIndexSuffixSteps steps, IMistType? element)` | Skip ownership for intrinsics. Try receiver then member path. Compare the identical declaration and corresponding path suffix by reference, without allocating a tail. Absent suffix imposes no restriction. Keep the original path and adopt only a matching substitution and its slots. |
| ConvertAll, CountedSlice and CountedIndexer | `void BindMember()`, `void RecordCount(PropertyResult count, IMistType position)` | Substitute parameters in declaration order. Filter captures against result then storage. Place variadic arguments with conversions and provenance, or record a projected call, or count before settling and converting one index. Borrow the slice from Indexability. Construct a counted index with its property path only on success. Neither record is copied here. |
| Diagnostic withholding | `IFailureValue Deferred(bool receiverOnly)` | A deferred count depends only on the receiver, other deferred refusals on both children. Direct missing count still produces the ordinary access. Keep the original suffix and projected frames. |

Only the finished expression escapes. Its original entities, type references, syntax,
form, path, captures and empty spreads live with the model. No construction site
is retained by it. The services keep their own record equality and copying rules.

## Bridges

* `Construction/Binding/Expressions/IndexBinder.cs` adapts concrete entities,
  scoped trials, diagnostics and init-only expression constructors until those
  services and entities are available directly to Mist.
* `IndexSuffixBinding.ProgramModelSeed.cs` supplies the default compiler until
  bootstrap starts from Mist. Existing discovery excludes it on the Mist build.

## Allocation probe

On arm64 macOS, SDK 10.0.113, Debug assemblies, a scratch reflection harness
reuses the suffix, receiver and contexts from IndexabilityBindingTests.Fixture
with its bare String type (no declared indexers). After 200 warmups, measure
2,000 IndexBinder.Bind invocations with GC.GetAllocatedBytesForCurrentThread.
This includes trial and diagnostic collection costs, not parsing or fixture setup.
At 50897df8e the range local costs 7,112 B per slice and the integer local
10,957 B per refusal.

The seed measures 7,360 B and 11,373 B respectively. The adapter adds a
parent and a trial site on this path, and the refusal captures a reporting
delegate. The suffix comparison walks forward from the aligned starting
offset by index without materializing an iterator or copying a path.

## Proof

`IndexSuffixBindingTests` checks declaration and path identity directly
(Tier 1), failed array slots and the first unsupported comma through binding
(Tier 2). The comma case enters through postfix binding and checks the
helper assembly against the build target. The existing contextual, intrinsic,
indexability, user and decoded slice suites exercise the same entry on both
builds. The adapter always calls `IndexSuffixBinding.Bind` and its withheld
callback enters `IndexSuffixBinding.Element`.
