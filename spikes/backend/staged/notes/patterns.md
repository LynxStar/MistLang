# Patterns and type tests

## Responsibilities

- `BodyLowering.TuplePatterns.cs` owns guarded tuple projection across stored, inline, boxed and correlated subjects. Pack construction and deconstruction remain in Packs.
- `TreeBuilder.Regex.cs` owns .NET regex construction, anchoring and intrinsic member spelling. The existing tree builder has no regex representation.
- Programs under `programs/Patterns*` isolate each added form for direct pipeline comparison.
