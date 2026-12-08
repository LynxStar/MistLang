# Ownership check report mappings

The site numbers are the original lines in `OwnershipReports.cs` from section 2.4 of the switch plan. The check still makes the same uses and refusals. The reporter gets the selected operation and its facts from the use, row, flow step and enclosing declaration.

| Site | Diagnostic and slots in schema order | Source of the facts | First ownership-v3 implementation and choice |
| --- | --- | --- | --- |
| 114 | MIST0620 `contextType, consumer, holder, available, required` | `ContextArguments` supplies the context type, reached member or async block, and installed place. The walk supplies the refused holder and operation. | No exact report. MIST0230 describes lending to a parameter. MIST0229 describes an outstanding lease. This holder can refuse before any lease exists. |
| 126 | MIST0231 `member, required, receiver, available` | `Receive` puts the called declaration on the receiver use. The use and its refusal supply the place and tiers. | MIST0231 for the receiver of a call. A consuming call on an installed value or its pattern alias uses MIST0479. The missing-member guard is unreachable for a holder refusal. |
| 148 | MIST0618 `action, place, scope, available, required` | The refusal supplies the effective holder, operation and place. The checked body supplies the enclosing member. | MIST0232 requires a written level. An accessor or a member with a default receiver level need not declare one. A written level uses MIST0232. Otherwise a parameter lend uses MIST0230, and MIST0618 describes the remaining receiver operations. |
| 154, direct throw | MIST0617 `available, place, required, binding` | `Bound` and `Binding` attach the local or pattern binding to the lend. Its lifetime remains in `Until`. | The former MIST0230 accepted locals. The frozen MIST0230 on this branch requires a parameter. |
| 155 | MIST0616 `action, place, available, required` | The use already supplies its action and place. The walk supplies the holder that refused it. | The nearest MIST0230 requires a named parameter. A holder can refuse an installation without lending to any parameter. A write, replacement, exchange or slot lend to a field through a reading lease uses MIST0570. |
| 172 | MIST0508 `action, tier, variable, destination` | `Pass` already carries the parameter. The declaration, store, initializer, construction, conversion and return rows write the destination when constructing the move. | MIST0508. The reporter renders the destination carried by the use, including through wrapped expressions whose immediate parent does not name it. |
| 203 | MIST0486 `value, field` or MIST0621 `value, type, destination` | The store, declaration, return, conversion, construction and call rows supply the source and destination types. Call rows carry the formal's declared type, including fixed parameters following a pack. A specialized extension invocation or initializer `Add` takes this type from the source declaration and keeps the closed parameter for judgment. An expanded params argument uses its element type if that element contains no type parameter. Array literals and anonymous object literals carry the literal's type. `Pass` retains the parameter used for judgment. A ref store follows the alias's bound initializer inside the checked body and carries the resulting storage and its type. A foreach binding supplies the enumerated value's type and role. A receiver supplies the member's receiver type and can explicitly identify implicit `this`. | The first MIST0486 (`OwnedValueShared`) used these three slots. This branch's frozen MIST0486 says “non-owning field” and takes two names. Named field destinations, including fields reached through an alias, use MIST0486. Ordinary locals, parameters, elements and ref results with no visible field use MIST0621, which retains the first implementation's general template. |
| 210 | MIST0509 `kind, name, parameter` or MIST0623 `value, parameter` | `Pass` supplies the argument, selected formal, operand name and reference role. It classifies a field from the bound declaration and containing type, so an owning field reached through a borrowed receiver still carries the owning-field role. The tier of the argument's single place, when available, identifies binding and receiver roles. | MIST0509 describes an owning binding or field passed by bare `ref` or `out`, including `ClrPin(ref holder.Inner)` through a borrowed `holder`. MIST0623 covers other operands, including an owning field through a frozen or readonly-ref lease. Its operand phrase names the field and the lease tier. MIST0606 describes CLR `in`. MIST0614 remains the report for ref-local or ref-result storage aliases. |
| 213 | MIST0615 `member, place` | `Receive` and `Pass` attach the member after testing its declared ref result. The operand supplies the referenced place. | No exact report. The older ref escape was about frame lifetime. |
| 215 | MIST0591 `name, scrutinee, remedy` | The bind step supplies a pattern with its bound local. The optional scrutinee slot stays empty when the refusal does not name one. | MIST0591, with the binding name. |
| 219 | MIST0596 `member, value, type, remedy` or MIST0619 `operation, value, type` | `Receive` supplies the selected member and receiver type. Conditional member access and invocation carry the non-void receiver type recorded at binding. The interpolation and target-supplied list-pattern rows carry their implicit shape and the operand or narrowed scrutinee type. | MIST0596 for a named .NET member. It needs an actual member name. Neither implicit row selects one, so MIST0619 names the operation. |
| 223 | MIST0598 `value, discipline, type, parameter, member` | `Pass` supplies the foreign declaration and parameter. It carries the source argument's type before conversion when that type carries the obligation, including the result type of a coalescing expression or an explicit cast. When the source type does not expose the obligation, it carries the selected operand's type and identifies it as a value the expression can select. | MIST0598 for the same boundary. |
| 226 | MIST0597 `member, type` | `CallOf` supplies the foreign member that yields the owned result, with the selected result type. | MIST0597, including enumeration's `Current`. |
| 230 | MIST0601 `action, task, lender, reading` | Pending-task rows carry a `Lending` value from the use that made the grant or the lookup of a task's existing grant, along with the bound escape action and task name or role. A conversion around a call or constructor-chain argument preserves the pass operation. `reading` is present for context grants. | MIST0601 for the same escape. |
| 233 | MIST0568 `tier, variable, value` | `Declaring` and `Bound` attach the local for both a declaration without an initializer and a lease of a value that has no owner. | MIST0568 for the lease local. |
| 238 | MIST0622 `name, tier` | `Storing` recognizes a lease-name target, carries its holder and points the report at the local reference or `this`. | No exact counterpart. MIST0229 requires an outstanding grant and MIST0570 requires a write through a read-only lease. Requirement 21.9 refuses assignment to the lease name itself. |
| 250 | MIST0269 `discipline, variable, closure, reason` or MIST0624 `value, tier, closure, reason` | `Needed`, `Kept`, `Lifting`, `Naming` and `Capture` carry the captured local, receiver, installed value, temporary receiver or context type. `Naming` records the full path for a single field receiver. When the operand row supplies multiple possible places, `Naming` records that the expression selects the receiver. MIST0624 names that receiver at the selection expression, with the optional tier empty. A function value capturing one local binding uses MIST0269. The optional tier in other MIST0624 cases comes from an installed holder or the body's receiver tier. | MIST0269 names a variable. MIST0624 identifies a context value, an installed value or a receiver by its role, including a receiver held in a field or selected by an expression. |
| 279 | MIST0269 `discipline, variable, closure, reason` or MIST0624 `value, tier, closure, reason` | The flow step names the lambda, local function, function value, async block or async operand. It still names that construct when the report points at an operand inside it, including a receiver selection such as `outer.MaybeInner ?? outer.Spare`. | The first implementation also carried the closure kind into MIST0269. Both current descriptors carry it. |
| Copy | MIST0506 `type, reason` | The inserted struct-copy row carries the copy node and the field-copy refusal when no Clone exists. | MIST0506 retains the catalogue text and field-copy reason. |
| 391 | MIST0597 `member, type` | The uses row passes its `CallResult.Type` to `CallOf`. That type is available even when the reporting node is a loop or pattern and the declaration's open type differs. | MIST0597. The first implementation passed the result type at each site. |
| 486 | MIST0227 `variable, state` or MIST0229 `variable, action, lease` | The place, refused use or outstanding grant carry the context route. The renderer includes its type and reached member or async block in `variable`. | MIST0227 and MIST0229. The first implementation could include optional context detail. |
| 502 | MIST0601 `action, task, lender, reading` | `Lending.By` preserves the context route of the grant. The renderer places its type and reached member or async block in `reading`. | MIST0601 for the pending task, including the context read when applicable. |

## Slots by bound operand form

The operand is the value, receiver, result or destination the row describes. Expanded params and
array elements describe positions that may contain any of the other forms. An em dash means the
form cannot fill the slot or does not apply to its report. **Same** uses the value from the named
producer independently of the operand form. **Place** spells the bound root and path, using
“the value of this expression” for an unnamed root. **Selection** names the choice at its source
location when it can select multiple places. **Expression** describes the value or location at
the diagnostic's source range. **Closed type** means the type recorded for the actual bound operation.

| Site | Diagnostic number and slot | Carried from | Plain name | Member access | Call result | Expanded params | Array literal element | Coalescing | Conditional access | Conversion or cast | Captured function value |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 114 | 0620 contextType | `ReadThrough.Context` | Same | Same | Same | — | — | Same | Same | Same | Same |
| 114 | 0620 consumer | `ReadThrough.Member` | Same | Same | Same | — | — | Same | Same | Same | Same |
| 114 | 0620 holder | `Use.Place` installed by the context route | Place | Place | Place | Place | Place | Place | Place | Place | Place |
| 114 | 0620 available | Refusal holder | Same | Same | Same | — | — | Same | Same | Same | Same |
| 114 | 0620 required | Action and depth of context argument | Same | Same | Same | — | — | Same | Same | Same | Same |
| 126 | 0231 member | `Receive` attaches the selected declaration to `Use.For` | Same | Same | Same | — | — | Same | Same | Same | — |
| 126 | 0231 required | Receiver action and depth | Same | Same | Same | — | — | Same | Same | Same | — |
| 126 | 0231 receiver | `Use.Place` | Place | Place | Place | — | — | Place | Place | Place | — |
| 126 | 0231 available | Refusal holder | Same | Same | Same | — | — | Same | Same | Same | — |
| 148 | 0618 action | `Use.Action` on implicit or explicit `this` or its field with no parameter | Row operation | Row operation | — | — | — | Row operation | Row operation | Row operation | — |
| 148 | 0618 place | `Use.Place` rooted in `this` | Place | Place | — | — | — | Place | Place | Place | — |
| 148 | 0618 scope | Checked declaration or nested body | Same | Same | — | — | — | Same | Same | Same | — |
| 148 | 0618 available | Refusal holder | Same | Same | — | — | — | Same | Same | Same | — |
| 148 | 0618 required | Refused action and place depth | Same | Same | — | — | — | Same | Same | Same | — |
| 148 | 0232 member | Enclosing method with an explicit level | Same | Same | — | — | — | Same | Same | Same | — |
| 148 | 0232 declared | Enclosing method’s written level | Same | Same | — | — | — | Same | Same | Same | — |
| 148 | 0232 required | Refused action and place depth | Same | Same | — | — | — | Same | Same | Same | — |
| 154 | 0617 available | Refusal holder | Same | Same | Same | — | — | Same | Same | Same | — |
| 154 | 0617 place | Lent `Use.Place` | Place | Place | Place | — | — | Place | Place | Place | — |
| 154 | 0617 required | Action and depth of the lend | Same | Same | Same | — | — | Same | Same | Same | — |
| 154 | 0617 binding | `Bound` or `Binding` puts the target declaration on `Use.For` | Same | Same | Same | — | — | Same | Same | Same | — |
| 155 | 0616 action | `Use.Action` without a named lend target | Row operation | Row operation | Row operation | — | — | Row operation | Row operation | Row operation | — |
| 155 | 0616 place | `Use.Place` | Place | Place | Place | — | — | Place | Place | Place | — |
| 155 | 0616 available | Refusal holder | Same | Same | Same | — | — | Same | Same | Same | — |
| 155 | 0616 required | Refused action and place depth | Same | Same | Same | — | — | Same | Same | Same | — |
| 155 | 0230 sourceKind | Refusal holder | Same | Same | Same | Same | — | Same | Same | Same | — |
| 155 | 0230 source | Argument’s `Use.Place` | Place | Place | Place | Place | — | Place | Place | Place | — |
| 155 | 0230 targetKind | Action and depth of parameter grant | Same | Same | Same | Same | — | Same | Same | Same | — |
| 155 | 0230 parameter | `Pass` carries the selected formal | Selected formal | Selected formal | Selected formal | Pack formal | — | Selected formal | Selected formal | Selected formal | — |
| 172 | 0508 action | `Pass` or producer’s `MoveDestination` | pass / store / return | Same | — | pass | — | Same | Same | Same | — |
| 172 | 0508 tier | Refusal holder | Same | Same | — | Same | — | Same | Same | Same | — |
| 172 | 0508 variable | Moved `Use.Place` | Place | Place | — | Place | — | Place | Place | Place | — |
| 172 | 0508 destination | Selected parameter or destination carried by `MoveTo` | Formal, storage or result | Same | — | Pack formal | — | Same | Same | Same | — |
| 203 | 0486 value | Store row’s `ValueName` | Bound name | Bound member path | Expression | — | — | Expression | Bound member path | Named operand or expression | — |
| 203 | 0486 field | Bound storage field or initializer field | Same | Same | Same | — | — | Same | Same | Same | — |
| 203 | 0621 value | Sharing row’s `ValueName` or `ValueRole` | Bound name | Bound member path | Expression | Same | Same | Expression | Bound member path | Same | — |
| 203 | 0621 type | Sharing row’s offered type, or the chosen owned operand if a conversion hides it | Closed type | Closed type | Closed type | Closed type | Closed type | Coalescing result or chosen owned arm | Lifted result | Converted value or owned input | — |
| 203 | 0621 destination | Destination type carried by the consuming row | Local, result, receiver or declared formal | Storage or selected receiver | Declared target | Nongeneric element or declared formal | Array literal type | Same target after selection | Declared receiving slot | Declared conversion formal or cast target | — |
| 210 | 0509 kind | `Pass` carries the binding holder or the bound field's owning role | owned binding or owned field on implicit `this` | owned field, including through a borrowed receiver | — | — | — | — | — | Role of addressed operand | — |
| 210 | 0509 name | `Pass` names the referenced binding or field | Bound binding or field name | Bound member path | — | — | — | — | — | Addressed operand | — |
| 210 | 0509 parameter | `Pass` carries the selected formal | Selected formal | Selected formal | — | — | — | — | — | Selected formal | — |
| 210 | 0623 value | `Pass` carries holder, reference role and optional bound name | Lease, slot borrow or owned value | Field path and lease tier for a field through a reading lease | Expression | — | — | Expression | Expression | Addressed operand or expression | — |
| 210 | 0623 parameter | `Pass` carries the selected formal | Selected formal | Selected formal | Selected formal | — | — | Selected formal | Selected formal | Selected formal | — |
| 213 | 0615 member | `Receive` or `Pass` carries the ref-returning declaration | Same | Same | Same | — | — | Same | Same | Same | — |
| 213 | 0615 place | `Receive` or `Pass` records the copyable location on an owned place | Implicit field | Bound member path | Expression | — | — | Expression | Bound member path | Named operand or location | — |
| 215 | 0591 name | `Pattern.Binding` on the bind step | Same | Same | Same | — | — | Same | Same | Same | — |
| 215 | 0591 scrutinee | Optional slot has no name in this refusal | Empty | Empty | Empty | — | — | Empty | Empty | Empty | — |
| 215 | 0591 remedy | Descriptor arm’s binding/take advice | Same | Same | Same | — | — | Same | Same | Same | — |
| 219 | 0596 member | `Receive` carries the selected declaration | Same | Same | Same | — | — | Same | Same | Same | — |
| 219 | 0596 value | `Receive` names the bound operand or implicit `this` | Bound name | Bound member path | Expression | — | — | Expression | Bound member path | Named operand or expression | — |
| 219 | 0596 type | `CallReceiver` copies the bound receiver type | Closed type | Closed type | Closed type | — | — | Coalescing result | Non-void receiver for ?. | Converted receiver | — |
| 219 | 0596 remedy | Descriptor arm’s receiver advice | Same | Same | Same | — | — | Same | Same | Same | — |
| 219 | 0619 operation | Row carries formatting or list-pattern operation | Same | Same | Same | — | — | Same | Same | Same | — |
| 219 | 0619 value | Formatting or list-pattern row names the operand | Bound name | Bound member path | Expression | — | — | Expression | Bound member path | Named operand or expression | — |
| 219 | 0619 type | Formatting operand’s offered type or pattern’s narrowed type | Closed type | Closed type | Closed type | — | — | Coalescing result or narrowed scrutinee | Lifted result or narrowed scrutinee | Converted operand or narrowed scrutinee | — |
| 223 | 0598 value | `Pass` names the bound argument or describes the selected value | Bound name | Bound member path | Expression | Same | — | Expression | Bound member path | Named operand, expression or selected value | — |
| 223 | 0598 discipline | Discipline of the carried obligation type | Same | Same | Same | Same | — | Same | Same | Same | — |
| 223 | 0598 type | `Pass` carries the obligation-bearing argument type or a selected operand’s type | Closed type | Closed type | Closed type | Closed type | — | Coalescing result or owed alternative | Lifted result | Explicit result or owed input | — |
| 223 | 0598 parameter | `Pass` carries the selected formal | Selected formal | Selected formal | Selected formal | Pack formal | — | Selected formal | Selected formal | Selected formal | — |
| 223 | 0598 member | `Pass` carries the selected .NET declaration | Same | Same | Same | Same | — | Same | Same | Same | — |
| 226 | 0597 member | `CallOf` carries the selected declaration; foreach uses Current | Same | Same | Same | — | — | — | Same | Same | — |
| 226 | 0597 type | `CallResult.Type` (getter, call, operator or enumeration result) | Closed type | Closed type | Closed type | — | — | — | Lifted result | Bound operator result | — |
| 230 | 0601 action | Escape operation from the creating row or last enclosing consumer | Alias / pass / return / assign / exchange / capture | Row operation | Row operation | pass | store | Row operation | Row operation | Operation through wrapper | capture |
| 230 | 0601 task | Escaping row’s task name or role | task 'name' | this task | this task | Same | this task | this task | this task | Task name or role | this task or a task it captures |
| 230 | 0601 lender | Grant’s `Lending.Lender` | Place | Place | Place | Place | Place | Place | Place | Place | Place |
| 230 | 0601 reading | Optional grant’s `ReadThrough` context type and reached declaration | Context route or empty | Context route or empty | Context route or empty | Context route or empty | Context route or empty | Context route or empty | Context route or empty | Context route or empty | Context route or empty |
| 233 | 0568 tier | Holder of declared local | Same | Same | Same | — | — | Same | Same | Same | — |
| 233 | 0568 variable | `Declaring` or `Bound` carries the declaration | Same | Same | Same | — | — | Same | Same | Same | — |
| 233 | 0568 value | Initializer role, or “nothing” with no initializer | Expression | Expression | Expression | — | — | Expression | Expression | Expression | — |
| 238 | 0622 name | `Storing` names the refused local or `this` | Bound name | — | — | — | — | — | — | — | — |
| 238 | 0622 tier | `Storing` carries the assigned target’s holder | Table tier | — | — | — | — | — | — | — | — |
| 250 | 0269 discipline | Holder of captured binding | Table tier | Table tier | — | — | — | Table tier | Table tier | Table tier | Table tier |
| 250 | 0269 variable | Captured binding on the refusal | Bound name | Enclosing binding | — | — | — | Single binding | Bound name | Bound name | Single captured binding |
| 250 | 0624 value | `Naming` or capture row carries receiver place, alternatives, context type or installed value | Receiver or installed value | Bound member path | Temporary receiver | — | — | Selection | Receiver place | Receiver of converted value | Captured receiver or context |
| 250 | 0624 tier | Installed or `this` holder; absent for field, temporary, context or alternatives | Holder or empty | Empty | Empty | — | — | Empty | Holder or empty | Holder or empty | Holder or empty |
| 250 | 0269 closure | Flow step of the construct that captures the value | Same | Same | Same | — | — | Same | Same | Same | function value |
| 250 | 0624 closure | Flow step of the construct that captures the value | Same | Same | Same | — | — | Same | Same | Same | function value |
| 250 | 0269 reason | Flow step determines function-capture or async-capture text | Same | Same | Same | — | — | Same | Same | Same | Function-capture reason |
| 250 | 0624 reason | Flow step determines function-capture or async-capture text | Same | Same | Same | — | — | Same | Same | Same | Function-capture reason |
| 279 | 0269 closure | Flow step of the construct that captures the value | Same | Same | Same | — | — | Same | Same | Same | function value |
| 279 | 0624 closure | Flow step of the construct that captures the value | Same | Same | Same | — | — | Same | Same | Same | function value |
| 279 | 0269 reason | Flow step determines function-capture or async-capture text | Same | Same | Same | — | — | Same | Same | Same | Function-capture reason |
| 279 | 0624 reason | Flow step determines function-capture or async-capture text | Same | Same | Same | — | — | Same | Same | Same | Function-capture reason |
| 279 | 0269 discipline | Holder of captured binding | Table tier | Table tier | — | — | — | Table tier | Table tier | Table tier | Table tier |
| 279 | 0269 variable | Captured binding on the refusal | Bound name | Enclosing binding | — | — | — | Single binding | Bound name | Bound name | Single captured binding |
| 279 | 0624 value | `Naming` or capture row carries receiver place, alternatives, context type or installed value | Receiver or installed value | Bound member path | Temporary receiver | — | — | Selection | Receiver place | Receiver of converted value | Captured receiver or context |
| 279 | 0624 tier | Installed or `this` holder; absent for field, temporary, context or alternatives | Holder or empty | Empty | Empty | — | — | Empty | Holder or empty | Holder or empty | Holder or empty |
| 391 | 0597 member | `CallOf` carries the selected declaration; foreach uses Current | Same | Same | Same | — | — | — | Same | Same | — |
| 391 | 0597 type | `CallResult.Type` (getter, call, operator or enumeration result) | Closed type | Closed type | Closed type | — | — | — | Lifted result | Bound operator result | — |
| 486 | 0227 variable | Moved or lent place and optional use/grant context route | Place | Place | Place | Place | Place | Place | Place | Place | Place |
| 486 | 0229 variable | Moved or lent place and optional use/grant context route | Place | Place | Place | Place | Place | Place | Place | Place | Place |
| 486 | 0227 state | Walk’s moved refusal | moved | moved | moved | moved | moved | moved | moved | moved | moved |
| 486 | 0229 action | Refused use or conflicting use in the call | Row operation | Row operation | Row operation | Row operation | Row operation | Row operation | Row operation | Row operation | Row operation |
| 486 | 0229 lease | Active grant or grant of the conflicting use | Table tier | Table tier | Table tier | Table tier | Table tier | Table tier | Table tier | Table tier | Table tier |
| 502 | 0601 action | Escape operation from the creating row or last enclosing consumer | Alias / pass / return / assign / exchange / capture | Row operation | Row operation | pass | store | Row operation | Row operation | Operation through wrapper | capture |
| 502 | 0601 task | Escaping row’s task name or role | task 'name' | this task | this task | Same | this task | this task | this task | Task name or role | this task or a task it captures |
| 502 | 0601 lender | Grant’s `Lending.Lender` | Place | Place | Place | Place | Place | Place | Place | Place | Place |
| 502 | 0601 reading | Optional grant’s `ReadThrough` context type and reached declaration | Context route or empty | Context route or empty | Context route or empty | Context route or empty | Context route or empty | Context route or empty | Context route or empty | Context route or empty | Context route or empty |

## Ref stores and non-field shapes

A direct or chained alias of a qualified field, a field on implicit `this`, or a static field
carries the field the initializer resolved. Both ordinary and coalescing assignments report
MIST0486 on the value being stored, with the bound field name. An alias of a local, parameter, or
intrinsic element carries its storage and bound type for MIST0621. A ref-returning member or an
incoming ref parameter can hide the storage outside this body. The report uses the result or
parameter type available at the call site and needs no other member's body. Both diagnostics
reuse the original `Shared` refusal, so the later move is still admitted.

The guards below were also checked for non-field places. Parameter holders use the same local
root as other bindings, and lenders may also be `this`, a temporary or an installation. A tuple
element uses the integer path key and a backing location uses its property key. `Spell` accepts
both, as well as field declarations. An ordinary static or intrinsic indexed location supplies
a destination type even when it supplies no tracked place. The ref-result guard needs the
selected declaration regardless of which place supplies the grant. `Receive` and `Pass` can
reach that arm only with a copyable value carrying a location and a declaration that returns
by reference. By-ref locals, parameters and stores remain separate from that receiver/argument
arm. The context guards depend on the read route itself and its selected consumer, irrespective
of the kind of lender.

## Retained guards

These guards reject malformed inputs to the renderer. The listed rows establish why a production refusal reaches the rendering arm with the required facts.

| Guard | Rows examined |
| --- | --- |
| MIST0231 missing receiver member | `Receive` carries the member on call, property and indexer receiver uses. The memberless `Copying` row supplies the readonly-ref clone level, so `Receive` asks for Read or LiveView. A memberless target-supplied list-pattern operation asks for Read. Both holder actions are admitted at every tier. |
| MIST0508 missing destination | `Pass`, `Bound`, `Returned`, `Rooted`, `Initializing`, `Deconstructing`, `Converting`, `Gathering`, `Storing` and `Replacing` all record the destination. A receiver move carries its called member. A refused moving pattern is handled first by its pattern or owning-slot diagnostic. Pattern binding moves only a temporary and carries the binding name. A move made by `Installing` is handled as an installed use. |
| MIST0621 missing types | `CallOf` uses the receiver and selected declaration types. `Pass` pairs the source with the declared formal type or the nongeneric element type of an expanded params argument. Array and anonymous object literals carry their own types. The other producers are `Bound`, `Returned`, `Rooted`, `Converting`, `Gathering`, `Storing` and `Replacing`, which all receive both types. An alias of an ordinary destination also carries the referent type. A known field takes the MIST0486 arm for both initializers and stores. |
| MIST0509 and MIST0623 missing ref argument or parameter | Only `Pass` emits `PassedByRef`, with its actual argument expression and parameter. The holder is known when the operand has a single place. `Levels.OfArgument` gives a readonly bare-ref argument a LiveView, so this refusal is the writable bare-ref case. `Aliasing` and `Returned` use `OwnedLocationAliasedByRef` for aliases outside parameter passing. |
| MIST0615 missing ref-returning member | Both `Receive` and `Pass` require `ReturnsReference(member)`, which matches a non-null method, property or indexer. |
| MIST0591 missing binding | `Matching` calls `Binding` only on the Bind step with `Pattern.Binding` present. |
| MIST0596 missing operation or receiver type | `Receive` can emit a foreign refusal only after obtaining a named foreign declaration and a nonempty receiver. Explicit receivers, implicit `this`, extension receivers, pattern receivers and enumerator receivers all carry types. A receiver without a type in a local function or clone call has a nonempty receiver level and bypasses the foreign arm. The interpolation and list-pattern rows carry their implicit operation and type. |
| MIST0598 missing obligation type, member or parameter | `Pass` emits this row only after `ForeignMembers.Is` and the selected-operand obligation check succeed. It has the argument's parameter by construction. Its report type comes from the obligation-bearing argument or the selected operand that established the refusal. |
| MIST0597 missing member or result type | The single producer in `CallOf` requires a typed `CallResult` and a non-null foreign member. This covers methods, constructors, accessors, indexers, operators, collection calls, foreach and pattern accesses through the same producer. |
| MIST0601 missing lender | `CallOf`, `Lifting` and `Spawning` use `Lending.By` on a held use. `Pass`, `Naming`, `Capture`, `Aliasing`, `Returned`, `Storing`, `Swapping` and `Replacing` require a lender found by `LenderOf` or `PendingLender`. |
| MIST0568 missing local declaration | The only producers are `Declaring` and `Bound`, both of which take the local directly. |
| MIST0622 missing assigned lease name or tier | `Storing` tests the exact target shape, local reference or `this`, and copies the tested holder into `LeaseNameAssigned`. |
| MIST0269 and MIST0624 missing captured subject | `Needed`, `Kept`, `Lifting`, `Naming` and `Capture` carry an enclosing local, `this`, an installed value, a temporary receiver, or a context type. For an explicit receiver, `Naming` carries the full place when it is a single field or the selection fact when it has multiple possible places. The first place's root remains the refusal's subject for equality. |
| MIST0269 and MIST0624 missing closure | The rows for lambdas, local functions, function references, method groups, async blocks and async operands create their refusals on their own flow steps. A receiver or a nested use can be the report location without changing that step. |
| MIST0620, MIST0227, MIST0229 and MIST0601 missing reached context member | `CallOf` supplies the called declaration or implicit construction type. Its memberless invocation and clone paths have no reads. `Spawning` uses the reached signature member or the async block itself. `DropReads` merges the reads of the exact method set that `DropReading` selects from. `OwnershipState` and `Lending.By` preserve the route from the use. |

An untiered local’s first readonly-ref refusal is reported with MIST0569 in place of its individual step report. The inserted struct-copy row adds a refusal when no clone or valid field-copy plan exists. The analyzer runner retains its existing registrations.
