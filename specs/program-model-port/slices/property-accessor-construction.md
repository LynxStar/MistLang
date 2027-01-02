# Property and accessor construction

Concrete and abstract hosts enter through `PropertyBuilder.Resolve`. Indexers also use
`AccessorBuilder.BuildGetter` and `BuildSetter`. The grammar supplies two property forms
and nine accessor forms. Properties requirements 9 and 12–13 and purity 1.5 and 15.5
govern the shape and promises. Object initializers consume the recovered setter.

## Contract before construction

There are no source out parameters or iterator methods. The accessor sequence stays
with Storm. No list of decisions is materialized. All plans are temporary values for
one declaration or accessor, never keys. Syntax and entity references are borrowed by
identity. Only the adapters allocate and publish model objects.

| Path | Mist contract | Order, failure and identity |
|---|---|---|
| Property dispatch | `PropertyForm PropertyPlan.Form(PropertyDeclarationNode)` | Unknown forms do nothing. Expression syntax supplies one unresolved getter. Block syntax retains source order and the last write to each slot, including a dropped init. |
| Declaration | `PropertyPlan(MemberModifiers, bool, bool)` and block admission over `BlockPropertyPropertyDeclarationNode` | Check host permission before scanning for the first auto accessor. Validate name and storage before async and intrinsic reports. Retain the original initializer only on concrete blocks. Check emptiness after recovery. |
| Accessor syntax | `AccessorShape Read(AccessorDeclarationNode)` | Borrow the original promise, modifier, block or expression. Extension auto and intrinsic body reports precede slot construction. Unknown nodes leave both slots alone. |
| Init | `InitRecovery Init(bool, bool)` | Abstract wins and stops further checks. Static reports and builds a normal setter. The old `AccessorSite with { IsAbstract = false }` is redundant on either surviving path. The record struct stays a borrowed C# input for indexers too. |
| Narrowing | `AccessorAccess Decide(ModifierNode?, Accessibility, bool, bool, bool, bool, bool)` with coverage from `Declarations.IsAtLeast` | Misplaced promises precede abstract refusal. Only concrete qualified private setters bypass strict narrowing. Public is the recovery sentinel. |
| Promise | `AccessorPromisePlan(AccessorPromiseNode?, bool, bool, bool, bool)` from static and declaring type facts | Absence leaves own modifiers absent. Explicit promises replace the three promise bits. Report pure/local before local/static. The named adapter copy of the value record `MemberModifiers` preserves every other bit and value equality. |

The adapters preserve member scope, closing identity, failed type resolution and spread
aggregation. They wrap bodies without binding, build attributes in host scope and append
the finished property once. Diagnostics use the original nodes and typed arguments.

## Bridge lifetime

* Remove `PropertyPlan.ProgramModelSeed.cs` and `AccessorPlan.ProgramModelSeed.cs` when the default bootstrap consumes the Mist library.
* Retire the `PropertyBuilder.cs` bridge when scope resolution, generic modifier calls, diagnostics and property construction are available in Mist.
* Retire the `AccessorBuilder.cs` bridge including the record copy when accessor entities, indexer callers, diagnostic emission and modifier copying are available in Mist.

## Cost and verification

On macOS arm64 with .NET 10.0.13, a Release harness measured
`GC.GetAllocatedBytesForCurrentThread` over 1,000,000 iterations after 10,000 warmups.
Each iteration classified a prebuilt block with a bodied getter and auto init, checked
body admission, read the init shape, narrowed public to private and planned a static
local promise on a pure type and static init recovery. Both the seed and Mist allocated
0 bytes in this loop. Comparing the CLR accessibility values as integers avoids boxed
enum comparisons (96 bytes per iteration with direct Mist enum equality). The measurement
excludes syntax, model construction and diagnostics.

`PropertyAccessorPlanTests` checks admission and replacement directly at Tier 1 and
recovery through the builders at Tier 2. The existing accessor, promise, indexer and
expression-init tests exercise both consumers on each build. The shared adapters call
the selected assembly directly. The variant excludes both twins by filename.
