# Member access admission

[Port contract](../requirements.md) and [build design](../design.md). The path starts at
`Model/MemberAccess` and `Construction/Binding/ReceiverAccess`. It ends before overload
selection or reporting. Accessibility requirements 6, 7 and 11 and class inheritance
supply the context. These decisions preserve the existing split between ordinary
denial and a refusal specific to a receiver or a creation site.

There are no source out parameters, iterator methods or record copies here.
`MemberModifiers` is read by value. The site tuple stays in the adapter. The LINQ
existence probe and immediately consumed filter take predicates from Mist.
The adapter owns enumeration so disposal runs even on an early return or an
exception. No deferred result escapes.

| Mist signature | Borrowing, identity and failure | Evaluation and cost |
|---|---|---|
| `bool MemberAdmission.Admits(IMistType? owner, IAssembly? assembly, Accessibility access, IMistType declaring, IMistType? receiver)` | Public always passes, private requires enclosure, protected requires enclosure or a qualifying derivation, remaining cases compare assembly references | Walk owners inside out, stop on identity or the first qualifying owner. No list |
| `bool Encloses(IMistType declaring, IMistType? owner)`, `bool AdmitsProtected(IMistType? owner, IMistType declaring, IMistType? receiver)` | Borrow owner links, absent owner fails. A declaring owner needs no receiver check | Test derivation before receiver, never precompute the chain |
| `bool IsOrDerivesFrom(IMistType receiver, IMistType ancestor)` | Compare each definition by reference. No match at the end is false | Only a parameter against a class consults the existing ancestry service and incurs its path cost. Otherwise follow concrete bases |
| `IMistType? Nominal(IMistType? receiver)`, `bool ReceiverRefuses(IMistType? owner, IAssembly? assembly, Accessibility access, IMistType declaring, IMistType? receiver)` | Borrow the concrete, parameter or constructed concrete receiver. Unknown shape cannot cause receiver refusal | Protected only. Peel aliases, refinements and qualified referents here alone. Require unqualified admission before testing qualified denial |
| `bool CreationRefuses(IMistType? owner, IAssembly? assembly, Accessibility access, IMistType declaring)` | A protected member already denied or enclosed is not refused by creation | Check admission first |
| `object ReceiverCandidates.Filter(IReceiverCandidates input, MemberAdmission admission, IMistType? receiver, bool creation)` | One call owns its adapter and any output list. Preserve order, duplicates and entity references. Return the original for no protected member or an empty construction result | Stop scanning at first protected. Only then resolve the site once and collect. Skip static receiver checks and absent declarations before reading access again |

The stateless admission service retains only a parameter ancestry adapter. No entity,
syntax anchor, diagnostic or construction state is copied into a finished model.
The caller retains responsibility for fallback and diagnostics.

## Allocation probe

Darwin arm64, Release harness against Debug net10.0, 10,000 warmups then 100,000
calls measured with GC.GetAllocatedBytesForCurrentThread. Inputs are reused arrays
and a derived scope. Values are bytes per call.

| Operation | Before | Seed | Mist |
|---|---:|---:|---:|
| Protected admission through the derived class | 0 | 0 | 144 |
| One public method | 112 | 208 | 256 |
| Protected then public through the base | 336 | 392 | 824 |
| Single refused protected constructor | 176 | 336 | 576 |

Both builds allocate the generic adapter and callbacks. The unfiltered case
allocates no candidate list. Mist also emits boxed equality for accessibility
comparisons. The measurements include that cost.

## Proof

`MemberAdmissionTests` covers identity and site decisions directly at Tier 1
and the parameter ancestry and scope filtering chains at Tier 2.
`ReceiverAccessTests` pins list identity on both return-original paths.
Inspect the call targets of all four `MemberAccess` methods and both
`ReceiverAccess` methods in the two builds. The admission and filter
implementations belong to `Mist.Core` by default and `MistProgramModel`
when the two artifact variables select the Mist build.

## Bridge removal

* Remove `Model/MemberAdmission.ProgramModelSeed.cs` and
  `Construction/Binding/ReceiverCandidates.ProgramModelSeed.cs` when bootstrap uses Mist.
* Remove `Model/MemberAccess.cs` when callers use contract types and ancestry is
  callable from Mist. It supplies the existing parameter path query.
* Remove `Construction/Binding/ReceiverAccess.cs` when Mist can export the generic
  overload API and read scopes and overloads directly. It exposes typed storage,
  site and modifier facts to the concrete filter.
