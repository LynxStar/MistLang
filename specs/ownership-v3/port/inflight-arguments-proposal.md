# Releasing an in-flight linear argument

**Keep a fresh linear value in a guarded temporary until the taking call enters.** A named argument stays with its existing owner until entry. Through a native constructor chain, pass a guarded slot down to the constructor that actually takes the value. Generic construction must reach the same guarded factory through both its delegate and its native `new T()` path. At the destination tip, the factory result leaked on all three tested exits. The named owner survived the foreign throw and faulted await, but leaked on Result propagation.

## 1. Abandonment at the destination tip

Inspected and ran `4a4d0f67cced51b7af13be22243b084279bf47d5`. The brief’s `Risky()?` denotes propagation. The grammar’s suffix is `EXCLAMATION` (`Source/Mist/Grammar/Mist.storm:614–630`), and the specification says “Postfix `!` is the selected spelling, distinguishing error propagation from the existing optional operators.” (`specs/exceptions/requirements.md:133–134`). The runnable spelling is **`Risky()!`**. The constructor probes also found a double drop. When a target returned after dropping a forwarded token and the outer body threw, the outer cleanup dropped that token again.

Each row gives the Mist expression or statement for one case. Substitute the column’s expression for `X`. The appendix supplies the complete programs, including the foreign fixture reference, and regenerates them by group. For the ordinary expressions the driver prints the case name, then `Early`, `Throws`, and `Faults`, each followed by exactly the output shown in that cell. A slash separates successive output lines. “Once” counts calls to the linear token’s `Drop()`. The ordinary-expression failures stop before entry to the abandoned call. The constructor-chain controls below deliberately enter the target and then throw. For source and emitted C# line references, use the row’s group and method below.

| Group/method and Mist statement | Later `Risky()!` | Later `Boundary.Invoke("bad")` | Later `await Boundary.FaultLater()` | Later direct `break` / `continue` / `return` |
| --- | --- | --- | --- | --- |
| **Core/Fresh**<br>`Take(Make(), X);` | Run · leak: `make / failed` | Run · leak: `make / foreign failure` | Run · leak: `make / foreign failure` | Read only · N/A¹ |
| **Core/Direct**<br>`Take(new Token(), X);` | Run · leak: `make / failed` | Run · leak: `make / foreign failure` | Run · leak: `make / foreign failure` | Read only · N/A¹ |
| **Core/Owner**<br>`var a = Make(); Take(a, X);` | Run · original once, clone leaks: `make / make / drop / failed` | Run · original once, clone leaks: `make / make / drop / foreign failure` | Run · original once, clone leaks: `make / make / drop / foreign failure` | Read only · N/A¹ |
| **Core/Receiver**<br>`Make().Visit(X);` | Run · leak: `make / failed` | Run · leak: `make / foreign failure` | Run · leak: `make / foreign failure` | Read only · N/A¹ |
| **Core/Nested**<br>`Use(Take(Make(), X));` | Run · leak: `make / failed` | Run · leak: `make / foreign failure` | Run · leak: `make / foreign failure` | Read only · N/A¹ |
| **Core/Returned**<br>`Take(Pass(Make()), X);` | Run · leak: `make / failed` | Run · leak: `make / foreign failure` | Run · leak: `make / foreign failure` | Read only · N/A¹ |
| **Core/Lent**<br>`Look(Make(), X);` | Run · once: `make / drop / failed` | Run · once: `make / drop / foreign failure` | Run · once: `make / drop / foreign failure` | Read only · N/A¹ |
| **NestedLoan**<br>`int n = Combine(Measure(new Token()), X);` | Run · once, late: `make / measure / later / drop / failed` | Run · once, late: `make / measure / later / drop / foreign failure` | Run · once, late: `make / measure / later / drop / foreign failure` | Read only · N/A¹ |
| **Core/Constructor**<br>`var receiver = new Consumer(Make(), X);` | Run · leak: `make / failed` | Run · leak: `make / foreign failure` | Run · leak: `make / foreign failure` | Read only · N/A¹ |
| **Chain/TargetFresh**<br>`: this(new Token(), X)` | Run (compile only) · `MIST0483`² | Run · leak: `make / foreign failure` | Run (compile only) · `MIST0003`² | Read only · N/A¹ |
| **Chain/TargetForward**<br>`: this(t, X)` | Run (compile only) · `MIST0483`² | Run · leak: `make / foreign failure` | Run (compile only) · `MIST0003`² | Read only · N/A¹ |
| **Chain/DerivedFresh**<br>`: base(new Token(), X)` | Run (compile only) · `MIST0483`² | Run · leak: `make / foreign failure` | Run (compile only) · `MIST0003`² | Read only · N/A¹ |
| **Chain/DerivedForward**<br>`: base(t, X)` | Run (compile only) · `MIST0483`² | Run · leak: `make / foreign failure` | Run (compile only) · `MIST0003`² | Read only · N/A¹ |
| **ChainGeneric/ViaGeneric**<br>`Make<Target>()` → `new T()` → `: this(new Token(), X)` | Run (compile only) · `MIST0483`³ | Run · leak: `make / foreign failure` | Run (compile only) · `MIST0003`³ | Read only · N/A¹ |
| **ChainNative/ViaGeneric**<br>`Factory<Target>.Value` → `new T()` → same clause | Run (compile only) · `MIST0483`³ | Run · leak: `make / Exception has been thrown by the target of an invocation.` | Run (compile only) · `MIST0003`³ | Read only · N/A¹ |
| **Choices/Clone**<br>`var a = Make(); Take(a.Clone(), X);` | Run · original once, clone leaks: `make / make / drop / failed` | Run · original once, clone leaks: `make / make / drop / foreign failure` | Run · original once, clone leaks: `make / make / drop / foreign failure` | Read only · N/A¹ |
| **Choices/NoneArm**<br>`Token? a = None(); Sink.Take(a ?? Make(), X);` | Run · fallback and clone leak: `make / make / failed` | Run · fallback and clone leak: `make / make / foreign failure` | Run · fallback and clone leak: `make / make / foreign failure` | Read only · N/A¹ |
| **Choices/SomeArm**<br>`Token? a = Make(); Sink.Take(a ?? Make(), X);` | Run · original once, clone leaks: `make / make / drop / failed` | Run · original once, clone leaks: `make / make / drop / foreign failure` | Run · original once, clone leaks: `make / make / drop / foreign failure` | Read only · N/A¹ |
| **Choices/Switch**<br>`var a = Make(); Sink.Take(Pick() switch { true => a, false => Make() }, X);` | Run · original once, clone leaks: `make / make / drop / failed` | Run · original once, clone leaks: `make / make / drop / foreign failure` | Run · original once, clone leaks: `make / make / drop / foreign failure` | Read only · N/A¹ |
| **Controls/Owner**<br>`var a = Make(); Take(a, X);` | Run · leak: `make / failed` | Run · once: `make / drop / foreign failure` | Run · once: `make / drop / foreign failure` | Read only · N/A¹ |
| **Controls/SomeArm**<br>`Token? a = Make(); Sink.Take(a ?? Make(), X);` | Run · leak: `make / failed` | Run · leak: `make / foreign failure` | Run · leak: `make / foreign failure` | Read only · N/A¹ |
| **Controls/Switch**<br>`var a = Make(); Sink.Take(Pick() switch { true => a, false => Make() }, X);` | Run · leak: `make / failed` | Run · leak: `make / foreign failure` | Run · leak: `make / foreign failure` | Read only · N/A¹ |
| **Absent/NoneArm**<br>`Token? a = None(); Sink.Take(a ?? Make(), X);` | Run · leak: `make / failed` | Run · leak: `make / foreign failure` | Run · leak: `make / foreign failure` | Read only · N/A¹ |
| **Init/Initializer**<br>`var box = new Box() { Item = Make(), Number = X };` | Run · leak: `make / failed` | Run · leak: `make / foreign failure` | Run · leak: `make / foreign failure` | Read only · N/A¹ |
| **More/Tuple**<br>`var pair = (Make(), X);` | Run · leak: `make / failed` | Run · leak: `make / foreign failure` | Run · leak: `make / foreign failure` | Read only · N/A¹ |
| **More/Split**<br>`var (t, n) = (Make(), X);` | Run · leak: `make / failed` | Run · leak: `make / foreign failure` | Run · leak: `make / foreign failure` | Read only · N/A¹ |
| **More/Operator**<br>`var n = Make() + X;` | Run · leak: `make / failed` | Run · leak: `make / foreign failure` | Run · leak: `make / foreign failure` | Read only · N/A¹ |
| **More/ElementCall**<br>`int[] items = [Take(Make(), X), 1];` | Run · leak: `make / failed` | Run · leak: `make / foreign failure` | Run · leak: `make / foreign failure` | Read only · N/A¹ |
| **List/ListEntry**<br>`var items = new System.Collections.Generic.List<Token>() { Make(), From(X) };` | Run · leak: `make / failed` | Run · leak: `make / foreign failure` | Run · leak: `make / foreign failure` | Read only · N/A¹ |
| **Elements/Collection**<br>`Token[] items = [Make(), From(X)];` | Run (compile only) · MIST0458, no executable | Run (compile only) · MIST0458, no executable | Run (compile only) · MIST0458, no executable | Read only · N/A¹ |

¹ **Read only for every row.** These three exits each have no runtime cell. Arguments are expressions. `break` and `return` are statements; the statement alternatives have no `continue`. A switch arm yields an expression. A block in an argument can belong to a lambda or an async block; control flow stays in that body. See `Source/Mist/Grammar/Mist.storm:391–392,443–467,499–501,530,598–602,632–637,684–687` and `Source/Mist/ProgramAnalysis/Flow/FlowGraphBuilder.cs:528–538`. A helper returning normally to its caller does not abandon its caller’s argument list. A failed `!` leaving the enclosing callable is measured in the first column.

² **Native chain probes.** The program for each chain row is the matching constructor in the appendix's `ChainResult`, `ChainThrow` or `ChainAwait` project. In the throw column use the method named by the row plus `bad`. These repeat the reviewed `ChainEdges` reproduction at `4bbf154bb`: `Consumer() : this(new Token(), Boundary.Invoke("bad"))` printed `make / foreign failure`, and its entered-target control printed `make / inner entered / drop / foreign failure`. The local replay uses `entered` as its marker. The Result run stopped at Stage 5 with four instances of `MIST0483: Error propagation requires a compatible error return destination in this callable.` The binder gives the chain no return type (`Source/Mist/ProgramModel/Construction/Binding/BodyBinder.cs:71–92`). The analyzer checks that destination (`Source/Mist/ProgramAnalysis/Rules/ResultAnalyzer.cs:15–23,39–47`). The explicit-await run reached C# compilation. Each of its four chain clauses contains a bare `await` (ChainAwait/out/Probe/Program.cs:35,39,53,57). Each produced `MIST0003: The 'await' operator can only be used within an async method. Consider marking this method with the 'async' modifier and changing its return type to 'Task'.` Both commands exited 1 before runtime.

³ **Generic constructor probes.** The generic replay appendix supplies both programs. They ran at proposal checkpoint `4499ea507`, whose compiler and quoted requirements match the destination tip. In each throw run the driver first printed `Direct / make / foreign failure` for `new Target()`. Its `ViaGeneric` label preceded the output in the table. Neither route printed `entered` or `drop`. Each Result variant produced one `MIST0483` at `Program.mist:13`. Each await variant produced one `MIST0003` for the bare `await` at `out/Probe/Program.cs:22`. The messages match footnote 2. These four compile runs stopped before either driver method executed.

**Nested loan control.** The nested-loan appendix gives the complete program. Its three later operands are `Risky()!`, `Later("bad")` and `await Fault()`. Each prints `later` before failing. On success, `Later("ok")` gave `make / measure / later / combine / after declaration / drop / ok`. All four runs dropped the token once. On every path `later` printed between `measure` and `drop`. On success the token outlived the declaration and the following print. The four paths ran at proposal checkpoint `1d35e0948`, whose compiler and requirements match the destination tip.

**Constructor controls.** With `flag = "ok"`, the later argument succeeds. `ChainThrow` then throws *inside* the consuming target. `ChainOuter` lets that target return before throwing in the forwarding constructor's body. Its four `bad` cases repeat the throw column above. Each cell gives all stdout after the named method’s label.

| Method | ChainThrow, entered target throws | ChainOuter, resumed outer body throws |
| --- | --- | --- |
| `TargetFreshok` | Run · once: `make / entered / drop / foreign failure` | Run · once: `make / entered / drop / foreign failure` |
| `TargetForwardok` | Run · once: `make / entered / drop / foreign failure` | Run · twice: `make / entered / drop / drop / foreign failure` |
| `DerivedFreshok` | Run · once: `make / entered / drop / foreign failure` | Run · once: `make / entered / drop / foreign failure` |
| `DerivedForwardok` | Run · once: `make / entered / drop / foreign failure` | Run · twice: `make / entered / drop / drop / foreign failure` |

**Array diagnostic** (one per variant, CLI exit 1): `MIST0458: An array cannot hold linear elements of type 'Token': an array has no substructural discipline and cannot guarantee its elements' drops.` Nothing ran; a zero runtime drop count would misdescribe the refusal. The check is in `Source/Mist/ProgramAnalysis/Rules/DisciplineAnalyzer.cs:59–69,89–93`. The `ListEntry` and `ElementCall` rows give two executable collection cases.

**Emitted C# at the tip.** For ordinary expressions, the three line spans refer in order to the complete Early, Throws and Faults methods in the group’s `out/Probe/Program.cs`, regenerated by the appendix. The implementation locations that produce these shapes follow the table.

| Probe | Generated C# lines | Where the release is, or where it goes missing |
| --- | --- | --- |
| Core/Fresh | 125–135, 137–141, 143–147 | Factory result. Spill `Make()` for propagation; inline it otherwise. |
| Core/Direct | 149–159, 161–165, 167–171 | Construction. Same shape, with `new Token()`. |
| Core/Owner | 173–191, 193–205, 207–219 | `Take(a, X)` inserts `a.Clone()`. Only the original has a finally. |
| Core/Receiver | 221–231, 233–237, 239–243 | The fresh receiver of `Visit` spills for propagation; otherwise `Make().Visit(X)`. |
| Core/Nested | 245–255, 257–261, 263–267 | Inner call abandoned inside `Use(Take(…, X))`; the outer call never runs. |
| Core/Returned | 269–279, 281–285, 287–291 | Inner `Pass(Make())` enters and returns the token; the outer call never takes the returned value. |
| Core/Lent | 293–315, 317–333, 335–351 | Control: `Taken(temp = Make(), ref bit)` and a caller finally around `Look`. |
| NestedLoan/Run, Early, Faults | 52–69, 71–94, 96–113 | All three put the declaration, the next print and the return inside the same `try`. Early spills the integer from `Measure` before inspecting the Result. Faults keeps the token through the outer operand’s await. The `finally` around the rest of each method drops the token on exit. |
| Core/Constructor | 353–363, 365–369, 371–375 | Same bare spill/inline argument shape before `new Consumer`. |
| ChainThrow/Target, Derived | 22–33, 35–48, 53–66 | The target body drops its parameter in a finally. Both native clauses pass their operands inline. A forwarded parameter also has a finally in the outer body, unreachable if its chain throws. |
| ChainOuter/Target, Derived | 22–33, 35–50, 55–70 | Both forwarding bodies unconditionally drop `t` after the target has already dropped it. The fresh forms have no outer `t`. |
| ChainGeneric/Make, ViaGeneric | 22–35, 41–45, 58–62 | The caller supplies `() => new Probe.Target()`. The generic body invokes the delegate. The public constructor evaluates both chain arguments before reaching the target’s parameter cleanup. |
| ChainNative/Value, ViaGeneric | 22–35, 39–49, 84–88 | The static getter executes native `new T()` even though the class has an instance constructor delegate. Closing the property over `Target` reaches the same public constructor. |
| Choices/Clone | 110–128, 130–142, 144–156 | Explicit clone call. `a.Drop()` in finally releases the original. |
| Choices/NoneArm | 158–176, 178–190, 192–204 | `(a ?? Make()).Clone()`; both the fallback and the copy escape cleanup. Finally tests absent `a`. |
| Choices/SomeArm | 206–224, 226–238, 240–252 | `(a ?? Make()).Clone()`; the original drops, the copy leaks. |
| Choices/Switch | 254–272, 274–286, 288–300 | `(Pick() switch { … }).Clone()`; finally releases the selected original. |
| Controls/Owner | 105–127, 129–145, 147–163 | Non-clonable. Propagation spills `Handed(a, ref flag)` early. For throw and fault, `Handed(X, ref flag)` clears only if X finishes. |
| Controls/SomeArm | 165–176, 178–183, 185–190 | Non-clonable, present. Result spill/inline `a ?? Make()` with no release around it. |
| Controls/Switch | 192–214, 216–232, 234–250 | Non-clonable. The chosen `true` arm executes `Handed(a, ref flag)` before X. |
| Absent/NoneArm | 105–116, 118–123, 125–130 | Non-clonable, absent. Result spill/inline `a ?? Make()` with no holder for the fallback. |
| Init/Initializer | 132–149, 151–162, 164–175 | Early spills `Make()` before even constructing `Box`. Throw/fault constructs the box and stores `Item` before X; the local’s finally starts after the entire initializer. |
| More/Tuple | 122–132, 134–138, 140–144 | Stored tuple. Bare first-element spill/inline tuple; no element guard. |
| More/Split | 146–163, 165–176, 178–189 | Immediate deconstruction. The finally for `t` starts after both elements succeed. |
| More/Operator | 191–201, 203–207, 209–213 | Declared binary operator. Bare left spill or `Make() + X`. |
| More/ElementCall | 215–225, 227–231, 233–237 | Array of copyable integers. The first element contains `Take(Make(), X)`; array construction gives the call no guard. |
| List/ListEntry | 110–120, 122–126, 128–132 | Early spills `Make()` before list construction. Throw/fault uses C# collection initialization: the first Add has run; the abandoned list provides no drop. |

### Where the tip loses the value

Paths below are relative to `Source/Mist/`. **Flow** is `ProgramAnalysis/Flow/`, **Check** is `ProgramAnalysis/Ownership/`, **Emit** is `Backends/CSharpTranspiler/Emitter/`, and **Lower** is `Backends/CSharpTranspiler/Lowering/`. Each row explains the C# in the matrix at this revision.

| Evidence at the tip | Consequence for emission |
| --- | --- |
| Flow/`LifetimeOwners.cs:52–114,147–167,266–317`; Flow/`LocalLifetimes.cs:63–73,91–111,454–457` | Parameters, certain fields of `Drop`, declarations, tuple targets, aliases and particular Result carriers have keys. `Source` needs such a key *and* a state. A plain `Make()` passed to an owned parameter supplies neither. Adding rules only inside the solver would miss the owner-free fast path in `Plan`. |
| Flow/`LocalLifetimes.cs:190–240,337–365,384–417,430–452,459–484`; Flow/`LifetimePlan.cs:24–69,87–97,104–138` | `Taken` identifies consuming positions. `Changes` and `Passed` schedule the owner's mark; `Record` charges a possible throw to the state *after* the step. `Settled` tries the last later operand whose **root** may throw. If its type is natural and its parameter is by value, the mark wraps that operand. Otherwise it falls back to the handed argument. Propagation, a tuple containing a call, and a by-ref argument need particular care. The plan's flagged release requires both an owed exit and a change. |
| Flow/`LocalLifetimes.cs:51–59,289–292,402–428`; Flow/`FlowGraphBuilder.cs:467–511` | Selected leaves of an unowned `switch` or coalesce get special marks. A named leaf can lose its owner when that leaf is evaluated. A fresh leaf has no source owner to mark. For coalescing, evaluating the left side for its presence test is distinct from the eventual move. |
| Flow/`CallEntry.cs:13–29`; Lower/`LifetimeLowering.cs:175–204,217–230,238–274` | Conditional access can skip its arguments. For an absentable receiver the lowering can save the receiver and use `HandedTo`, which clears a flag only for a present receiver. These gates apply to existing marks. They cannot drop an untracked argument. |
| Flow/`LentValues.cs:17–76,79–85,113–139`; Lower/`LifetimeLowering.cs:67–109`; Emit/`BodyEmitter.cs:189–226,244–264,329–337,1006–1035` | The loan path already has storage: `Hold` declares a typed temporary and a false bit. At the producing expression `Taken(temp = value, ref bit)` arms it. `EmitWrapped` nests guarded `finally` blocks. For a declaration, `Once` concatenates temporaries found in calls inside the initializer with those returned by `LoanedBy` for the binding itself. The emitter wraps the rest of the block for that combined list. This loses the identity of the call at which the argument loan ends. Also, a hoist substitution is consulted **inside** the mark/loan wrapper, so substituting a stored value can visit the wrapper again. Acquisition in either design below must occur only at first production. |
| Emit/`UnitHoisting.cs:104–142,150–181,221–279,338–365`; Emit/`BodyEmitter.Sequencing.cs:87–125`; Emit/`ResultLowering.cs:29–44` | Before propagation the planner spills earlier operands, including receivers, initializer values, and tuple/array elements. The emitted spill is a typed C# local. Propagation inspects once, returns the failure payload, and binds the success projection. A spill by itself has no cleanup. The planner enumerates constructor arguments and initializer **values** together: spilling a field value is different from running the constructor and storing that value at its source position. |
| Flow/`FlowGraphBuilder.cs:513–538`; Check/`UsesTable.Calls.cs:115–137,148–190`; Check/`UsesTable.Stores.cs:41–45` | The graph already distinguishes construction before the first initializer entry. Each entry has a store or call (`Add`/setter). Tuple and array literal rows in the check describe how their elements are taken. A whole-expression cleanup wrapped only around ordinary invocation arguments cannot cover these points. |
| Check/`OwnershipAnnotation.cs:8–12`, `UsesTable.Selections.cs:19–27,49–79`, `UsesTable.Ends.cs:22–45,108–144`, `UsesTable.Declarations.cs:195–199,214–230`, `OwnershipWalk.cs:77–114`; `specs/ownership-v3/design.md:506–512,534–557,565–570` | The check judges a call's uses together, knows possible places and temporary Ends, and handles the synthetic failure return. The annotation carries tiers and clone decisions. A static End can be legal on a path that never made the value. It supplies neither runtime storage nor branch-specific cleanup. |
| Emit/`ConstructorEmitter.cs:72–105,108–148,151–173`, Emit/`StatementHost.cs:18–48`; Check/`BodyCheck.cs:67–73,112–115,132–142`, Check/`UsesTable.Roots.cs:16–37` | The native chain runs before the constructor body’s parameter cleanup. Flow/`LifetimeOwners.cs:52–63` enters the parameters when the plan root is the body. Lower/`DropInsertion.cs:375–395` and Emit/`BodyEmitter.cs:166–175` install the releases that plan owes. A statement host can prepare one operand. It has no scope spanning the next operand. The ownership check already judges a synthetic call between the argument roots and the body. Use that call and its closed parameters in the lifetime plan. |
| Lower/`ConstructorWitnesses.cs:92–105,125–139,145–174`; Emit/`BodyEmitter.cs:2619–2629`, `PropertyEmitter.cs:19`, `FieldEmitter.cs:38`, `ConstructorEmitter.cs:39`, `TypeEmitter.cs:463–474` | A concrete witness constructs its product. A matching open witness is forwarded. Default and recursive fallbacks can emit native construction. Static properties, fields and constructors enter native emission scope. For parameterized native construction the backend can call a generated static factory whose body constructs the product. Each path that produces a protected Mist class must reach its guarded entry. |
| `ProgramAnalysis/PurityJudge.Exits.cs:16–23,65–96,109–117,144–165,246–251` | Purity enumerates possible exit calls for declarations, loans, fields and parameters. A fresh value moved to a parameter has no loan entry there. Extra drop sites in emitted C# must also be visible to purity. |

## 2. Which holder owes the drop

The following quotations apply to the matrix by row and column. **O** refers to `specs/ownership-v3/requirements.md`, **D** to `specs/drop-semantics/requirements.md`, and **E** to `specs/exceptions/requirements.md`. Line numbers throughout refer to `4a4d0f67c`.

| Matrix rows | Contract and consequence |
| --- | --- |
| Fresh construction, returned value, explicit clone, any nested result | O glossary, lines 114–117: “A temporary is an Owned_Value an expression yields that nothing has taken yet. The full expression that yields it owns it: a statement's expression, a condition or an initializer. It ends when that expression has been evaluated, on every way out of it, unless something took it.” A successful production creates an obligation. An operation that throws before producing a result creates none. The rule also covers a returned argument whose identity originated in the caller. |
| Named owner, including a selected name | O21.7, lines 1204–1207: “WHEN an operand names the place of an Owned_Value (a local, a parameter, `this` or a field path), THE Compiler SHALL make that use when the operation that takes it runs: the call, for a receiver or an argument, and the store, for the target of an assignment. Naming the place before then is not a use and holds nothing.” D4.1–2, lines 81–82: “WHEN a local variable of a **linear** type reaches scope exit without having been explicitly dropped, moved, or returned, THE Compiler SHALL insert a call to `Drop()` at the scope exit point.” “WHEN a local variable of a **linear** type has been moved before scope exit, THE Compiler SHALL NOT insert a `Drop()` call (drop elision).” The named owner remains responsible on abandonment. If its scope continues, it remains live. If the taking call enters, the caller elides its own drop. O21.8 adds “A body's owned parameters end at its exit, after every local, in reverse order” (line 1236). |
| Selected arm | O21.7, lines 1210–1212: “A Copyable_Value is read where it is reached.” “An operand that may be one of several Places, as `a ?? b` and a `switch` are, is a use of each of them.” This is a static check against each possible source. Runtime cleanup follows the arm actually taken. O19.1–3, lines 906–918: “A value of a union type, an optional included, SHALL be treated at every point as the member it holds.” “A linear member's `Drop()` SHALL still run exactly once.” “A union with a linear or affine member SHALL have one holder, and THE Compiler SHALL track its moves as it tracks the member's.” An absent optional owes no token drop. Selecting a freshly made fallback and selecting an existing owner therefore require different actions. |
| Receiver, calls inside operands, operators, constructors, initializer entries | O21.4, lines 1126–1136: “an `owned` parameter, local, field, tuple element or return; a parameter a .NET member declares” maps to “Move”; for “the receiver of a member” use “the action of the member's level on `this`”. O21.6, lines 1200–1203: “it consumes an affine or linear receiver” describes `Drop()`. Each operation takes its own arguments at entry. A consuming receiver hands off then. A fresh receiver lent to a member stays owned by the expression, including across abandonment. A fresh receiver of an inner call is separate from the value that call returns. |
| Written and implicit calls | O21.7, lines 1208–1209, 1220–1222: “Calls SHALL still run in the order written. A `Clone()` the compiler inserts for an operand runs when the call that takes the operand runs, after the calls written among that call's operands.” “The uses one call makes SHALL be made together when it runs”. A written `Make()` or `a.Clone()` precedes `Risky()`. An inserted clone may never be made if `Risky()` fails. When two inserted clones run and the second fails, the first result still needs cleanup. |
| Native `: this` / `: base` chain | O21.7’s “the call, for a receiver or an argument” applies separately to the creation and the chain. Together with the temporary and owned-parameter rules above, the chain expression owes a fresh token, or the outer constructor owes its incoming parameter, until the next constructor takes it. A later-argument exception owes one drop. An entered target that exits still holding the token also owes one drop. Mist language 11.7 requires “THE CSharp_Transpiler SHALL emit constructor chaining (`: this(args)`) in the generated C# constructor syntax.” Class inheritance 8.2 requires “a call to the Base_Class constructor (via `: base()`) in the generated C# code if the Base_Class has an explicit constructor.” The specifications fix the syntax and ownership events. They leave the representation of a guard across the native initializer to the emitter. See `specs/mist-language-v1/requirements.md:211` and `specs/class-inheritance/requirements.md:114`. |
| Generic witness and native static property | Generic constraints 6.5 says “THE Type_Checker SHALL allow `new T(...)` expressions within the generic body only when the argument types match one of the declared constructor constraint signatures.” Its example says “`new T()`, `new T(someInt)`, and `new T(someBool)` are valid”. The glossary says “`new()` requires a parameterless constructor” and defines the constraint as “requiring the type argument to have a public constructor matching the specified parameter type list”. Requirement 8.4 says “THE Emitter SHALL emit parameterless constructor constraints as `new()` in the C# constraint clause.” Both generic rows therefore owe the same one drop as the direct chain. Keep the public parameterless constructor and the C# constraint. These clauses leave dispatch and exception wrapping unspecified. The design preserves the observed difference between the two routes. See `specs/generic-constraints/requirements.md:45,146,170`. |
| Initializer after a successful constructor | D6.4, line 116: “IF a linear or relevant value is assigned to a field, THE containing type SHALL inherit the drop obligation”. Up to the store, release the pending value. After the store, release the already constructed container with its current field values. Never replay a completed setter, synthesize a second call on the field, or run an ordinary object's user `Drop()` on an object whose constructor has failed to return. The object-initializer and constructor-body cases have different acquisition points. |
| Tuple and collection | O14.4, lines 729–730, 741–743: “THE following SHALL be removed without a restoring work named.” The list includes “a tuple that holds a linear, affine or `relevant` value, except a tuple literal that a deconstruction splits at once”. For that exception, release the elements already produced if a later element fails, then hand them to the deconstruction targets on success. O4.5, lines 299–300: “An array is an Ordinary_Type. So an Owned_Type cannot hold an array field, and an array cannot hold Owned_Values. Both restrictions are Gap G3.” O14.1 lists “Generic and array containers of owned values” under G3 (lines 714–721). For these refused forms there is no v3 runtime drop count. A tip run of one is evidence about the port, not grounds to admit it. A call that produces a *copyable* element can still have in-flight linear operands internally. |
| Temporary lent to a nested call | O21.9, lines 1245–1246: “An argument is not a declaration: a temporary MAY be lent to a call, and ends after it.” O21.8, lines 1229–1230: “a grant to a name (a Lease local, a pattern variable or a `with` binding) lasts until the end of that name's scope, whether or not the name is used again.” O21.9, lines 1243–1245: “A Lease local of a class type SHALL NOT be declared from a Fresh value, from a field of one, or from any value nothing owns.” Here `n` holds an integer. Its initializer lends the token to `Measure`. Release the token on return from that call, before evaluating the next operand. The glossary’s full-expression rule above also bounds it by the initializer. On all three exits the required prefix is `make / measure / drop / later`. On success it continues with `combine / after declaration / ok`. |
| Lent values, context, non-linear types | O20.2, lines 962–971: “A read of an Owned_Value from context SHALL be a Lease of the installed value.” “A call is any operation that runs a member's body” includes “an operator, a conversion, and a `Drop()` the compiler inserts.” Include the implicit drop's context reads at the point it runs. D5.4–5, lines 99–100: “FOR affine types, THE `with` family SHALL be the only mechanism that triggers `Drop()`; outside `with`, an affine value MAY be forgotten.” “FOR linear types bound by a `with` form, THE `with` block exit SHALL satisfy the linear drop obligation, with no additional auto-drop at the enclosing scope exit.” D4.4, line 84: “WHEN a local variable of a **relevant** type reaches scope exit, THE Compiler SHALL always insert a `Drop()` call regardless of whether other references exist.” O21.8 adds “a grant to a call lasts until the call returns, and where the call produces a task, until that task is awaited” (lines 1227–1228). |
| Task-producing borrower | O12.5, lines 662–674, requires “the call SHALL be awaited directly, or its result bound to a local declared for it”. For a task local, “The call SHALL be the whole initializer”. A Discarded_Task “holds what it was granted until its block exits, where it is awaited before anything that block declared ends”. Also, “a task still pending where its lender's scope exits SHALL be awaited there, before the lender ends.” O12.6, lines 679–682, adds “Where the lifted call itself produces a task, what it was granted is held until that inner task is awaited too.” Apply these lifetimes to admitted task holders. |

| Matrix column | Contract on that exit, for every applicable row above |
| --- | --- |
| Failed Result | E3.1–2, 3.4, lines 104–107, 114–116: “yields a Result's success payload or returns its error from the enclosing callable.” “The operand SHALL be evaluated once. On error, expressions sequenced after the propagation point SHALL NOT execute in that callable.” “Propagation SHALL perform the same scope cleanup and ownership transfers as the corresponding explicit early return.” No entry, one release per live linear obligation in the scopes left, then the error reaches the caller. For a chain clause, E3.8 (lines 126–129) instead says “Constructors and other contexts without such a destination SHALL refuse it”. |
| Foreign throw | E preamble, lines 10–13: “foreign code can fail outside those contracts.” E5.5, lines 225–227: “A raw, unhandled foreign exception SHALL remain an unhandled runtime failure.” D14.3, line 227: “THE CSharp_Emitter SHALL emit `try/finally` blocks around scopes with linear/relevant variables to ensure `Drop()` is called even when exceptions occur.” Unwind the expression while the exception passes through it. A callee's *own* throw is after entry. |
| Faulted await | D7.5, 7.8, lines 128, 131: “`await task` SHALL be syntactic sugar for `task.Drop()`” and “IF a `Task<TResult>` faults and `Drop()` is invoked, THEN `Drop()` SHALL propagate the exception.” E6.4, lines 282–284: “Successfully creating a foreign object or task SHALL NOT establish that its later operations cannot fail.” Preserve the pending value over suspension and release on unwind. The task is a different obligation from the token. For a native clause, structured concurrency 4.5 says “THE `await` keyword SHALL be valid in both Sync_Context and Async_Context method bodies.” It does not explicitly address chain clauses (`specs/structured-concurrency/requirements.md:82`). If admitted there, failure while obtaining the integer still owes one token drop. Neither design requires an async C# constructor: a typed preparation helper can complete the task in the legal synchronous constructor context with the guard live. That lowering is proposed, not exercised by the direct-await probe. |
| Direct control transfer | D4.7, line 87: “WHEN a method has multiple exit points (early returns, break, continue), THE Compiler SHALL insert `Drop()` calls for all live linear/relevant variables at each exit point.” O21.8, lines 1234–1238: “An early exit, by `return`, `break` or `!`, ends every scope it leaves in the same way.” E3.5, lines 117–118: “Propagation inside a lambda or local function SHALL return from that callable, not an enclosing caller.” Apply the exit rule where the grammar admits an exit. A nested callable's normal return supplies its own result; it cannot abandon the enclosing call. |

**Required outcome by probe.** For each of the three executable exit columns, the full-expression and move rules above imply one token drop in Fresh, Direct, Receiver, Nested, Returned, Lent, NestedLoan, Constructor, Owner, SomeArm, NoneArm, Switch, Initializer, Split, Operator and ElementCall. For Initializer that drop runs through the already constructed box if the store completed. In Choices/Clone the program explicitly calls the clone method: two different tokens must each drop once. O6.1 describes its result as “a fully unique copy” (line 361). The implicit copies observed in Core/Owner and the other Choices rows do not add a second required drop to the v3 program: O6.5 says auto-clone “SHALL apply when the source of a move into an owned destination is a Lease of an Owned_Value” and “The source is a Lease name” (lines 372–373, 379). O21.7 above also puts any such inserted call after the written operand calls. On abandonment before that point only the original or chosen fallback exists. More/Tuple (stored), List/ListEntry and Elements/Collection are v3 refusals under O14.4 or G3 above. No v3 execution count applies to them or to the direct-control column.

D4.5, line 85, prescribes “reverse declaration order (last declared, first dropped)” for multiple locals. The text quoted above settles *who* owns a temporary on abandonment. It does not explicitly order two unnamed siblings' drops. Both proposals unwind them in reverse acquisition order, inside the enclosing locals' cleanup. E6.3, lines 280–281, says “The compiler SHALL NOT silently absorb its exception to preserve a pending Result.” Use nested cleanup so an older obligation is attempted even when a newer drop throws. Neither design selects a new policy for aggregating simultaneous failures.

## 3. Two ways to protect the evaluation

Both designs use the bound operation and parameter or receiver level. For each operand, distinguish a value already produced from a place to look up at entry. Save an arm decision and any effectful location components once. Read copyable operands where reached. Delay the final read of an owned place and any inserted clone according to O21.7 quoted above. In particular, evaluating `Risky()` first in `Take(Make(), Risky()!)` would suppress the observable `make` on failure. Reordering only the final read of a named place cannot protect a written call.

The C# below specializes the two requested calls to a linear reference type `Token`, static `Sink.Take`, and the probe's `Result<int, string>`. Each body returns success with zero after the call. The second form takes an owned optional parameter `a`; `Risky()` has no access to that parameter. The outer guard shows who releases its present arm. Use the type's normal release chain in general (Lower/`DropInsertion.cs:85–88,100–140`). Each listing uses the C# alias `using IntResult = Standard.Result__Standard_Int32__Standard_String;` from the emitted probe (Core/out/Probe/Program.cs:120–134).

### A. Track each outstanding temporary in the lifetime plan

Record the producing expression, its type and full-expression scope, and the operation which can take its result. A successful production arms one typed slot. Record a transfer on **entry to the actual taker**, with its runtime path predicate. An abandonment leaves the slot armed. For a fresh argument lent to a call, record the borrowing call and its completion as the release point. Keep its bit armed at entry. End the grant, then drop the token on return or unwind from that call. A task that retains the grant has the later completion point described below. For a named place, retain its existing owner and record only the delayed handoff. When a selection can yield either, the plan carries a choice of origins. It never creates two simultaneous obligations for the same value.

`Take(Make(), Risky()?)`:

```csharp
IntResult FreshA()
{
    Token pending = default!;
    bool held = false;
    try
    {
        pending = Make();
        held = true;
        var r = Risky().Inspect();
        if (r.IsTuple_2_Boolean_String)
        {
            return IntResult.Failure(r.AsTuple_2_Boolean_String.Item2);
        }

        int n = r.AsTuple_2_Boolean_Int32.Item2;
        held = false;
        Take(pending, n);
        return IntResult.Success(0);
    }
    finally
    {
        if (held) { pending.Drop(); }
    }
}
```

`Sink.Take(a ?? Make(), Risky()?)`:

```csharp
IntResult SelectedA(Token? a)
{
    bool ownsA = true;
    try
    {
        Token pending = default!;
        bool held = false;
        try
        {
            bool useA = a is not null;
            if (!useA)
            {
                pending = Make();
                held = true;
            }

            var r = Risky().Inspect();
            if (r.IsTuple_2_Boolean_String)
            {
                return IntResult.Failure(r.AsTuple_2_Boolean_String.Item2);
            }

            int n = r.AsTuple_2_Boolean_Int32.Item2;
            Token argument = useA ? a! : pending;
            if (useA) { ownsA = false; }
            else { held = false; }
            Sink.Take(argument, n);
            return IntResult.Success(0);
        }
        finally
        {
            if (held) { pending.Drop(); }
        }
    }
    finally
    {
        if (ownsA) { a?.Drop(); }
    }
}
```

For several pending values, open nested cleanup regions in acquisition order. At each entry, clear only the bits for the operands that operation consumes, after the last possibly failing argument conversion, inserted clone, receiver/location computation and await. The instructions between clearing and dispatch must be non-throwing local loads or stores. Preserve the original dispatch kind. A null-conditional call first tests the receiver and skips the argument region on absence. An ordinary null receiver can fail *after* argument evaluation but *before* entry. Evaluate the arguments, then gate the clears on the saved receiver being present and allow the original null dispatch to throw. Apply the same check to an invocable delegate. A throw from inside an entered callee sees its bit already clear. The four ordinary-call listings cover static Mist callees with no failing type initialization. A general lowering must also account for pre-body work performed by dispatch itself. For example, if CLR type initialization is required and may fail at a static call, complete it at the dispatch point while the guards are armed, before clearing them. For a generated constructor, pass the live guard through its initializer as described below. The first constructor that installs parameter cleanup acknowledges that particular transfer. An external taking call needs an interop contract for when custody passes. The probes exercise a foreign *later argument*, not transfer of a token into foreign code.

**Named owners.** Replace the relevant `Settled` and selected-leaf marks with an explicit grouped entry action. Leaving an old `Handed(a, ref ownsA)` at the early spill would defeat the new guard. Delay reading the place even if its pointer/reference could be copied cheaply: a later operand may replace its contents. Capture effectful address components once, with location semantics for by-ref arguments and struct receivers. If an earlier optional's presence proof is invalidated, validate the projected access under the ordinary narrowing rules before treating it as a present place. The two examples have a stable proof. A pattern-bound owner whose arm ends before the call must instead transfer custody to the enclosing expression on that arm (Check/`UsesTable.Selections.cs:49–79`).

**Cost.** For one unconditional fresh value the general form uses a typed slot, one Boolean, two flag writes after initialization, one guarded finally, and one test on normal exit. For a mixed selection add one arm decision. Ordinary calls need no heap collection, closure, or boxing. A suspending call may need state-machine fields for each live slot and bit. Plain copyable arguments need no change. Prune regions only if no path after production can abandon before entry and the call is certain to enter. No byref-like value can be kept across suspension by boxing it; respect the target's legal lifetime when deciding whether the source is compilable.

### B. Split argument preparation from dispatch

Record each consumer's ordered preparation steps and the **prefix of acquisitions** on the path to each step. After a value has actually been produced, open a lexical cleanup region for the remaining preparation. A single `ready` bit per consumer tells all those regions whether preparation completed. On the success edge leave the regions and immediately invoke the prepared call. This split applies where dispatch has a proven nonthrowing path to entry. Native constructor chains need the protocol below. For a mixed selection specialize the continuation by which arm ran. The named arm uses its owner's existing scope. Only the freshly produced arm opens another region.

`Take(Make(), Risky()?)`:

```csharp
IntResult FreshB()
{
    Token argument = Make();
    int n;
    bool ready = false;
    try
    {
        var r = Risky().Inspect();
        if (r.IsTuple_2_Boolean_String)
        {
            return IntResult.Failure(r.AsTuple_2_Boolean_String.Item2);
        }

        n = r.AsTuple_2_Boolean_Int32.Item2;
        ready = true;
    }
    finally
    {
        if (!ready) { argument.Drop(); }
    }

    Take(argument, n);
    return IntResult.Success(0);
}
```

`Sink.Take(a ?? Make(), Risky()?)`:

```csharp
IntResult SelectedB(Token? a)
{
    bool ownsA = true;
    try
    {
        Token argument;
        int n;
        if (a is not null)
        {
            var r = Risky().Inspect();
            if (r.IsTuple_2_Boolean_String)
            {
                return IntResult.Failure(r.AsTuple_2_Boolean_String.Item2);
            }

            n = r.AsTuple_2_Boolean_Int32.Item2;
            argument = a;
            ownsA = false;
        }
        else
        {
            argument = Make();
            bool ready = false;
            try
            {
                var r = Risky().Inspect();
                if (r.IsTuple_2_Boolean_String)
                {
                    return IntResult.Failure(r.AsTuple_2_Boolean_String.Item2);
                }

                n = r.AsTuple_2_Boolean_Int32.Item2;
                ready = true;
            }
            finally
            {
                if (!ready) { argument.Drop(); }
            }
        }

        Sink.Take(argument, n);
        return IntResult.Success(0);
    }
    finally
    {
        if (ownsA) { a?.Drop(); }
    }
}
```

Only one copy of `Risky()` runs per invocation. Group transfers by consumer, including named owners previously covered by `Settled`. A nested call has its own completion bit. The native constructor chain below requires an additional handoff after preparation. For absentable dispatch its failing path performs the null dispatch *inside* preparation with the bit false, after argument effects. The proven-present path sets the bit and dispatches outside. Any scope that must perform other, potentially failing work between preparation and entry invalidates this split: keep that work in preparation under protection. For a freshly produced argument lent to the call, extend its own region through dispatch and the end of the grant. That region drops unconditionally. The consumer’s `ready` bit governs only transfers to owned parameters.

**Cost.** One result local per saved value, one success bit for a group taken together, and one nested handler/test per acquired value. There is no Boolean per untaken branch or per group member. A sequence of independent selections can duplicate the rest of the emitted preparation at every split. Sharing those continuations requires representing branch provenance again. Runtime still evaluates each written call once along its path. Like A, suspension can extend the lifetime of saved locals into the async state machine.

### A temporary lent to an inner call

For `int n = Combine(Measure(new Token()), Later(flag));`, split the initializer at the inner call. Both designs carry its integer result to the next operand. The following C# shows the emitted sequence under A (`SLOTS`) and B (the other branch).

```csharp
static int Nested(string flag)
{
    int measured;
#if SLOTS
    Token loan = default!;
    bool held = false;
    try
    {
        loan = new Token();
        held = true;
        measured = Measure(loan);
    }
    finally
    {
        if (held) { loan.Drop(); }
    }
#else
    Token loan = new Token();
    try
    {
        measured = Measure(loan);
    }
    finally
    {
        loan.Drop();
    }
#endif
    int n = Combine(measured, Later(flag));
    Console.WriteLine("after declaration");
    return n;
}
```

A records the produced leaf and the inner call’s release edge. B records the successful acquisition as the start of a region whose last operation is the inner call. If construction throws, A’s bit is clear and B has yet to enter the region. Evaluate remaining **inner** arguments and any conversions inside that region. An early return or a throw there releases the token before entry. An exception from `Measure` unwinds the same handler after entry. Only the inner handler owns this token in either design. Exclude that leaf from the statement and declaration cleanup lists, including on propagation. A fresh receiver lent to a member uses the same boundary. Borrowing an existing named owner ends the grant there and leaves the owner responsible for its eventual drop.

If one call both takes and borrows arguments, keep their cleanup regions nested in acquisition order. In B, a loan acquired inside an owned argument’s preparation can require dispatch inside both handlers. On a proven entry path set the owned group’s `ready` bit immediately before dispatch. Its handler will skip transferred arguments even if the callee throws. Leave every loan handler active through completion.

On normal return, save the result before running the loan cleanup. If the result is itself linear, the enclosing expression must protect it even if releasing the loan throws. A arms the result slot on return, inside the loan’s `try`. B can export the result to a typed slot with a produced bit outside that region and start the outer preparation there. The outer guard sees a produced result on loan-cleanup failure and an empty slot on callee failure. For several loans use nested handlers so that a throwing drop cannot skip another live obligation.

**Suspension.** If a later inner argument awaits, keep the acquired slot or region live across that await. If the borrower itself produces a task, protect task creation and keep the token until the matching await returns or faults, including cancellation. For a direct await, emit `measured = await MeasureAsync(loan, await PrepareAsync());` inside the same `try`. After the handler exits, an await in a later **outer** operand has only the saved integer. For an admitted task local or discarded task, carry the loan with that specific pending task on successful task creation. Use one cleanup record across that handoff. At its explicit or implicit join, release in a finally around the await and retire the record even on a fault or a throwing drop. If the lender’s scope exits first, perform the required join there. Retiring the record makes the release happen once even when control later reaches a scope-exit join. For a lifted task returning another task, follow the grant through the required inner join. The task and grant requirements are quoted in section 2. An ordinary completed integer declaration carries no such pending task.

### Constructor entry through `: this(...)` and `: base(...)`

Consider `Target(owned Token t, string flag) : this(t, Later(flag))`. There are two calls. The outer constructor already owes its parameter when it evaluates `Later`. The target constructor takes `t` only if that chain call runs. In `: this(new Token(), Later(flag))`, the chain expression itself owes the fresh token as soon as construction succeeds. Clearing the original guard at `new Target(...)` loses the token if `Later` throws. Leaving it armed until the **outer body** begins can drop it twice if the inner body takes it and throws. In that case the outer body is unreachable.

**A. Carry the same guarded slot down the native chain.** Generate a typed frame per active construction. Emit `var f = new Frame(); try { /* evaluate operands and run new */ } finally { f.Release(); }` at the construction site. The appendix shows that caller for both designs. Pass the frame explicitly to compiler-generated constructor overloads, including across a generated base-class boundary. Each new acquisition has a slot. A forwarded owner carries the identity of its existing slot. Entry changes which parameter is responsible for it. Passing the slot through a chain never arms a second release. At the first protected body that takes the parameter, remove the fallback *inside* its parameter-cleanup region, before any user code. A body that moves the parameter uses the ordinary move-aware exit cleanup.

Here is the C# for one non-null reference slot and a target body that never moves its parameter. `Later(e)` either yields an integer or throws. The frame already exists when a token is produced, and its field writes cannot invoke user code.

```csharp
sealed class Frame
{
    public Token? Held;
    public Token Hold(Token t) { Held = t; return t; }
    public void Release()
    {
        var t = Held;
        Held = null;
        t?.Drop();
    }
}

partial class Target : Prologue
{
    internal Target(Frame f, Exit e) : this(f, f.Hold(new Token()), Probe.Later(e), e)
    { Probe.FailAt(e, Exit.Outer); }

    internal Target(Frame f, Token t, Exit e) : this(f, t, Probe.Later(e), e)
    { Probe.FailAt(e, Exit.Outer); }

    internal Target(Frame f, Token t, int n, Exit e) : base(e)
    {
        try
        {
            f.Held = null;
            Probe.Entered++;
            Probe.FailAt(e, Exit.Body);
        }
        finally { t.Drop(); }
    }
}

partial class Derived : Target
{
    internal Derived(Frame f, Exit e) : base(f, f.Hold(new Token()), Probe.Later(e), e)
    { Probe.FailAt(e, Exit.Outer); }

    internal Derived(Frame f, Token t, Exit e) : base(f, t, Probe.Later(e), e)
    { Probe.FailAt(e, Exit.Outer); }
}
```

On a later-argument throw, the frame drops either the token just made inside the clause or the parameter of the abandoned outer constructor. If the target's own base constructor throws before the target's cleanup starts, the same fallback runs. Once the protected target body takes the token, only its parameter cleanup runs, on success or throw. A throw in an outer body after the inner body returns also finds an empty slot. A constructor forwarding through more than one hop passes the same slot along. If a deeper initializer passes the token to a different consuming operation, that operation claims the same slot at its own entry. Other owned parameters keep their slots until their own takers enter or their own scopes exit.

The example forwards a parameter whose binding `Later(e)` cannot change. In general, emit a static helper for the argument list when preparation needs statements. Evaluate written calls and conversions in order, re-read selected places at the transfer point and pass one prepared argument group to the bound overload. For an incoming named owner, keep its caller flag through all operands of `new`. Use a generated delegating entry overload whose first action in its `: this(...)` clause adopts those slots for the outer parameters, before any source initializer. Carry owner handles by reference or in shared typed storage so that both sides can see the change. A nonthrowing group of stores can move custody from caller slots to frame slots there, or the two scopes can share the storage with an entry bit selecting its release scope. This distinguishes failure to enter the *outer* constructor from abandonment of its *inner* call. Claim each incoming group even if the constructor never forwards it. Seed the written body from the state after its chain call. A forwarded parameter that the target took stays moved when the outer body resumes. Release a temporary lent directly to the chain target when that target returns or unwinds. If a nested borrower supplies a chain operand, release its temporary in preparation when that borrower finishes, before evaluating the next operand. End each remaining owned parameter at its own body exit. Use the enclosing construction cleanup as the fallback for a native pre-body interval that cannot contain a C# handler. Nested constructions have independent frames.

**B. Prepare the chain arguments in a protected helper.** Keep the lexical suffix regions from B. A native chain clause cannot enclose a statement `try`, and completion of its last operand does not prove target entry. On successful preparation, export the completed group to the construction frame and pass a typed packet into the actual `this` or `base` clause. The `ready` bit at this seam means that the frame has accepted the helper's obligations. The receiving overload forwards to the same protected target body as A. A forwarded owner is already backed by the frame and needs only a reference to that slot. For example, the C# for B's fresh and forwarded paths is:

```csharp
readonly record struct Packet(Frame Frame, Token Token, int Number, Exit Exit);

static partial class Probe
{
    internal static Packet PrepareFresh(Frame f, Exit e)
    {
        var t = new Token();
        bool exported = false;
        try
        {
            int n = Later(e);
            var p = new Packet(f, t, n, e);
            f.Held = t;
            exported = true;
            return p;
        }
        finally { if (!exported) { t.Drop(); } }
    }

    internal static Packet PrepareForward(Frame f, Token t, Exit e)
    {
        int n = Later(e);
        return new Packet(f, t, n, e);
    }
}

partial class Target
{
    internal Target(Frame f, Exit e, bool b) : this(Probe.PrepareFresh(f, e))
    { Probe.FailAt(e, Exit.Outer); }
    internal Target(Frame f, Token t, Exit e, bool b) : this(Probe.PrepareForward(f, t, e))
    { Probe.FailAt(e, Exit.Outer); }
    internal Target(Packet p) : this(p.Frame, p.Token, p.Number, p.Exit) {}
}

partial class Derived
{
    internal Derived(Frame f, Exit e, bool b) : base(Probe.PrepareFresh(f, e))
    { Probe.FailAt(e, Exit.Outer); }
    internal Derived(Frame f, Token t, Exit e, bool b) : base(Probe.PrepareForward(f, t, e))
    { Probe.FailAt(e, Exit.Outer); }
}
```

The Boolean overload tag just lets the model run both designs side by side. B drops a fresh value inside the helper if the suffix throws. After export both designs use the same guarded slot across allocations, instance initializers, nested chain calls and entry into the written body. For several values, complete all potentially throwing preparation before exporting the group with plain stores. Keep by-reference operands in legal typed locations through dispatch. A heap packet containing managed references to stack locals would be invalid.

**Scope and cost.** The model covers calls from generated Mist to generated class constructors. Preserve each source constructor’s initializer order by making entry wrappers pure `this` delegations and running each original initializer once, at the corresponding native hop. Keep the public constructor signatures and the original overload binding. Use the extra overloads only where both sides can participate, with accessibility sufficient for generated derived types. A class-level `base` keeps its native clause. The flattened struct ancestor call can use statement-level guards at its emitted call site (Emit/`StructInitEmitter.cs:123–146,157–165`). The modeled reference frame costs one allocation per protected `new`, one argument per constructor hop, and a value plus an armed state per live obligation. B also passes a value-type argument packet and runs a handler for its preparation. A synchronous chain can use a typed stack frame passed by reference where C# lifetime rules allow it. Preserve coverage through all native initializers before removing the outer handler as an optimization.

An uninstrumented foreign constructor that itself *takes* a linear argument cannot acknowledge entry through this protocol. Similarly, a CLR caller invoking a raw public overload supplies no frame around `new`. A compatibility wrapper can protect its own preparation in a helper where all remaining steps up to a protected body are proved nonthrowing. If an opaque base can throw in the intervening interval, that proof fails. The model gives no exactly-once guarantee for that ABI without an agreed ownership boundary. A foreign call that merely *produces a later argument* needs no cooperation and is covered by both designs.

### Reaching the guarded constructor through a type parameter

Give each protected constructor a generated factory that owns a frame for the duration of its `new`. Select it from the bound constructor, including a synthesized constructor whose initializer reaches a protected base. Propagate the need for a frame through both `this` and `base` chains. The protected type supplies the frame layout, which an open caller cannot know. Allocate a fresh frame on every invocation. Cache only dispatch information.

**Witness dispatch.** At a closed construction witness, emit `() => Target.Construct()`. A generic method invokes that delegate and an open forwarding site passes it on. Inside the factory, A enters the slot-carrying overload. B enters the overload that prepares the packet. For signatures with arguments, evaluate the caller’s arguments under the ordinary guards first and pass the same pending owner handles to the guarded entry wherever a handoff is required. A bare `Func<..., T>` suffices for this zero-argument witness. For an owned input the compiler-private witness signature must carry the entry group described above, including through stored and forwarded witnesses, so that a failed delegate dispatch or type initialization can still leave custody with the caller. Locate the frame at actual invocation, since a stored witness may run repeatedly. A direct delegate invocation lets the constructor’s original exception escape.

**Native dispatch.** A static getter has no instance from which to read a witness. Lower its open `new T()` to a helper with the same `where T : new()` constraint. Give every participating concrete type a non-inherited metadata attribute naming its own guarded parameterless factory. Look up the factory once for the exact closed `T`, including a closing of a generic class. A type without the attribute uses the original `new T()` path. This admits foreign types, structs with implicit defaults and generated types whose chains need no protection. A derived type that needs protection must publish its own factory returning that derived type. Share the marker’s CLR type identity across producer and consumer assemblies. Reserve the factory name during emission to avoid a collision with a source member.

Invoke the marked factory with normal reflection invocation. Its `finally` runs *inside* the invocation boundary. This preserves the outer `TargetInvocationException` on the native route, with the actual escaping exception as its `InnerException`. The witness calls the same factory directly. It never adds that wrapper. The helper performs no retries. Apply this routing to native zero-argument witness fallbacks as well as open `new` in static members. For a known concrete product keep its original direct-call exception behavior. A synthesized parameterized constraint factory can call the corresponding guarded entry directly. The source locations for these dispatch choices are in section 1.

The C# below extends the constructor model above. Build once for A and once with `PREPARE` for B. The ordinary public constructor remains callable and uses a locally protected preparation helper for its prefix. Its signature satisfies `new()`. Both generated routes enter the overload inside `Construct`, so the frame also covers the interval after preparation succeeds and before a target body installs cleanup. The raw foreign-caller question in section 4 concerns that interval.

```csharp
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
sealed class GuardedDefaultAttribute(string factory) : Attribute
{
    public string Factory { get; } = factory;
}

static class NativeDefault<T> where T : new()
{
    static readonly System.Reflection.MethodInfo? factory = Find();

    static System.Reflection.MethodInfo? Find()
    {
        var type = typeof(T);
        if (Attribute.GetCustomAttribute(type, typeof(GuardedDefaultAttribute), false)
            is not GuardedDefaultAttribute entry) { return null; }
        return type.GetMethod(entry.Factory, System.Reflection.BindingFlags.Public |
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly, Type.EmptyTypes)
            ?? throw new MissingMethodException(type.FullName, entry.Factory);
    }

    public static T Create() => factory is null ? new T() : (T)factory.Invoke(null, null)!;
}

static class NativeProperty<T> where T : new()
{
    public static T Value => NativeDefault<T>.Create();
}

[GuardedDefault(nameof(Target.Construct))]
partial class Target
{
    public Target() : this(Probe.PrepareFresh(new Frame(), Probe.Mode))
    { Probe.FailAt(Probe.Mode, Exit.Outer); }

    public static Target Construct()
    {
        var f = new Frame();
        try
        {
#if PREPARE
            return new Target(f, Probe.Mode, true);
#else
            return new Target(f, Probe.Mode);
#endif
        }
        finally { f.Release(); }
    }
}

static partial class Probe
{
    internal static Exit Mode;
    static T ViaWitness<T>(Func<T> make) where T : new() => make();
    static Target Witness() => ViaWitness<Target>(static () => Target.Construct());
}
```

For either design, witness dispatch adds one guarded factory call per construction and no metadata lookup. Native open dispatch adds one attribute lookup per closed type, one method lookup for a marked type, a cached branch per call and reflection invocation for a marked type. Unmarked types take the native fallback after the branch. The frame and handler costs are the same as for direct protected construction. Generated code intended for trimming must retain the marker and root the named factory and its invocation metadata for every participating generic definition. The model below exercises ordinary .NET 10 execution. It does not measure trimmed or ahead-of-time deployment.

### Coverage and impact

| Case | What A and B must emit |
| --- | --- |
| Fresh, selected, named, receiver | For A, arm only the produced leaf. For B, enter only its suffix region. Keep named locals, parameters and eligible fields live until entry. For a consuming receiver include it in the entry group; for a leased fresh receiver keep its cleanup active through the call and any required completion of the loan. Retain the scope of an actual grant to a name, Result carrier transfers and the caller’s `with` scopes. For a temporary lent inside a statement or initializer, use the nested-call release above. |
| Nested call, conversion, operator, constructor | Each has its own entry and successful result production. In `Take(Pass(Make()), X)`, transfer to `Pass` at its entry; a normal return gives the result a new obligation, even if its identity is the argument. An exception in `Pass` cannot trigger the caller's old-argument cleanup. A declared operator takes operands by its signature. A short-circuited branch never acquires its operands. |
| Native constructor-chain arguments | Use the synthetic chain call as the transfer point for both designs. A carries the live slots through the clause. B exports the prepared prefix into the construction frame before dispatch. An entered target that takes a parameter cancels its fallback exactly once. |
| Generic constructor entry | Both designs use the same chain plan at the constructed type. A witness calls the guarded factory directly. A native open site resolves the concrete type’s guarded factory and preserves native wrapping. The factory supplies A’s slots or B’s packet path on every invocation. An earlier argument pending at the *outer* call stays under its own guard throughout. |
| Initializer | Emit construction at its proper step and protect the constructed container before evaluating the entries. Lower each entry in place. A field takes at the store, a setter or `Add` at entry. End the element's separate obligation there. On a later failure drop the container once, including what it now owns. This requires splitting the initializer even for propagation in a later entry; merely attaching flags to the existing pre-construction spills would change observable call order. For Mist-defined init-only properties, the emitter would also need an initialization-only helper that can legally perform the original setter body. Keep ordinary object-initializer emission on the fast path. The spelling required by the existing initializer spec needs an owner decision below before adopting statement lowering for these cases. |
| Tuple deconstruction and collection | Protect produced components before the next component runs and transfer each once when targets take them. A uses per-component events. B nests regions until the group commits. Do not introduce an aggregate drop for a tuple the contract refuses. Keep ordinary element production in source order, and retain the v3 refusal for an array of owned values. If inspecting a pre-port admitted literal for parity, its abandoned prefix can use these same regions without defining disposal of a completed array. |
| All applicable exits | A's armed bits or B's still-open preparation regions release the live prefix on propagation, synchronous unwind, and unwind after suspension. Both require nested finally blocks, including between separate consuming operations. Neither needs a new source control-transfer expression. Re-enter a loop with empty pending state. Never extend a region into a deferred lambda/async body's execution simply because its syntax appears inside the argument. |

**Purity and the ownership check, for both designs.** Expose a shared enumeration of possible implicit releases, keyed by producer, release type and exit, with the acquisition syntax for diagnostics. For constructors, associate each prefix failure with the synthetic chain call and the constructor whose parameter or expression owes the drop. Purity already registers the chain-argument roots (`ProgramAnalysis/PurityInference.cs:245–257`). Purity should include the possible impure drop on the abandoning path even when the success path always transfers. Deduplicate against existing loans, Result carriers, installed owners and the named owner's normal exit. Count the container after a completed field store, or its pending value before the store. The implementation point is `ProgramAnalysis/PurityJudge.Exits.cs:47–117,144–165,246–259`. This is a count of possible calls for analysis, distinct from how many times a conditional handler runs.

For a call loan, attribute the implicit drop to the borrowing call’s completion or abandonment. Purity already enumerates it by parameter at `ProgramAnalysis/PurityJudge.Exits.cs:109–117` and separately visits a declaration’s own loans at lines 70–79. Reuse that attribution once. The ownership check’s `Finished` enumerates temporary Ends across a full expression (Check/`UsesTable.Ends.cs:108–126`). Place the temporary’s End and its drop’s context reads at grant release. For the synchronous inner call this precedes the next sibling operand. For a task-held grant the corresponding point is its join. Exclude the same obligation from the later full-expression End and from an early return after that call. A grant to a name still ends at the name’s scope exit.

Keep the check's source Place, tier, and simultaneous-use rules. A hidden C# local is no additional Mist move or grant. Consume the inferred clone/tier decisions when planning. `Check/UsesTable.Ends.cs:108–144` already couples an End to the context reads of its drop, and `Check/UsesTable.Declarations.cs:214–230` deals with propagation. For an unwind absent from the ordinary graph, judge the new implicit drop's context uses in the state at abandonment, after inner grants end and before enclosing scopes leave. Share that exit description with the check if it cannot already prove the identical End and context at that point. Do not count every syntactically possible leaf as a runtime release. This extends the coverage of implicit calls, without introducing an ownership diagnostic for a compiler-created flag.

**Estimated implementation footprint** (estimates of added or changed production lines, excluding tests). Locations in the source table above are the integration points. Proposed filenames are suggestions.

| Area | A | B |
| --- | --- | --- |
| Flow | `LifetimePlan.cs`, `LocalLifetimes.cs`, `LifetimeOwners.cs`, new `PendingOperands.cs`: 140–230 lines for origin, ordered acquisition, entry groups and exits. | Same files, new `ArgumentPreparation.cs`: 200–320 lines including continuation splits and shared prefixes. |
| Backend | Lower/`LifetimeLowering.cs`, Emit/`BodyEmitter.Sequencing.cs`, `UnitHoisting.cs`, a new `PendingArgumentEmitter.cs`, small hooks at `BodyEmitter.cs`: 190–320 lines. Reuse held slots and typed release. | Same sequencing hooks, new `PreparationEmitter.cs`: 260–420 lines for lexical regions, branch joins and dispatch outside the protected prefix. |
| Call loans | For both, allow another 50–90 lines across Flow/`LentValues.cs`, Lower/`LifetimeLowering.cs`, the sequencing emitter and pending-task cleanup to distinguish a named grant, a call’s own loans and their joins. A needs a slot and guard while the loan can be live. | B needs a typed local and an unconditional handler per acquired loan. A deferred join or a linear result crossing a loan cleanup can also need a slot and a bit. |
| Aggregate/entry sites | For each design allow another 100–190 lines across initializer, operator, tuple, receiver and conditional-call emission. See Emit/`BodyEmitter.cs:1179–1191,1243–1277,1430–1451,2631–2691` and Lower/`ConstructorInitializers.cs:10–31`. | Same sites, with extra preparation branches included in B's backend estimate. |
| Constructor chains | Allow another 110–180 lines in Flow/`LifetimePlan.cs`, Emit/`ConstructorEmitter.cs`, Emit/`BodyEmitter.cs:1578–1580,2594–2691` and a generated frame helper for the chain call, each parameter’s source slot and its protected entry. | Allow 150–230 lines at the same sites for group export, typed packets, helper emission and the receiving overload. |
| Generic constructor dispatch | Both designs: allow another 100–180 lines across Lower/`ConstructorWitnesses.cs`, Emit/`BodyEmitter.cs`, `TypeEmitter.cs`, `ConstructorEmitter.cs` and generated support for the marker, guarded factory and open helper. Carry the protected-entry decision through concrete, stored, forwarded and native factories. The dispatch wrapper introduces no additional logical drop for purity or ownership to count. | Same. |
| Analysis consumers | Both: roughly 50–100 lines across `PurityJudge.Exits.cs`, Check/`UsesTable.Ends.cs` and the exit-state reader. Reuse existing End and context projections. | Same. |

## 4. Recommendation

Choose **A**. It keeps one copy of the later operands across a join and composes with the existing guarded releases. Correctness depends on recording **two distinct events**: completion of production and entry to the particular operation that consumes it. Treating an existing hoist temporary as an owner, or clearing every bit at the end of a statement, cannot distinguish abandonment from a throw after entry. For a loan, use the borrowing call’s completion as the release point. The nested probe makes this difference visible even on success. A also carries a fresh chain argument through a native initializer directly. B needs a second transfer from the preparation helper to the construction frame.

For acceptance, use a drop that records identity. On a pre-entry failure, expect one drop per successfully produced linear value and no entry marker. On success and on an entered callee's own failure, expect only the callee to release transferred arguments. For constructor chains, exercise both a failure in the later operand and a throw in a target that took the token. In the model, also throw from the target’s base constructor and from the outer body after the inner body returns. Include two pending values with a throwing inner cleanup, a later operand that replaces an earlier named owner, both arms of a mixed selection, skipped optional access, a fault after suspension, and an initializer with an observable constructor and setter. Those distinguish premature handoff, duplicate cleanup, and reordered effects.

**Questions for the language owner**

1. Should reverse acquisition order for independent, unnamed temporaries in the same full expression be observable language behavior? Either answer permits exactly-once release. Making the order observable would require implementations to preserve it.
2. May an initializer that needs protection be lowered to a sequence of construction and stores, provided constructor, setter, and drop effects retain their order? Property-initializers 8.1–2 currently say “THE Emitter SHALL emit a Mist `new` expression with a Property_Initializer_Block as a C# object creation expression with an object initializer” and “THE Emitter SHALL emit each Property_Assignment as `PropertyName = expression` within the C# object initializer braces” (`specs/property-initializers/requirements.md:119–120`). Approval permits the initializer row above. Keeping the C# form would require another mechanism, such as instrumenting a Mist-defined constructor to expose its newly constructed instance to the expression guard before the first entry runs. An external init-only setter cannot be rewritten inside its declaring type. The ordinary call cases do not depend on this choice.
3. Should a factory that brackets `new` be a supported .NET ownership-transfer API for external callers crossing an opaque native base? Generated Mist code already reaches the guarded entry through direct and generic calls. Making the compiler-generated factory a supported interop API would also commit its signature and ownership behavior to external callers. The quoted rules give no CLR calling convention for carrying it. Requiring an ordinary raw constructor call to suffice in this case would need a different implementation at the boundary.

## Appendix. Reproduce an ordinary expression

From the repository root with the pinned .NET SDK, initialize the Storm submodule and build the compiler and the existing foreign fixture. `Boundary.Invoke("bad")` throws synchronously and `FaultLater()` throws after `Task.Yield()` (`samples/ClrCatch/Foreign/Boundary.cs:49–64`). The outer `Exception.Catch` lets the probe observe the result after the stack unwinds.

```sh
git submodule update --init
dotnet build Mist.slnx
dotnet build samples/ClrCatch/Foreign/Foreign.csproj
mkdir -p obj/inflight
```

Save the following as `obj/inflight/replay.py`. Run, for example, `python3 obj/inflight/replay.py Core` for the factory result or `python3 obj/inflight/replay.py Controls` for the moved owner and selected arms. Each group is one Mist project with three independent methods per row. The generator writes the Mist source literally, with one substitution for the later operand. The forms with and without a declared `Clone()` are deliberate.

```python
from pathlib import Path
import subprocess
import sys

groups = {
    "Core": "Fresh Direct Owner Receiver Nested Returned Lent Constructor",
    "Choices": "Clone NoneArm SomeArm Switch",
    "Controls": "Owner SomeArm Switch",
    "Absent": "NoneArm",
    "Init": "Initializer",
    "More": "Tuple Split Operator ElementCall",
    "List": "ListEntry",
    "Elements": "Tuple Split Collection Operator",
}
bodies = {
    "Fresh": 'Take(Make(), X);',
    "Direct": 'Take(new Token(), X);',
    "Owner": 'var a = Make(); Take(a, X);',
    "Receiver": 'Make().Visit(X);',
    "Nested": 'Use(Take(Make(), X));',
    "Returned": 'Take(Pass(Make()), X);',
    "Lent": 'Look(Make(), X);',
    "Constructor": 'var receiver = new Consumer(Make(), X);',
    "Clone": 'var a = Make(); Take(a.Clone(), X);',
    "NoneArm": 'Token? a = None(); Sink.Take(a ?? Make(), X);',
    "SomeArm": 'Token? a = Make(); Sink.Take(a ?? Make(), X);',
    "Switch": 'var a = Make(); Sink.Take(Pick() switch { true => a, false => Make() }, X);',
    "Initializer": 'var box = new Box() { Item = Make(), Number = X };',
    "Tuple": 'var pair = (Make(), X);',
    "Split": 'var (t, n) = (Make(), X);',
    "Operator": 'var n = Make() + X;',
    "ElementCall": 'int[] items = [Take(Make(), X), 1];',
    "ListEntry": 'var items = new System.Collections.Generic.List<Token>() { Make(), From(X) };',
    "Collection": 'Token[] items = [Make(), From(X)];',
}
source = '''using Standard;
using System;
using ClrCatchFixture;
namespace Probe;

public linear class Token
{
    public Token() { Console.WriteLine("make"); }
    public void Drop() { Console.WriteLine("drop"); }
    public void Visit(int n) { Console.WriteLine("enter"); }
    public owned Token Clone() { return new Token(); }
    public static int operator +(owned Token t, int n) { return n; }
}
public class Sink
{
    public static int Take(owned Token t, int n) { Console.WriteLine("enter"); return n; }
}
public class Program
{
    public static owned Token Make() { return new Token(); }
    public static owned Token From(int n) { return new Token(); }
    public static Token? None() { return void; }
    public static bool Pick() { return true; }
    public static int Take(owned Token t, int n) { Console.WriteLine("enter"); return n; }
    public static owned Token Pass(owned Token t) { return t; }
    public static void Use(int n) { Console.WriteLine("outer"); }
    public static void Look(frozen Token t, int n) { Console.WriteLine("enter"); }
    public static Result<int, string> Risky() { return "failed"; }
'''
group = sys.argv[1]
names = groups[group].split()
if group in ("Controls", "Absent"):
    source = source.replace("    public owned Token Clone() { return new Token(); }\n", "")
if group == "Absent":
    source = source.replace("Token? None()", "owned Token? None()")
if "Operator" not in names:
    source = source.replace("    public static int operator +(owned Token t, int n) { return n; }\n", "")
if "Initializer" in names:
    source = source.replace("public class Sink", """public linear class Box
{
    public Token? Item;
    public int Number;
}
public class Sink""")
if "Constructor" in names:
    source = source.replace("public class Sink", """public class Consumer { public Consumer(owned Token t, int n) { Console.WriteLine("enter"); } }
public class Sink""")

modes = [
    ("Early", "Result<int, string>", "Risky()!"),
    ("Throws", "int", 'Boundary.Invoke("bad")'),
    ("Faults", "async int", "(await Boundary.FaultLater())"),
]
for name in names:
    for mode, result_type, operand in modes:
        body = bodies[name].replace("X", operand)
        source += f"    public static {result_type} {name}{mode}() {{ {body} return 0; }}\n"
source += "    public static void Main()\n    {\n"
for name in names:
    source += f'        Console.WriteLine("{name}");\n'
    for mode, _, _ in modes:
        method = name + mode
        result = f"{method}()" if mode == "Early" else f"Exception.Catch({method})"
        message = "e" if mode == "Early" else "e.Message"
        source += f'        Console.WriteLine("{mode}");\n'
        source += f'        Console.WriteLine({result}.Inspect() switch {{ (false, var e) => {message}, _ => "ok" }});\n'
source += "    }\n}\n"
folder = Path("obj/inflight") / group
folder.mkdir(parents=True, exist_ok=True)
(folder / "Program.mist").write_text(source)
(folder / "mist.toml").write_text(
    'name = "Probe"\n[references]\n'
    'Foreign = { path = "../../../samples/ClrCatch/Foreign/bin/Debug/net10.0/Foreign.dll" }\n'
)
subprocess.run(["dotnet", "run", "--no-build", "--project", "Source/Mist.CLI",
                "--", "run", str(folder), "--quiet"], check=True)
```

**Ordinary-expression verification.** Seven executable groups, 22 row programs, 66 abandoned evaluations. The eighth group (`Elements`) checked the array refusal. Its other three rows ran separately in `More`. The appendix reproduced all eight original Mist sources and manifests byte for byte in a scratch directory. A separate C# harness compiled the four proposed method bodies against the probe’s emitted Int32/String Result carrier. Each design ran the direct call, present arm and absent arm on success, failed Result, pre-entry throw, and entered-callee throw. It checked entry count, preservation of the error or exception, and exactly one drop per token. Output: `24 design paths passed`. That check exercises the four listings; the generalization to aggregates, conditional dispatch, asynchronous lifetimes and cleanup that itself throws is design analysis.

## Appendix. Reproduce the nested loan

Use the foreign fixture and the same `mist.toml` as the ordinary probes. Save the following as `obj/inflight/NestedLoan/Program.mist` and run `dotnet run --no-build --project Source/Mist.CLI -- run obj/inflight/NestedLoan --quiet`. The driver prints a label before each of the four traces in section 1.

```mist
using Standard;
using System;
using ClrCatchFixture;
namespace Probe;

public linear class Token
{
    public Token() { Console.WriteLine("make"); }
    public void Drop() { Console.WriteLine("drop"); }
}
public class Program
{
    public static int Measure(frozen Token token) { Console.WriteLine("measure"); return 1; }
    public static int Combine(int a, int b) { Console.WriteLine("combine"); return a + b; }
    public static int Later(string flag) { Console.WriteLine("later"); return Boundary.Invoke(flag); }
    public static Result<int, string> Risky() { Console.WriteLine("later"); return "failed"; }
    public static async int Fault() { Console.WriteLine("later"); return await Boundary.FaultLater(); }

    public static int Run(string flag)
    {
        int n = Combine(Measure(new Token()), Later(flag));
        Console.WriteLine("after declaration");
        return n;
    }

    public static Result<int, string> Early()
    {
        int n = Combine(Measure(new Token()), Risky()!);
        Console.WriteLine("after declaration");
        return n;
    }

    public static async int Faults()
    {
        int n = Combine(Measure(new Token()), (await Fault()));
        Console.WriteLine("after declaration");
        return n;
    }

    public static int Bad() { return Run("bad"); }
    public static int Good() { return Run("ok"); }
    public static void Main()
    {
        Console.WriteLine("Throws");
        Console.WriteLine(Exception.Catch(Bad).Inspect() switch { (false, var e) => e.Message, _ => "ok" });
        Console.WriteLine("Success");
        Console.WriteLine(Exception.Catch(Good).Inspect() switch { (false, var e) => e.Message, _ => "ok" });
        Console.WriteLine("Early");
        Console.WriteLine(Early().Inspect() switch { (false, var e) => e, _ => "ok" });
        Console.WriteLine("Faults");
        Console.WriteLine(Exception.Catch(Faults).Inspect() switch { (false, var e) => e.Message, _ => "ok" });
    }
}
```

**C# replay.** In a scratch copy of the emitted `Probe/Program.cs`, replace the block-wide token guard in `Run`, `Early` and `Faults` with the inner `try/finally` from section 3. Use its `measured` in the original continuation. Keep the Result inspection, await, return and driver from the Mist run. Compiled with each design, all four paths printed `make / measure / drop / later`. The throw and fault ended with `foreign failure`, propagation with `failed`, and success with `combine / after declaration / ok`.

A second C# driver ran the section 3 listing and its direct-await variant, with controlled incomplete tasks for the inner preparation, borrower and outer operand. Each design passed five synchronous paths (success and throws from production, borrower, drop or later operand) and six asynchronous paths (pre-entry fault, synchronous borrower throw, borrower task fault or cancellation, outer fault and success). It checked token identity, exception identity, the trace and whether the token was live at each suspension it reached. Deferred task locals, discarded tasks and lifted nested tasks are design cases beyond this driver.

## Appendix. Reproduce the Mist chain probes

From the same repository root, save the following generator as `obj/inflight/chain-replay.py`. For each of `Throw`, `Outer`, `Result` and `Await`, run `python3 obj/inflight/chain-replay.py MODE` and `dotnet run --no-build --project Source/Mist.CLI -- run obj/inflight/ChainMODE --quiet`, replacing `MODE` with the name. The matrix gives the output after each label. These four projects exercise 16 runtime paths and eight compile-time diagnostics. The `ok` cases put the foreign exception on either side of the return from the target to its forwarding constructor.

```python
from pathlib import Path
import sys

mode = sys.argv[1]
folder = Path("obj/inflight") / ("Chain" + mode)
folder.mkdir(parents=True, exist_ok=True)
source = '''using Standard;
using System;
using ClrCatchFixture;
namespace Probe;

public linear class Token
{
    public Token() { Console.WriteLine("make"); }
    public void Drop() { Console.WriteLine("drop"); }
}
public class Target
{
    public Target(owned Token t, int n)
    {
        Console.WriteLine("entered");
        Boundary.Invoke("bad");
    }
    public Target(string flag) : this(new Token(), X) {}
    public Target(owned Token t, string flag) : this(t, X) {}
}
public class Derived : Target
{
    public Derived(string flag) : base(new Token(), X) {}
    public Derived(owned Token t, string flag) : base(t, X) {}
}
public class Program
{
    public static Result<int, string> Risky() { return "failed"; }
'''
if mode == "Outer":
    source = source.replace('Boundary.Invoke("bad");', 'Boundary.Invoke("ok");')
    source = source.replace('X) {}', 'X) { Boundary.Invoke("bad"); }')
argument = {"Throw": "Boundary.Invoke(flag)", "Outer": "Boundary.Invoke(flag)", "Result": "Program.Risky()!",
            "Await": "(await Boundary.FaultLater())"}[mode]
source = source.replace("X", argument)
cases = []
for target in ["Target", "Derived"]:
    for origin in ["Fresh", "Forward"]:
        for flag in ["bad", "ok"]:
            case = target + origin + flag
            arguments = ('new Token(), ' if origin == "Forward" else '') + '"' + flag + '"'
            source += f"    public static int {case}() {{ var v = new {target}({arguments}); return 0; }}\n"
            cases.append(case)
source += "    public static void Main()\n    {\n"
for case in cases:
    source += f'        Console.WriteLine("{case}");\n'
    source += f'        Console.WriteLine(Exception.Catch({case}).Inspect() switch {{ (false, var e) => e.Message, _ => "ok" }});\n'
source += "    }\n}\n"
(folder / "Program.mist").write_text(source)
(folder / "mist.toml").write_text(
    'name = "Probe"\n[references]\n'
    'Foreign = { path = "../../../samples/ClrCatch/Foreign/bin/Debug/net10.0/Foreign.dll" }\n'
)
```

## Appendix. Run the constructor-chain C# model

Create a .NET 10 console project with nullable reference types and implicit usings enabled. Put the two C# listings from “Constructor entry through `: this(...)` and `: base(...)`” and this driver together in `Program.cs`. Run `dotnet run --project obj/inflight/ChainModel`. The driver checks token identity and drop count, whether the target body entered, and whether the original exception escaped. The five exits distinguish abandonment of preparation, failure inside the native prologue, and failure after a successful handoff.

```csharp
enum Exit { Success, Later, Prologue, Body, Outer }

sealed class Token
{
    public static readonly List<Token> Made = [];
    public int Drops;
    public Token() { Made.Add(this); }
    public void Drop() { Drops++; }
}

class Prologue
{
    internal Prologue(Exit e) { Probe.FailAt(e, Exit.Prologue); }
}

static partial class Probe
{
    public static int Entered;
    static readonly Exception failure = new();
    public static void FailAt(Exit e, Exit point)
    {
        if (e == point) { throw failure; }
    }

    public static int Later(Exit e) { FailAt(e, Exit.Later); return 7; }

    static void Construct(bool b, bool derived, bool forward, Exit e)
    {
        var f = new Frame();
        try
        {
            if (forward)
            {
                var t = f.Hold(new Token());
                if (derived) { _ = b ? new Derived(f, t, e, true) : new Derived(f, t, e); }
                else { _ = b ? new Target(f, t, e, true) : new Target(f, t, e); }
            }
            else if (derived) { _ = b ? new Derived(f, e, true) : new Derived(f, e); }
            else { _ = b ? new Target(f, e, true) : new Target(f, e); }
        }
        finally { f.Release(); }
    }

    public static void Main()
    {
        int passed = 0;
        foreach (bool b in new[] { false, true })
        foreach (bool derived in new[] { false, true })
        foreach (bool forward in new[] { false, true })
        foreach (Exit e in Enum.GetValues<Exit>())
        {
            Token.Made.Clear();
            Entered = 0;
            bool threw = false;
            try { Construct(b, derived, forward, e); }
            catch (Exception ex) when (ReferenceEquals(ex, failure)) { threw = true; }
            int entries = e is Exit.Later or Exit.Prologue ? 0 : 1;
            if (threw != (e != Exit.Success) || Entered != entries ||
                Token.Made.Count != 1 || Token.Made[0].Drops != 1)
            {
                throw new Exception($"B={b} base={derived} forward={forward} exit={e}");
            }

            passed++;
        }

        Console.WriteLine($"{passed} chain paths passed");
    }
}
```

Output: `40 chain paths passed`.

## Appendix. Reproduce generic constructor dispatch

Save the following as `obj/inflight/generic-replay.py`. Use the compiler and foreign fixture built in the first appendix. For each pair of `Generic` or `Native` and `Throw`, `Result` or `Await`, run `python3 obj/inflight/generic-replay.py ROUTE EXIT`. Then run `dotnet run --no-build --project Source/Mist.CLI -- run obj/inflight/ChainROUTE --quiet`, appending `Result` or `Await` to the directory name for those variants. Section 1 reports all six commands’ outcomes.

```python
from pathlib import Path
import sys

route, exit_kind = sys.argv[1:]
folder = Path("obj/inflight") / ("Chain" + route + ("" if exit_kind == "Throw" else exit_kind))
folder.mkdir(parents=True, exist_ok=True)
later = {"Throw": 'Boundary.Invoke("bad")', "Result": "Program.Risky()!",
         "Await": "(await Boundary.FaultLater())"}[exit_kind]
source = '''using System;
using Standard;
using ClrCatchFixture;
namespace Probe;

public linear class Token
{
    public Token() { Console.WriteLine("make"); }
    public void Drop() { Console.WriteLine("drop"); }
}
public class Target
{
    public Target() : this(new Token(), LATER) {}
    public Target(owned Token t, int n) { Console.WriteLine("entered"); }
}
'''.replace("LATER", later)
if route == "Generic":
    member = "public static T Make<T>() where T : new() { return new T(); }"
    invocation = "Make<Target>()"
elif route == "Native":
    source += "public class Factory<T> where T : new() { public static T Value { get { return new T(); } } }\n"
    member = ""
    invocation = "Factory<Target>.Value"
else:
    raise ValueError(route)
source += f'''public class Program
{{
    {member}
    public static Result<int, string> Risky() {{ return "failed"; }}
    public static int Direct() {{ var v = new Target(); return 0; }}
    public static int ViaGeneric() {{ var v = {invocation}; return 0; }}
    public static void Main()
    {{
        Console.WriteLine("Direct");
        Console.WriteLine(Exception.Catch(Direct).Inspect() switch {{ (false, var e) => e.Message, _ => "ok" }});
        Console.WriteLine("ViaGeneric");
        Console.WriteLine(Exception.Catch(ViaGeneric).Inspect() switch {{ (false, var e) => e.Message, _ => "ok" }});
    }}
}}
'''
(folder / "Program.mist").write_text(source)
(folder / "mist.toml").write_text(
    'name = "Probe"\n[references]\n'
    'Foreign = { path = "../../../samples/ClrCatch/Foreign/bin/Debug/net10.0/Foreign.dll" }\n'
)
```

For the C# check, add the generic-entry listing from section 3 and the driver below to the constructor-chain model. Set `<StartupObject>GenericDriver</StartupObject>` in the console project. Run `dotnet run --project obj/inflight/GenericWitnessAttackA` for A. In a copy called `GenericWitnessAttackB`, add `<DefineConstants>PREPARE</DefineConstants>` and run that project for B. The legacy controls deliberately use the unprotected constructor. The native fallback checks cover an unmarked derived class and a value type. Each guarded path checks the identity and release count of the sole token, entry to the consuming body, and the escaping exception or its inner exception by reference.

```csharp
sealed class Legacy
{
    public Legacy() : this(new Token(), Probe.Later(Probe.Mode)) { }
    private Legacy(Token t, int n) { t.Drop(); }
}

sealed class Plain : Target
{
    public Plain() : base(new Frame(), Exit.Success) { }
}

static partial class Probe
{
    static void Check(Func<object> run, Exit e, bool wrapped, int drops, int entries)
    {
        Mode = e;
        Token.Made.Clear();
        Entered = 0;
        Exception? seen = null;
        try { _ = run(); }
        catch (Exception ex) { seen = ex; }
        bool correct = e == Exit.Success ? seen is null :
            wrapped ? seen is System.Reflection.TargetInvocationException && ReferenceEquals(seen.InnerException, failure) :
            ReferenceEquals(seen, failure);
        if (!correct || Entered != entries || Token.Made.Count != 1 || Token.Made[0].Drops != drops)
        {
            throw new Exception($"mode={e} wrapped={wrapped} entries={Entered} drops={Token.Made.Single().Drops}", seen);
        }
    }

    public static void GenericMain()
    {
        Check(() => ViaWitness<Legacy>(static () => new Legacy()), Exit.Later, false, 0, 0);
        Check(() => NativeProperty<Legacy>.Value, Exit.Later, true, 0, 0);
        foreach (Exit e in Enum.GetValues<Exit>())
        {
            int entries = e is Exit.Later or Exit.Prologue ? 0 : 1;
            Check(Witness, e, false, 1, entries);
            Check(() => NativeProperty<Target>.Value, e, true, 1, entries);
        }

        Check(() => NativeProperty<Plain>.Value, Exit.Success, false, 1, 1);
        if (NativeProperty<int>.Value != 0) { throw new Exception("struct default"); }
        Console.WriteLine("10 guarded paths, 2 leak controls and 2 native fallback controls passed");
    }
}

static class GenericDriver
{
    public static void Main() => Probe.GenericMain();
}
```

Each build printed `10 guarded paths, 2 leak controls and 2 native fallback controls passed`. On a later-operand throw each legacy path dropped zero tokens. Both guarded paths dropped the token once before the exception reached the driver.
