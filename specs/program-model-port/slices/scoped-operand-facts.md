# Scoped operand facts

StatementBinder declares locals and learns guards. OperatorBinder reads both domains before typing arithmetic. IntegerOperandValue also reads local facts and LambdaReadings enumerates held decimal sets. This is the conservative binding subset of flow-sensitive refinement requirements 2–4 and 7. It adds no analysis rules.

## Contracts before implementation

ScopedOperandFacts borrows one IOperandSite per call. Its context and starting scope can differ, for instance when learning in a child. IFailureValue carries the original expression, IAliasName the local, IAliasBody the body. Sets cross as opaque objects. Only the adapter knows the concrete types. No source out parameter, record or record copy occurs here. The three BindingFacts stores keep their trial overlays. Dictionary out results become optional reads. Keys use body.Identity and the local object, or just the local for Int128 constants. Name membership only vetoes mutable reads and writes.

| Mist signature | Order, ownership and failure |
|---|---|
| bool Mutable(bool reference, IReadOnlySet<string> assigned, string name) | Ref short circuits the ordinal name scan result. |
| object FactFor(IOperandSite site, IAliasName local) | Mutable means Everything. Intersect immutable sets from the first enclosing body outward, stopping before the first Everything. Skip non-body scopes. |
| object Integer(IOperandSite site, IFailureValue operand) | Intersect a signed-range exact value, declared set and local facts in order. Wider constants remain available separately. |
| object DecimalValues(IOperandSite site, IFailureValue operand) | Peel intrinsic numeric conversions to decimal. Integral values use exact or Everything. Otherwise start with declared or Everything, intersect literal and stable local sets, then try intrinsic or unselected binary calculation left first. Missing inputs or failed arithmetic leave prior facts intact. |
| IAliasBody? FirstBody(IOperandSite site) | DecimalOperandFacts.Held remains a lazy iterator for LambdaReadings. Start on first MoveNext, advance via Enclosing after each yield and read each store live. DecimalValues folds directly over the same bodies without materializing a list. Everything is no barrier here. |
| void Declared(IOperandSite site, IAliasName local, IFailureValue? initializer) and DeclareDecimal with the same parameters | Attempt decimal store first. For a stable initialized local store integer facts before probing exact again and storing even a wide constant. No initializer gives no writes. |
| void Learn(IOperandSite site, IFailureValue condition, bool holds) | True conjunction recurses left then right. Reject user comparisons. Negate polarity for !=. Try left local with signed right bound then the mirror on failure. Independently prefer the left decimal subject even when its bound fails. |
| void NarrowDecimal(IOperandSite site, IAliasName local, OperatorKind kind, IFailureValue bound, bool holds) | After integer narrowing, require a stable decimal and exact bound. Complement on false and intersect existing facts. Integer recording replaces Everything. Neither domain reports diagnostics or changes anchors. |

## Bridges and cost

OperandFacts.cs keeps syntax scans until syntax consumers move and DecimalOperandFacts.cs keeps the deferred iterator until Mist can expose equivalent lazy traversal. Both forwarding surfaces go when callers use Mist directly. OperandSite.cs goes when construction entities, stores and refinement primitives are accessible in Mist. ScopedOperandFacts.ProgramModelSeed.cs goes when bootstrap uses the Mist library by default.

A Release .NET 10 arm64 scratch probe over Debug binaries uses GC.GetAllocatedBytesForCurrentThread over 100,000 calls after 10,000 warmups. Two nested bodies, one inner decimal local initialized to 2m. Rounded bytes per call on 78ac2d3da were 0 for FactFor, 2448 for decimal For, 104 for full Held enumeration and 4416 for repeated declaration.

With the seed the same operations allocate 32, 2376, 136 and 4448 bytes respectively. The site costs 32 bytes. Folding directly saves the 104-byte iterator on this decimal read. The retained iterator still reads live facts. LiteralValue is an existing value-equality record constructed by numeric primitives and never copied by this slice.

ScopedOperandFactsTests checks assembly selection and comparison admission at Tier 1 and the store and expression chains at Tier 2. ArithmeticBindingTests exercises the binder consumers. Both configurations use the same OperandSite and exclude the other implementation of ScopedOperandFacts.
