# Conversions in the staged emitter

## Responsibilities

* `Data/ValueClosings` owns the storage key. Reuse its instance fields, the existing construction and static argument schedules, and keyed static stores.
* `ProgramAnalysis/Content/ValueConversion.cs` holds the route vocabulary shared across the door. The existing `ValueConversions` selects the route. `ConversionFacts` checks representation limits and `BodyLowering.Expressions` runs it.
* Each new `Conversions*` program is a manual two-pipeline observation of a distinct conversion.
