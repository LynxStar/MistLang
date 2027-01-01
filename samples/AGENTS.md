
# Sample App Integrity Policy

## Baseline provenance

`samples/__baselines__/AllFeaturesV2.out` retains output captured from the retired classic
compiler where that compiler could run the sample. The following exceptions were captured
from v2 (the current standard pipeline) and reviewed against the program by hand. They are
recorded as V2-ONLY provenance, not as output independently produced by another compiler.
This records baseline origins, not current feature status; orchestrator membership remains
the record of which samples run.

| Sample or section | Reason for v2 provenance |
|---|---|
| `CollectionInitializers` | V2-ONLY: written 2026-12-28 for MIST-4735. A custom `Add` builds a number and its letter sequence in initializer order. The standard pipeline matched the output worked out by hand. |
| `EvaluationOrder` | V2-ONLY: written 2026-12-28 for MIST-4735. Reads before and after a mutation expose argument order, short circuits, loop tests, eager tuple inputs, exceptions, conversions, formatting and the distinction between struct copies and writable locations. The standard pipeline matched the output worked out by hand. |
| `ArrayLiterals` | V2-ONLY additions for MIST-4742 on 2026-12-28. An indexed factory fills a shared row. The second alias sees a write, a second factory takes the row length, and iteration converts elements only up to the break. Written by hand and matched by the standard pipeline. |
| `RangesAndIndices` | V2-ONLY additions for MIST-4742 on 2026-12-28. A ref struct changes a span slice, a from-end write updates the last element and a readonly view sees both changes while the earlier array slice keeps its copy. Written by hand and matched by the standard pipeline. |
| `Enums` | V2-ONLY additions for MIST-4744 on 2026-12-28. A nested cell keeps its enum default while another changes. A signal converts to a different enum and numeric and string payloads match in both directions. Written by hand and matched by v2. |
| `OptionalDefaultability` | V2-ONLY additions for MIST-4744 on 2026-12-28. A ticket supplies a newtype default, generic boxes get independent defaults and only live field initializers order the static reads. Written by hand and matched by v2. |
| `OptionalTypes` | V2-ONLY additions for MIST-4744 on 2026-12-28. The tuple producer runs once, optional widening preserves presence, a conditional update survives boxing and invariant formatting restores the caller’s culture. Written by hand and matched by v2. |
| `ResultFoundation` | V2-ONLY additions for MIST-4744 on 2026-12-28. Propagation supplies a list to a loop on success and forwards the load error on failure. Written by hand and matched by v2. |
| `Tuples` | V2-ONLY additions for MIST-4744 on 2026-12-28. A single call supplies a widened number and a boxed string to a typed deconstruction and a positional match. Written by hand and matched by v2. |
| `TuplePatternMatching` | V2-ONLY additions for MIST-4744 on 2026-12-28. A refinement selects the other component’s type. Nested, boxed, sized, discard and pack patterns distinguish values, lengths and arities. Written by hand and matched by v2. |
| `UnknownType` | V2-ONLY additions for MIST-4744 on 2026-12-28. Direct and widened receivers answer the same readonly call. Writes through the view reach the original drawing at two field depths. Written by hand and matched by v2. |
| `NestedBlockNamespaces` | Classic could not resolve the nested namespace paths. |
| `QualifiedArrayStorage` | The standard pipeline supplies projected storage, retained loans, dependent growth and ownership-aware exchange. |
| `SourceList` | V2-ONLY: written 2026-12-24 for MIST-4406, after classic was retired; banks a List written in Mist over `(T \| void)[]`: reads and writes proven by a `Count` guard, an alias keeping the guard, the collection operations over ordinary, optional, sized and copyable owned elements, and growth and removal over linear pages and borrowed leases. The enumeration cases cover `Current` before and after iteration, removal during `foreach` and a stored optional `void`. A comparison that clears the list also exercises reentrant sorting, and a comparison that throws surfaces as `InvalidOperationException`. A `Drop` that throws leaves every other element owned and dropped once. Its method bodies are those of `Source/Standard/Experimental/List.mist`. Captured from v2 and checked against the program by hand. |
| `StandardList` | V2-ONLY: written 2026-12-25 for MIST-4408, after classic was retired; banks `Standard.List<T>` kept in the CLR `List<T>`: one object seen by Mist and by .NET, a derived list, `Count` guards for indices from either end, and the `Drop` calls made by removal, replacement, `Clear`, growth, exceptions (a throwing `Drop` among them) and scope exit over linear, affine, relevant, owned, borrowed, `readonly ref`, optional, nested and open generic elements. Derived lists exercise inherited calls, a method group, a constrained receiver, and scope exit through the base type after an element throws. Captured from v2 and checked against the program by hand. V2-ONLY additions for MIST-4746 on 2026-12-28. A derived queue feeds a list of boxes read with inferred type arguments. Its concrete cursor and a foreach loop visit both scores in order. Worked out by hand and matched by v2. |
| `NamedAllocationElements` | Classic refused the relative qualified element types and aliases. |
| `StampableTypes` | The stampable modifier and constraint were implemented only in v2. The six lines from `enum.Items` to `genericStack.Enum` were added 2026-12-24 for packed-types Requirement 2.4: arrays of an enum, a range, a newtype and a struct of the three, and the same types under `where T : stampable`; captured from v2 and checked against the program by hand. V2-ONLY additions for MIST-4742 on 2026-12-28. Two captured sizes survive heap, stack and readonly stack allocation. A computed stack length runs once, a generic field updates in place and both blank readonly elements read zero. Written by hand and matched by the standard pipeline. |
| `Purity` | Classic lacked Standard's `List<T>` and local-function binding. |
| `DependentTypes`, sections 16–19 | Added 2026-10-03 and 2026-10-11; classic lacked projected value properties, the upper `ulong` range, widening forwarding and an alias's own dependent projection. |
| `ClrRefReadonly` | Classic hid CLR members returning `ref readonly`. |
| `RefParameters`, returned locations and aliases | V2-ONLY additions for MIST-4746 on 2026-12-28. Writes distinguish a rebound reference, a from-end element, aliases and a copy, a ref property and an abstract ref parameter. The CLR division call fills the remainder. Worked out by hand and matched by v2. |
| `ClrRefInterop`, first assignment | V2-ONLY addition for MIST-4746 on 2026-12-28. A dictionary lookup gives an uninitialized local its first value. Worked out by hand and matched by v2. |
| `CSharpInteropV2`, collections and queries | V2-ONLY additions for MIST-4746 on 2026-12-28. The sample reads the inherited capacity, counts index evaluations, edits a string builder and compares inferred LINQ calls and quoted filters. Worked out by hand and matched by v2. |
| `RegexLiterals`, matching and conversions | V2-ONLY additions for MIST-4746 on 2026-12-28. Search and full matching differ on extra input. Inline options, a refined word and conversion counts for optional regex and text are checked by hand against v2. |
| `TopLevelStatements`, standalone arguments | V2-ONLY addition for MIST-4746 on 2026-12-28. The standalone entry counts characters across the implicit argument array. Checked by hand with zero and two arguments. The composed demo calls the explicit Main and has no new baseline line. |
| `LocalFunctions` | Classic could not compile local functions. The V2-ONLY addition for MIST-4743 on 2026-12-28 reads a generic capture and a changing local under the original, shadowed and restored context. Written by hand and matched by v2. |
| `OperatorOverloads` | Classic parsed operator declarations but did not emit them. |
| `OperatorOverloads`, `Score` | V2-ONLY: added 2026-12-28 for MIST-4741. Implicit conversions supply the operands for unary minus, addition and compound assignment. Explicit casts show the two results alongside the number of additions. Written by hand and matched by v2. |
| `AsOperator`, `BreedOf` | V2-ONLY: added 2026-12-28 for MIST-4741. A union exposes the breed only for the derived animal. Length tests and a failed sized cast inspect the same array. Written by hand and matched by v2. |
| `CastOperators`, `Offset` | V2-ONLY: added 2026-12-28 for MIST-4741. Explicit conversions add the literal or captured value of the dependent parameter. Written by hand and matched by v2. |
| `Overloading`, `OptionalPrinter` | V2-ONLY: added 2026-12-28 for MIST-4741. The same optional argument reaches different overloads through a generic body and a closed call. Written by hand and matched by v2. |
| `StandardSurface` | Classic refused awaiting a resultless task. |
| `GenericConstraints`, `ConstrainedSteps` | V2-ONLY additions for MIST-4740 on 2026-12-28. Values follow a guarded swap, struct and class wrappers, two shifts and routes whose next step depends on the inner type arguments. Worked out by hand and matched by v2. |
| `GenericTypes`, `ClosingVisits` | V2-ONLY additions for MIST-4740 on 2026-12-28. Counters show shared storage for a refinement and its base and repeated visits as arguments are refined, swapped or reset. Worked out by hand and matched by v2. |
| `InheritedGenericMembers` | Classic left an inherited generic method's result unsubstituted. The MIST-4740 additions of 2026-12-28 were worked out by hand and matched by v2. The leaf delegates construction through both bases. Its reads and inherited width calculations see a write through the generic base. |
| `NestedGenericTypes` | Classic could not emit nested types under an enclosing instantiation. The MIST-4740 additions of 2026-12-28 were worked out by hand and matched by v2. Two owners give distinct nested enums. A generic call returns a panel of its own node carrying the parent and a label. |
| `GenericAbstractMembers` | Classic emitted generic abstract defaults with an out-of-scope type parameter. |
| `NewtypeClones` | The sample uses a later newtypes contract than classic implemented. V2-ONLY additions for MIST-4744 on 2026-12-28. A private field survives a generic class copy without repeating construction. The source changes independently and a point travels through its clone and back. Written by hand and matched by v2. |
| `OverloadedIndexers` | Classic selected the first declared indexer rather than resolving the overload. |
| `OverloadedIndexers`, `ParamsKeys` | V2-ONLY: added 2026-12-28 for MIST-4736. The keys exercise expansion, a whole array, a fixed first key, a tuple, two inherited tables, assignment and compound assignment. The conversion counts and lengths distinguish one batch from a whole array. Two method groups run in order, a Result carries the array and a ref key updates its caller. Written by hand and matched by v2. |
| `OverloadedIndexers`, `IndexUpdates` | V2-ONLY: added 2026-12-28 for MIST-4741. The traces show receiver and argument order, abstract postfix updates, from-end offsets before Count and access by reference. A nested struct and an inherited indexer expose the writes through other reads. Written by hand and matched by v2. |
| `Inheritance`, training kennel | V2-ONLY addition for MIST-4745 on 2026-12-28. A void argument runs before the base constructor, whose stored capacity reaches the derived body. Worked out by hand and matched by v2. |
| `Properties`, `Meter` | V2-ONLY additions for MIST-4745 on 2026-12-28. The meter traces an abstract property update, counts instances and combines guarded storage, postfix increment and exchange. Worked out by hand and matched by v2. |
| `PropertyInitializers`, `Entry` | V2-ONLY addition for MIST-4745 on 2026-12-28. Two coalescing assignments read twice and initialize once, followed by a read alongside the init-only code. Worked out by hand and matched by v2. |
| `StructInheritance`, `BaseCopies` | V2-ONLY additions for MIST-4745 on 2026-12-28. Base copies preserve earlier values across mutation, inherited bodies call their original defaults and children of Index and Int32 expose their intrinsic bases. Worked out by hand and matched by v2. |
| `PatternMatching`, `PatternReads` | V2-ONLY additions for MIST-4745 on 2026-12-28. The section counts shared and explicit reads, compares tuple inputs around getters and list tests, traces ordinary and pure discards, and checks struct copies across nested matches and guards. Worked out by hand and matched by v2. |
| `GenericOptionals` | Classic refused optional field assignment and misrepresented generic optional storage. |
| `OpenUnions` | Classic refused the combined open-union, optional, inherited-generic and newtype shapes. V2-ONLY additions for MIST-4744 on 2026-12-28. An integer travels through four nested unions and another through repeated widening. The other lines recover a boxed zero and a generic closing and test refinement and text extraction after widening. Written by hand and matched by v2. |
| `CallableInference` | Classic refused method-group arguments and candidate-targeted lambdas. |
| `GenericExtensionMethods` | Classic could not resolve generic extension-block parameters. The MIST-4740 additions of 2026-12-28 were worked out by hand and matched by v2. A getter and a method unwrap deeper parcels. A sibling method reads both alternatives of a union beside a plain getter. |
| `ConstructorConstraintSignatures` | Classic could not resolve a type parameter in a constructor constraint. The two `IntPtr` lines added 2026-12-28 for MIST-4737 show `new T(pointer, "x")` selecting `(Object, regex)` over `(byte, string)` and `(long, string)` in turn. Written from the program by hand and matched by v2. |
| `Newtypes`, enum pattern | V2-ONLY additions for MIST-4737 on 2026-12-28. The section shows that `UserId` and `KnownUser.Admin` both carry 42 and that the ID fails the enum pattern. Written from the program by hand and matched by v2. |
| `RefStructs`, numeric choice and inherited members | V2-ONLY addition for MIST-4737 on 2026-12-28. The line shows the results of both implicit conversions and the interpolation choosing the `long` result. Written from the program by hand and matched by v2. V2-ONLY additions for MIST-4746 on 2026-12-28. A stack cursor advances, copies its base and calls an abstract default. A derived sized span writes through to the array, converts to its base and enumerates both elements. Worked out by hand and matched by v2. |
| `VariadicSpecialization` | Written 2026-10-03, after classic was retired. |
| `VariadicSpecialization`, `ResidualShapes` section | V2-ONLY: added 2026-10-19 for nested and extension method packs (including generic receivers and forwarded packs), pack type values and variadic method groups; captured from v2 and read against the program by hand. |
| `VariadicSpecialization`, `PackPatterns` section | V2-ONLY: added 2026-10-21 for positional tuple patterns over open packs (a method's value pack, a pack field and switch arms, at matching and other widths) and a narrowed pack's elements in type position; captured from v2 and read against the program by hand. |
| `VariadicSpecialization`, `PackLinks` | V2-ONLY: added 2026-12-28 for MIST-4741. The section iterates populated and empty type arrays, opens a wrapped element and follows two links through both a fixed pack and a spread whose tail becomes empty. Written by hand and matched by v2. |
| `SizedSequencePatterns` | Written 2026-10-03, after classic was retired. V2-ONLY additions for MIST-4742 on 2026-12-28. A list match reads length, first item, slice and last item in order. A failed first item stops the reads and two tuple arms share one length read. Written by hand and matched by the standard pipeline. |
| `ResourceTransfer` | Written 2026-10-11, after classic was retired. |
| `ResourceTransfer`, `SelectedResources` | V2-ONLY: added 2026-12-28 for MIST-4739. Only present resources and active union members release. A switch passes an existing or fresh token after the last argument runs, leaving the caller responsible for the unselected token. Worked out by hand and matched by v2. |
| `ClrCallContracts` | Written 2026-10-11, after classic was retired. |
| `ClosedOperators` | Written 2026-10-13, after classic was retired. |
| `SliceableTypes` | Written 2026-10-14, after classic was retired. V2-ONLY additions for MIST-4742 on 2026-12-28. A stored range slices CLR memory between the lengths given by a literal and an open range. Written by hand and matched by the standard pipeline. |
| `GenericSelfReceivers` | Written 2026-10-15, after classic was retired. |
| `TypeReflection`, `SourceGeneration`, `TextCapabilities` | V2-only output checked against the reflection calls, generated return value and text operations. |
| `NumericArrays` | V2-ONLY: numeric and array capability contracts, including union and optional search results, added after classic was retired; captured from v2 and checked against the program by hand. |
| `TypeValues` | Written 2026-10-22, after classic was retired; banks a declared type and a type parameter named as a `Type` value. V2-ONLY additions for MIST-4744 on 2026-12-28. Two sizes display the same struct names. Only the ordinary type argument appears on the grid. Written by hand and matched by v2. |
| `ClrSlotFilling` | Written 2026-10-30, after classic was retired; banks Mist members filling CLR class slots (`Collection<int>.InsertItem`, `KeyedCollection.GetKeyForItem`, `Attribute.IsDefaultAttribute`, `ToString`, `Exception.Message`) read through the base type. V2-ONLY additions for MIST-4746 on 2026-12-28. One ticket answers both generic comparison and ordinary disposal through CLR interfaces. Worked out by hand and matched by v2. |
| `CompoundAssignment` | Written 2026-11-08, after classic was retired; banks `+=`, `-=`, `*=`, `/=`, `%=` and prefix and postfix `++` and `--`, which classic's grammar did not have, and, added 2026-11-20, `++` and `--` on `byte`, `sbyte` and `ushort` wrapping through their own addition; captured from v2 and read against the program by hand. The V2-ONLY additions for MIST-4745 on 2026-12-28 compare local and field copies across a mutating call and show a property update reaching the original ledger after its variable changes. Worked out by hand and matched by v2. |
| `FlowFacts` | Written 2026-11-10, after classic was retired; banks contracts the compiler proves from what it follows through a body: a relation between two values, a bound over a sequence's length, arithmetic that cannot wrap, a value copied before its source is rewritten, paths that meet, a loop index, a comparison kept in a `bool`, a strict comparison of reals, and, added 2026-11-14, a string learned from a literal, from equality with a matching value, from joined literals and from a regex `is` narrowing; captured from v2 and read against the program by hand. |
| `Ownership`, the ownership-v3 sections | V2-ONLY: rewritten and added 2026-11-28 for ownership-v3 Requirement 17; `StructCopyDemo` (added 2026-11-23 for MIST-1695) was removed 2026-11-26 because an ordinary struct can no longer hold an owned field. `ExchangeDemos.mist` holds the new demonstrations: `PartialMoveDemo` takes a field with `:=` (its default is left behind), clones its sibling and refills it with `=:`; `FieldLendingDemo` freezes one field of an owned local while its sibling is written; `SlotBorrowDemo` lends a local and a field as `borrowed ref` (Requirement 7's `Rotate`) and re-tests an optional the callee emptied after its narrowing was forgotten; `ExchangeDemo` runs Requirement 8's `Stack` (take and swap), swaps two locals, and replaces a linear field with the result used and with it dropped at the end of its statement, before the statement that follows it prints; `PatternDemo` leases with `x is T name` and moves with `x is owned T name`. The `[move]`, `[this-tier]` and `[iclonable]` lines for inferred locals are relabelled from `owned-to-unrestricted` and `shared`. Captured from v2 and checked against the program by hand. |
| `Ownership`, `GarageDemo` | V2-ONLY: added 2026-12-28 for MIST-4739. A car keeps its motor through mutation and handoff. A linear garage releases both motors on either constructor path. A swap keeps its original field while the index changes the holder. Worked out by hand and matched by v2. |
| `AutomaticClone` | V2-ONLY: written 2026-11-22 for MIST-1609, after classic was retired; banks the derived `Clone()` of ownership-v2 Requirement 8 as ownership-v3 Requirement 6 keeps it: an implicit clone from a borrowed parameter, its inferred local relabelled `source` 2026-11-28 (the clones from a shared local and a plain parameter were removed 2026-11-26, since ownership-v3 leaves no shared source of an owned type), an owned graph (owned field, nested owned type, owned struct holding an owned object, optional field, generic instantiations constrained `owned`) copied with nothing shared, a `Dog` held as an `Animal` copied as a `Dog`, an explicit `Clone()`, a linear type with `Drop()` cloned and each copy released, and a generic copy with an inferred-only type argument whose original is mutated afterwards; captured from v2 and read against the program by hand. |
| `AutomaticClone`, `CallCopies` | V2-ONLY: added 2026-12-28 for MIST-4739. Calls and constructors copy after the written arguments run. A getter and a property pattern change the source, and a callee mutates a nested copy independently. Worked out by hand and matched by v2. |
| `SubstructuralFieldDiscipline`, sections 10–12 | V2-ONLY: the same linear generic owner accepts an affine and a linear token under its affine constraint. Section 11 stores a concrete relevant token. Output captured from the standard compiler. |
| `ExplicitClosingImplementations` | V2-ONLY: written 2026-12-09 for MIST-2353, after classic was retired; banks members qualified by one closing of an abstract (`int Sized<1>.Size()`): each closing of a generic and of a literal dependent abstract answered by its own member, a default left to the closing nothing else fills, a call on the class and a method value reaching the only qualified answer, a plain member beside a qualified one, a generic class qualifying by its own parameter, qualified properties, and a struct keeping what its qualified member writes; captured from v2 and read against the program by hand. The MIST-4740 additions of 2026-12-28 were worked out by hand and matched by v2. A default updates a qualified struct property. One abstract view keeps two ticks and two closings supply their own default sizes. |
| `LendableComposites` | V2-ONLY: written 2026-12-13 for MIST-2740, after classic was retired; banks ownership-v3 Requirements 4.4 and 7.1 for a Lendable_Composite: a `borrowed Gauge?` whose callee's write reaches the lender, a `Gauge` lent to a `borrowed Gauge \| Meter` parameter by a valued call, by a statement, beside an earlier argument that writes the lender first and by a call that returns a reference, a `borrowed (Gauge, List<int>)`, and beside them a `Gauge \| Box` with no keyword passed as a copy, held in a `List` and in a field of an ordinary class; captured from v2 and read against the program by hand. |
| `LendableComposites`, `GaugeLoans` | V2-ONLY: added 2026-12-28 for MIST-4739. The lender sees writes through abstract, optional, union, self and forwarded loans. A field stays with its original panel across reassignment, and a generic loan accepts both a class and a struct. Worked out by hand and matched by v2. |
| `RuntimeDependentValues` | V2-ONLY: written 2026-12-11 for runtime-dependent-values step 8f, after classic was retired; banks ten sections of programs the revised requirements accept under the refinement meaning: arrays sized by a refined value and by a constant local (Requirements 1, 4), a closing that fits by refinement and narrows under a condition (2, 3), a name and a dotted path in a slot (5), the slot read through a `Ring<unknown>` (7), a relation through a dependent parameter and an `int[n]` return (8), tests against a capture and `unknown` (9), static storage by value (10), an abstract implemented at two values (11), and closings kept in a `List` and stamped into an array (8e); and section 10, `Domains`, added the same day for stage 5: a readonly stampable struct `Point` as the domain of `Marker` and `PointCounter`, read through the slot, two closings over one unchanged variable passed to `Combine`, a closing of another variable fitting `Marker<p>` by refinement, and static storage keyed by the struct's value (6); captured from v2 and checked against the program by hand. Sections 11–17 were added 2026-12-12 for MIST-2700. They exercise literal, captured, refined and forwarded closings through values, containers, patterns, signatures, ownership operations, inheritance and unions. The 2026-12-12 review additions exercise signed and unsigned native integer array lengths, a typed `with` capture, boxed tuple copying at foreach entry with a populated and an unfilled slot, selection of either destination at a coalesced dependent call, and widening unions whose active member holds a pure delegate directly or in a tuple. Further additions on 2026-12-12 exercise derived conversions at initializers, index keys, loop bindings and calls, aliased nested heap and stack storage, copies of narrowed boxed optionals, nullable value access in async expressions and lambdas, named stampable refinements carried by guards, both tuple switch arms, exact receiver slots and inherited abstract defaults. The last 2026-12-12 additions exercise array and span length tests, overload selection after C# erases slots, derived conversions at storage and return sites, inherited struct defaults and nested witnesses, ordered and hoisted captures, dependent tuple constructor and field entries, and sibling abstract and specialized struct union patterns. After the routed-call delivery, the sample also reads mutations through an awaited receiver and ref argument, a ref result, and contextual arguments. A conditional call reads its capture only on the present path. The final 2026-12-12 additions observe array argument payloads, same-named ancestors in different namespaces and arities, one evaluation of a regular return-length argument, ordered body-site and method-group captures, witnessed heap and stack elements, constructor and static witnesses, routed argument order and location changes, and exchange through captured static locations. After MIST-2660, the sample also infers a slot from a creation, a call result, an array element and a member read, including across await, in lambdas and under conditional access. After MIST-2604 and MIST-2642, the sample forwards slots proved by guards, enclosing relations, ordinary and dependent parameter bounds, and named refinements into local signatures, nested bodies and member writes. The 2026-12-12 rework adds capture-written array factories in section 12 and, in section 16, routed ref arguments before a unit call and await, stamped static fields and auto-properties, and a closing witness read by an operator through its operand. The added lines were captured from v2 and checked against their programs by hand. MIST-2672 corrected the three narrowed optional output lines for the direct await, async lambda and async lift on 2026-12-12. The foreach copy demo now mutates the array element and reads the separate readonly iteration copy, and its two output lines were captured from v2 and checked by hand. V2-ONLY additions for MIST-4742 on 2026-12-28. ClosingStorage compares struct snapshots with class aliases, restores private state, encodes captured sizes and tests boxed slots. ClosingConstruction selects a value over a private type, reads initialized fields, keys statics by two values and traces slot evaluation. ArrayReplacements compares inferred and actual lengths around writes. Written by hand and matched by the standard pipeline. |
| `BitwiseOperators` | V2-ONLY: written 2026-12-24 for MIST-4393; whole-number bitwise and shift operators, width-preserving byte changes, bounded results, enum constants, exact patterns and trailing catch-all arms; captured from the standard pipeline and checked against the program by hand. |
| `ClrFlags` | V2-ONLY: written 2026-12-22 for MIST-3418, after classic was retired; banks flags-enums Requirements 2 to 11 over the .NET flags enums `FileAttributes`, `FileAccess`, `NumberStyles` and `AttributeTargets`: values built from array literals in each expected position, literals that stay arrays, a flag read and changed with brackets, the order of a change through a property and across an `await`, `foreach` over the flags that are on, equality, text, `is`, `switch`, conversion to and from a number, a flag no member names, and attribute arguments. It opens no file and formats alike in every culture; captured from v2 and checked against the program by hand. V2-ONLY additions for MIST-4744 on 2026-12-28. A bitwise mask distinguishes containment from an exact pattern. Iteration skips bit 8 and removing the named bits leaves it intact. Written by hand and matched by v2. |
| `EnumObjects` | V2-ONLY: written 2026-12-24 for MIST-4394, after classic was retired; banks what .NET does with an enum stored in place: a JSON round trip of an optional, a string-backed, a class-backed and a no-default enum, members given equal values, which are told apart by name, the overload an optional enum selects, `Interlocked` on an enum, an optional enum, a type parameter and an `Object`, and `==`, `is` and `switch` on an `Object` that holds one; captured from v2 and checked against the program by hand. The compiler that stored an enum as an object prints the same, but for `[Active]`, which it printed as `[1]`, the class-backed line, which was `False`, the `again` lines, which held no member, and the `overload` line, where it ran the `int` overload and threw on the absent one. V2-ONLY additions for MIST-4744 on 2026-12-28. Computed scores keep separate names, compare equal and resolve a tied lookup in declaration order. The evaluation trace, point lookup and boxed comparisons check initialization and identity. Written by hand and matched by v2. |
| `EnumTypeArguments` | V2-ONLY: written 2026-12-24 for MIST-4412, after classic was retired; banks a Mist enum as the type argument of a parameter bounded by `System.Enum`: `Enum.IsDefined`, `GetName`, `GetNames`, `GetValues` and `JsonStringEnumConverter` for an enum with its default at 0, one with it elsewhere, one with none, one with written numbers over `long` and one nested in a generic, a Mist `where T : Enum`, and which of two overloads a Mist enum takes; captured from v2 and checked against the program by hand. |
| `SubstructuralFieldDiscipline`, section 16 | V2-ONLY: restored 2026-11-28 for ownership-v3 Requirement 9.5: `LinearValueTaskHolder<T>` (`where T : owned`) takes its `ValueTask<T>?` field with `:=` before awaiting it; the other sections keep their numbers, so the gaps the removed sections left stay; captured from v2 and read against the program by hand. |
| `AsyncDropChaining`, section 8 | V2-ONLY: added 2026-12-24 for MIST-4401, after classic was retired; banks an automatic cleanup whose `Drop` returns its own type twelve times in a row; written from the program by hand and matched by v2. |
| `AsyncDropChaining`, `ReturnCleanup` | V2-ONLY: added 2026-12-28 for MIST-4739. A task returned by Drop finishes before either caller resumes. A captured sum records two calls that leave tasks to finish at return. Worked out by hand and matched by v2. |
| `NestedScoping`, sections 2–4, 6–8, 10, 14 and 15 | V2-ONLY: rewritten 2026-11-15 to call through each nested type (a struct's fields, abstract-type slots filled by a nested class, nested classes in a struct and in abstract types, a generic parent's type parameter, fully qualified and outside-the-parent names) instead of printing fixed text; captured from v2 and read against the program by hand. |
| `StructuredContext`, `TokenScope` | V2-ONLY addition for MIST-4743 on 2026-12-28. A borrowed linear token shadows an owned one, survives its loan and drops after the restored token on return. Written by hand and matched by v2. |
| `StructuredContext`, section 20 | V2-ONLY: added 2026-10-21 for MIST-168; gated overlapping task contexts and parent restoration, captured from v2 and checked against the program by hand. |
| `StructuredContext`, section 19 | Added 2026-10-11, after classic was retired; classic erased a generic clause's key to its CLR type. |
| `Variadics`, `RefinementTypes`, `DropSemantics`, `DelegateFuncConversion`, `OptionalDefaultability`, `DefaultKeyword` and `VoidType` (`HoistingDemo`), the sections added 2026-10-12 | Bank the claims of the retired compile-and-run tests; captured from v2 and read against the programs by hand. |
| `DropSemantics`, section 13 | V2-ONLY: added 2026-12-25 for MIST-4507, after classic was retired; banks `Any` over a CLR and a `Standard.List` leaving the relevant elements they hold open, a value handed to the same predicate and elements made on demand released once, and a query staying an expression tree, also where it passes on a field its holder keeps or a nested `Any` passes on an element its list keeps; written from the program by hand and matched by v2. |
| `DropSemantics`, section 14 | V2-ONLY: added 2026-12-25 for MIST-4460 and MIST-4461, after classic was retired; banks a `T : relevant` parameter and an indexer each releasing once what they are handed (fresh, or taken from a field or automatic property with `=:`), leaving a plain read to its slot, a compound assignment ending its index once, and a setter that is never entered leaving the release to its caller; written from the program by hand and matched by v2. |
| `DropSemantics`, `Construction` | V2-ONLY: added 2026-12-28 for MIST-4739. The trace distinguishes first stores from replacements in locals, parameters, fields and setters. It follows delegated arguments, early returns, handoff and the release of the first port before a constructor failure reaches its caller. Worked out by hand and matched by v2. |
| `Variadics` (`emptyPackChain`), the section added 2026-10-15 | Classic never ran an omitted chain to a pack-only base closed empty; captured from v2 and read against the program by hand. |
| `Variadics`, `ParamsCalls` and `PackSuffix` | V2-ONLY: added 2026-12-28 for MIST-4736. Method calls convert one batch or a whole array, target a literal to bytes, invoke two method groups after inference and unwrap an array from a Result. A trailing ref records pack widths zero, one and two with ordinary and context arguments. Written by hand and matched by v2. |
| `Variadics`, `PackValues` | V2-ONLY: added 2026-12-28 for MIST-4741. A projected write reaches the whole pack. Call counts distinguish deconstruction and spreads of ordinary and union pairs. A returned ref after an empty pack follows a later write. Written by hand and matched by v2. |
| `DefaultKeyword` (custom setter), the section added 2026-10-15 | Banks a default writing backing storage past a bodied setter, written after classic was retired; captured from v2 and read against the program by hand. |
| `FirstClassFunctions`, `BoundFunctions` | V2-ONLY addition for MIST-4743 on 2026-12-28. Two bound methods retain the original object, a lambda sees a struct mutation, and static, recursive, async and generic calls run alongside immediate and waiting functions of the same type. Written by hand and matched by v2. |
| `StructuredConcurrency`, `WaitingCalls` | V2-ONLY addition for MIST-4743 on 2026-12-28. Argument and receiver updates across waits, waiting getters and construction, abstract and mapped calls, a direct and a CLR callback, captured and unknown results and a switch returning either task. Written by hand and matched by v2. |
| `DefiniteAssignment`, `JoinedPoint` | V2-ONLY: added 2026-12-28 for MIST-4739. Both branches return a point after assigning it as a whole or field by field. Worked out by hand and matched by v2. |
| `FirstClassFunctions`, `CallableInference`, `StructuredConcurrency`, `Primitives` and `StructInheritance`, the sections added 2026-10-20 | Bank MIST-1022's expression lowerings (a discarded lambda value, void lambdas and groups at an inferred-void result, an awaited async void value, wrapping constant arithmetic, a brace in interpolated text, a base-struct operator on derived operands), written after classic was retired; captured from v2 and read against the programs by hand. |
| `PackedTypes` | MIST-4395's packed-struct and packed-group examples, with MIST-4396's packed-enum section added 2026-12-25; written after classic was retired, captured from the standard pipeline and checked against each field update, flag mask, iteration and protocol value by hand. V2-ONLY additions for MIST-4742 on 2026-12-28. A two-byte reading preserves a signed three-bit change and a count that spans both bytes. An invalid signed code and an excess bit each decode to absence. Written by hand and matched by the standard pipeline. |

`OptionalTypeParameters` is not V2-ONLY: its existing sample lines were cross-checked against
classic even though it is composed only into `AllFeaturesV2`. Nor is the old
`EnumReadonlyRestriction` divergence an accepted exception: printing `TopLeft` for every
value-equal `Corner` variant was a defect and was corrected. The baseline prints each
variant's own name.

## Rule 1: Never Delete or Modify Working Code in Other Samples

When implementing a new feature causes a pre-existing sample or test to fail, you MUST fix the root cause in the NEW code — never delete or modify the previously-working code in the other sample.

The ONLY permitted modification to other sample apps is adding a sample to the orchestrator, `samples/AllFeaturesV2`: its reference in `samples/AllFeaturesV2/mist.toml`, its `RunDemo()` call in `samples/AllFeaturesV2/Program.mist`, and its output lines in `samples/__baselines__/AllFeaturesV2.out`. This is how progress is recorded (see the testing philosophy, `.claude/skills/testing-philosophy/SKILL.md`, Tier 6).

No other changes to any other sample are allowed, except a change declared and reviewed under Rule 6.

**Forbidden:**
- Removing lines from other samples because the emitter broke them
- Commenting out previously-working code in unrelated samples
- Updating baselines to accept degraded output from other samples
- Modifying ANY file under `samples/` other than the new feature's own directory and the orchestrator (`AllFeaturesV2`)

**Required:**
- Diagnose WHY the new feature broke the existing sample
- Fix the bug in the compiler/emitter that caused the regression
- If the bug cannot be fixed within the current task scope, stop and ask the user
- Never touch other samples — the fix must be in the compiler code, not in the victim sample

## Rule 2: Samples Must Actually Exercise the Feature, Not Just Declare It

Every sample MUST prove the feature works end-to-end by **using** it in a meaningful way that would fail if the feature were broken. Declaring a type with the new syntax and printing a hardcoded string is NOT exercising the feature.

**Bad — declares but never uses:**
```mist
class FixedBuffer<Size:int> {
    public string Describe() { return "FixedBuffer"; }  // Size is never used
}
```

**Good — actually exercises the feature:**
```mist
class FixedBuffer<Size:int> {
    public static int GetSize() { return Size; }
}

// Proves the dependent value is accessible and correct:
Console.WriteLine($"FixedBuffer<5>.Size = {FixedBuffer<5>.Size}");

// Proves type identity — passing a FixedBuffer<5> where one is expected:
public static void AcceptBuffer(FixedBuffer<5> buf) { ... }
var b = new FixedBuffer<5>();
AcceptBuffer(b);  // compiles — same dependent value
```

### What "exercising" means concretely:

1. **Use the feature's value** — if the feature introduces a value (like a dependent type parameter), read it, print it, pass it around. Don't just declare it and ignore it.
2. **Prove type safety** — if the feature creates distinct types (like `FixedBuffer<5>` ≠ `FixedBuffer<6>`), demonstrate that the correct type is accepted. A sample cannot show a mismatch being caught (Rule 4).
3. **Call through the feature** — if the feature generates properties/methods, call them and print their results.
4. **Pass values through functions** — show that a function accepting the feature's type works when given the right argument.
5. **Chain features** — show the feature interacting with other language features (inheritance, pattern matching, generics, etc.) in ways that would break if the implementation were wrong.

### The "would it still pass if the feature were deleted?" test:

For every line in the sample, ask: "Would this line still compile and produce the same output if I removed the feature implementation?" If yes, the line is not exercising the feature — it's just decoration.

## Rule 3: If a Feature Aspect Cannot Be Demonstrated, Say Why

If a specific aspect of the feature cannot be exercised in the sample due to a known compiler limitation:

1. Add a comment explaining the limitation
2. Show the code that WOULD exercise it (commented out)
3. But the REST of the sample must still fully exercise everything that DOES work
4. Report the limitation to the user — do not silently skip it

## Rule 4: Samples Are System Tests

A sample is Tier 5, and through `AllFeaturesV2` Tier 6, in the testing philosophy (`.claude/skills/testing-philosophy/SKILL.md`). It proves that a valid program compiles and prints the right output, so it should fail to compile or produce wrong output if:
- The parser doesn't recognize the syntax
- The program model doesn't register the types correctly
- The emitter doesn't generate correct code

It cannot prove a refusal. Every sample is a valid program, so a checker that enforces nothing passes it. What a rule refuses is proven at Tier 1–2 beside the rule, never with a sample or a program compiled to fail.

A sample that compiles and prints correct output regardless of whether the feature is implemented correctly is worthless.

## Rule 5: Samples Must Build With Zero Warnings and Zero Info Diagnostics

All samples under `samples/` MUST compile with zero errors, zero warnings, AND zero informational diagnostics (e.g., `info MISTnnnn` messages). Treat any diagnostic output from the Mist compiler as a defect.

If a sample triggers a diagnostic:
1. Determine whether the sample code is wrong or the compiler diagnostic is wrong.
2. If the sample is using a pattern that should be valid without diagnostics, fix the compiler — do not suppress or ignore the diagnostic.
3. If the sample genuinely has redundant or suboptimal code, fix the sample.

After any change to samples or to analyzer/diagnostic code, verify by building the affected sample AND `samples/AllFeaturesV2` and confirming zero diagnostic output.

## Rule 6: Every Change to Banked Output Is Declared, Justified and Reviewed

Banked output is the lines of `samples/__baselines__/AllFeaturesV2.out`, the sample sources
that print them, and the list of samples the orchestrator runs.

**Prefer adding.** New behaviour goes in new lines. An existing line is changed or removed
only when it was wrong, or when a decision changed what the program should do. The compiler
printing something else is never the reason; that is Rule 1.

**Declare it.** A task that touches banked output puts a banking statement in its report. It
lists every line added, changed and removed, and gives for each:

- **added:** the line, the source that prints it, why the program prints that, and what the
  compiler did with that source before this change;
- **changed:** the old line, the new line, why the old one was wrong or which decision retired
  it, and why the new one is right;
- **removed:** the line, and why nothing should print it any more.

A decision is cited by the owner's words or by the spec requirement. A task number is not a
justification. A changed sample source, and a sample added to or taken out of the
orchestrator, are declared the same way. Expected output is worked out from the program; the
run is the check on it.

**Review it.** A change to banked output reaches `main` only after review by someone who did
not write it. In Carbonek that is the project's Implement, Review, Deliver workflow. The
reviewer tries to show the change is not a net gain, and passes it only on failing to:

- works out each expected line from the program before reading the captured output;
- for every changed or removed line, looks for the regression it could be hiding, and says
  what observation was lost;
- applies Rule 2 to every added line, using what the compiler did before the change: a line
  that printed the same before proves nothing about this change;
- refuses any difference under `samples/` that the statement does not list.

The provenance table at the top of this file records what was banked and when. It is not the
justification.
