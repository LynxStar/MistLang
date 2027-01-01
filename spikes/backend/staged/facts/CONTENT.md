# Content on a flow step

## Contract

The graph answers **when the site is reached**. Its content answers **what happens there**.
Keep [calls](CALLS.md), [arguments](ARGUMENTS.md), [writes](WRITES.md) and
[places](PLACES.md) together by referring to the same occurrences. An occurrence is
relative to its step, so two uses of one declaration and two visits to a loop stay distinct.

* A step has zero or more ordered local actions. Each names its bound site, role,
  input occurrences and any local condition (presence, normal completion, a successful
  prefix, first demand, iteration or deferred activation). A child evaluation is a
  reference to that evaluation. It must never request a second run of a child.
* A member action identifies the selected declaration or accessor, substitution and
  receiver (absent, self, expression, new instance, enumerator or subject projection).
  Distinguish slot dispatch, a known implementation, an indirect invocation, and a
  primitive with no member. Keep the path to a projected receiver even across a copy.
  Function creation captures a receiver. Its target runs on activation.
* Each call owns its input sequence. Preserve actual, source index, formal identity
  and ordinal, pack position, bound destination, written marker, declared convention
  and effective transport (value, writable, readonly, output, borrowed storage,
  clone or still open). A formal maps back to zero or more rows. A suffix counts
  from the end. Empty spreads evaluate without supplying a slot. Omitted defaults
  supply a slot without evaluating source. Context, captures and generated offsets
  have independent roles. Preserve the converted expression and its source.
* A write names destination, operation, incoming occurrence, old read if needed,
  peer for exchange, result choice and condition. Differentiate ref binding from
  writing through the binding, exposure from a definite store, and setting from
  writing through a returned reference.
* A place names its typed root, ordered projections, acquisition (direct, accessor,
  returned address or copy), alternatives and evaluated parts. A computed value
  can root a projection. Recovery and absence are explicit. A binding has both
  a subject path and its own destination.

These are plain data. The boundary is the call and its declared convention.
Purity, writes promised by a body, alias proofs, waits, safety, lifetime obligations
and diagnostic decisions remain consumers or inputs from other analyses. For example
a drop due on an exit comes from ownership. The selected drop is a member action.
Its protection by a flag and the shape of finally blocks belong to lowering.

## Access and compatibility

In ProgramAnalysis/Flow a body view indexes the existing graph by bound identity
and step kind. Ask a step for its content in that view. Cache by site and kind
where local answers coincide on multiple paths. The surrounding block, edges,
Holds and existing step fields still distinguish the paths. Look up associated
sites through the same view, including constructor clauses outside the block,
nested graphs and synthesized roots. For a switch, the view also owns the
observation identities shared across its arms. The staged facts interface
keeps the view and its queries private. Stages read the returned
`Mist.ProgramAnalysis.Content` data directly under [rule 4](../STAGES.md).

No field participates in step equality, no step is inserted, and no successor
changes. Existing readers need never request a view. For example a Run on a
discarded property still exists. Its read sequence is empty. For new, Run
is the constructor and Evaluate completes the expression after its entries.
For a compound assignment separate the early read from the late operator and
store. Never charge an accessor to both a parent and an evaluated child.

## Order and frequency

FlowGraphBuilder.Expression, CallArguments, Pattern, All and Switch already
sequence children, split skipped paths, run arms before guards and select
results. They do not describe all the events between those points. Count by
**local recipe**, once per family regardless of arity or number of visits.
There are eight order refinements in the two inventories.

| Family | Order missing from a bare list of child evaluations |
| --- | --- |
| Call (including indirect, caught, constructor and delegation) | Receiver or callable, stated captures, source inputs with conversions and dependent reads at their input, then transfers in slot order including inserted copies, then invocation. Only invocation is caught. A copied argument's child marks its source position, the transfer owns the copy. |
| Operator or conversion | Read operands with their slot conversions, transfer, invoke selected member. A primitive has no dispatch. |
| Access and update | Save holder and indices, get or acquire ref, operate, convert back, set unless storing through the ref. Exchange saves both reads. |
| Counted index | Count when needed, derive offset or slice, invoke accessor or repeated element operation. |
| Pattern | Presence or type before projections, length before demanded elements, first demand per shared path and tuple position. Guard failure preserves observations. A bare rest needs no length. |
| Construction and initialization | Choose default, chain, then ordered entry effects on one receiver. |
| Iteration | Get enumerator once, move repeatedly, current on success, dispose on exit where selected. |
| Implicit callbacks | Formatting per hole, structural comparison per reached component, derived copies in field order, each on its projected receiver. |

One node may use several recipes. Failure skips the remaining actions on that
path. Read and transfer can be separated by referring to the same input number.
The consumer chooses whether it needs storage for the saved result. Neither
storage representation nor temporary names enter the answer.

## Open and closed readings

The graph remains the one for the written body. Use identity substitution for
the open view. A second view accepts a type substitution and receiver context
for one reading. Apply it to the binder's targets, expand known pack regions,
retain the original formal, reselect a constrained slot against the receiver
and classify lending and ending on the substituted type. Preserve unknown
regions and dynamic slots where selection is still open. A writer's slot
bindings are declaration facts supplied to selection. A monomorphization queue,
choice to share code, and method keys never enter analysis. No closed reading
mutates an open one.

## Destination of all 91 questions

IDs refer to [FACTS.md](../FACTS.md), including its 17 T rows. This is the
design boundary. FACTS records current implementation. **Keep** preserves
an existing provider, **provisional** needs an answer beyond local content,
and **lowering** uses information introduced during emission. Mixed rows
name the split explicitly.

| IDs | Destination and reason |
| --- | --- |
| A01, A02, A03 | Keep entry, override and traversal providers. These describe declarations or whole bodies. |
| A04, A05, A06, A07, A08, A09 | Keep lifetime, owner and loan analyses. They supply obligations across steps. |
| A10, A11 | Keep type discipline and ownership classification as inputs. |
| A12, A13, A14, A15, A16, A17, A18, A19, A20 | Keep lifetime plan for state at sites. Write and transfer actions identify sites. |
| A21, A22 | Keep storage and synthesis providers for implicit member selection. |
| A23 | Call action identifies explicit wait and operand via the shared model helper. |
| P01, P02, P03, P04 | Provisional declaration inheritance, precedence, slot table and writer. These span types. |
| P05 | Member selection with receiver and writer bindings. Key construction is lowering. |
| P06, P07, P08, P09 | Input and receiver conventions. Encoding a location in a signature is lowering. |
| P10, P11 | Place acquisition and fixed parts. Settlement of introduced locals is lowering. |
| P12, P13 | Storage endpoint and getter selection on the access. |
| P14, P15 | Pattern observation identity and repeated paths. |
| P16, P17, P18, P19 | Provisional dependent domains and transport across declarations. Layout is lowering. |
| P20 | Input identity for capture at the read. |
| P21, P22 | Provisional carrier and constant knowledge across types. |
| P23, P24, P25 | Provisional conversion and test relations. An input records the selected conversion. |
| P26, P27 | Lowering for introduced captures and exceptional edges in generated operations. |
| P28, P29, P30, P31, P32 | Provisional loan scope and closed ownership classification across lifetimes. |
| P33 | Member action given a release obligation. |
| P34, P35, P36, P37, P38, P39, P40, P41, P42 | Provisional transitive drop and construction duties. They depend on more than the local operation. |
| P43 | Write destination plus lifetime tracking. |
| P44 | Lowering of constructor flag handover. |
| P45, P46, P47, P48 | Provisional closed lifetime plan and whole-body loan queries. |
| P49, P50, P51 | Provisional wait fixed point and use of its results. |
| T01, T02 | Input actions and graph conditional edges. Allocation representation is lowering. |
| T03 | Member and input actions, transfer and catch boundary. |
| T04, T05 | Place and guarded selection, materialization is lowering. |
| T06 | Input capture points and initialization writes. Carrier layout is lowering. |
| T07 | Write recipe and peer places. |
| T08 | Write conditions plus provisional lifetime policy on failure. |
| T09 | Graph edges and iteration actions, provisional loan boundaries. |
| T10 | Pattern demands, observations and graph guard edges. |
| T11 | Binding paths and graph success edges, provisional narrowing proofs. |
| T12, T13 | Construction actions and writes, provisional failed-construction duties. |
| T14 | Provisional lifetime schedule across exits. Cleanup nesting is lowering. |
| T15 | Release member actions plus provisional transitive cleanup schedule. |
| T16 | Receiver capture and deferred invocation actions, nested graphs and provisional wait propagation. |
| T17 | Provisional exceptional flow and ownership state, generated operations checked in lowering. |
