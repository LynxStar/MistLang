# Routes and value closings

## Responsibilities

The Routes programs each isolate an observable conversion, closing or dispatch decision for manual comparison. Their manifests make them independently runnable.

* `Facts/PackedFacts.cs` projects the packed shape, valid bit ranges and comparison information into storage inputs.
* `Storage/PackedRegionLayout.cs` describes the byte locations and C# field representations for a packed region.
* `Tree/TreeBuilder.Packed.cs` constructs C# storage access, initialization and nested component writes.
* `Tree/TreeBuilder.PackedBits.cs` holds the reversible mapping from a component to its bits.
* `Tree/TreeBuilder.PackedNumbers.cs` builds checked numeric entry and exit on the same layout.
