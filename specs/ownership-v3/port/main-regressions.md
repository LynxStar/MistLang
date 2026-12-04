# Main programs across the ownership v3 switch

The ownership v3 switch produced **0 regressions** and **0 undecided cases** in the programs measured. **49** of main’s accepted programs failed after using a construct that ownership v3 deliberately removes. The measurement compiled main’s source with two versions of the standard compiler.

- **OLD** `2dd3e3b3ac19af8cb431bfed5ed7a1feec5ff7c8` (`origin/main`, fetched for this run).
- **NEW** `526bd887dc2cdb944aad9bb99276aa453d992c3a` (`origin/ov3/port/switch-regressions` at measurement).
- **Host** macOS arm64, .NET SDK 10.0.113. Both solution builds exited 0 with zero warnings and errors.

## Coverage

| Corpus | Projects | Paired | Identical | Different | Removed on purpose | Regression | Undecided | Failed on both | Accepted only by NEW | Pending |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| AllFeaturesV2 references, run standalone | 108 | 108 | 93 | 11 | 11 | 0 | 0 | 4 | 0 | 0 |
| AllFeaturesV2 aggregate | 1 | 1 | 0 | 1 | 1 | 0 | 0 | 0 | 0 | 0 |
| Testing under `mist test` | 1 | 1 | 1 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| Other Tier 5 programs | 6 | 6 | 5 | 1 | 1 | 0 | 0 | 0 | 0 | 0 |
| Book snippet projects | 450 | 450 | 400 | 36 | 36 | 0 | 0 | 14 | 0 | 0 |
| **Total** | 566 | 566 | 499 | 49 | 49 | 0 | 0 | 18 | 0 | 0 |

`AllFeaturesV2/mist.toml` names all 108 standalone targets. Its aggregate is the one Tier 6 case and prints the committed main baseline byte for byte under OLD (2,788 lines, 80,226 bytes). A separate control ran the switch revision’s own aggregate under NEW and matched its baseline byte for byte (2,758 lines, 79,315 bytes). The control is outside the main corpus counts. The four standalone manifests with no entry point remain part of the aggregate as project references. `Testing` passed five tests on each compiler.

The 452 `.mist` files under `book/snippets/` make 450 individual projects and two nested support files. Both `basics/namespaces/using-declarations.support/Models/Player.mist` and `basics/namespaces/using-declarations.support/Models/Game/GameState.mist` compile in the `basics/namespaces/using-declarations.mist` project. The comparison includes every top-level snippet selection, including `.mist` files without C# twins. Declaration-only examples are compiled as libraries and have no runtime stdout. The `getting-started/top-level-statements/return-example.mist` executable intentionally exits 1 when invoked without arguments. Both compilers accepted it and the program printed `Error: no arguments provided` on each run.

### Other programs named by Tier 5 and Tier 6

| Main test | Program exercised |
| --- | --- |
| `Test/Mist.Tests/Integration/SamplesCompileAndMatchBaselineTest.cs` | The Tier 6 aggregate and the Tier 5 `Testing`, `EnumReadonlyRestriction` and `CSharpReferences/App` cases. `EnumReadonlyRestriction` is already a manifest reference. `CSharpReferences/App` compiles the sibling `Lib` via `Bridge` with the same version’s `MistCommand`. Both runs printed `bridge:widget-1`. |
| `Test/Mist.Tests/Integration/ClrTupleSignatureRuntimeTests.cs` | `TupleInterop` source string with main’s `Mist.Tests.InteropFixtures` C# project. |
| `Test/Mist.Tests/Integration/NativeDefaultInterfaceRuntimeTests.cs` | `DefaultInterop` source string with the same C# fixture project. |
| `Test/Mist.Tests/Integration/GeneratedProjectNullabilityTests.cs` | `Nullability` source string. Both emitted projects also built with MSBuild and produced zero nullable warnings. |
| `Test/Mist.Tests/Integration/CultureInvariantEmissionTests.cs` | `Invariant` source string. Compilation uses `de_DE.UTF-8`. OLD’s executable uses `tr_TR.UTF-8` and prints `tr-TR` on its first line. |
| `Test/Mist.CLI.Tests/RepeatedCliInvocationTests.cs` | `Repro` with four source files, three lex invocations and one standard build. |

## Changes on programs accepted by OLD

Requirement numbers refer to [Ownership v3 requirements](../requirements.md). The construct column cites lines from main. The raw files contain the full diagnostic locations. The switch revision keeps main’s book snippet sources byte for byte, so rewrite references in this table point to samples. Each row classifies the whole input once. If a program contains a banned construct, the refusal is accounted for by that construct even when it also produces secondary diagnostics.

| Program on main | OLD result | NEW result | Class | Construct and requirement or cause |
| --- | --- | --- | --- | --- |
| `samples/ReadonlyLocals` | `run` exit 0, 24 stdout lines | `run` exit 1, `MIST0554` | Removed on purpose | `Program.mist:82` `owned var h = new Holder(…)` declares an owning local of an ordinary class. **1.4** “IF the `owned` specifier is applied to a local, parameter, return or field whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error stating that only an owned type can be owned.” Switch rewrite `Program.mist:10` declares `Holder` as `owned`. |
| `samples/DropSemantics` | `run` exit 0, 58 stdout lines | `run` exit 1, `MIST0555` ×3, `MIST0556` ×3, `MIST0621` ×3 | Removed on purpose | `Program.mist:38,44,128,134,291` `LinearBox(T value)`, `ConsumeHandle(FileHandle h)`, `T Drop()` and the `FileHandle` returns omit tiers on linear types. **1.7** “IF a parameter of an Owned_Value type has no Tier, THEN THE Compiler SHALL report a compile error naming the valid Tiers.” **1.8** “A return of an Owned_Value type SHALL be `owned`, and THE Compiler SHALL report a compile error for any other Tier or for no Tier.” Switch rewrite `Program.mist:38,44,128,134,291` supplies `owned`. |
| `samples/SubstructuralFieldDiscipline` | `run` exit 0, 52 stdout lines | `run` exit 1, `MIST0237` ×4, `MIST0240` ×2, `MIST0536` ×2, `MIST0537` ×2, `MIST0555` ×3, `MIST0556`, `MIST0584`, `MIST0621` ×5 | Removed on purpose | `Program.mist:74,85,109,251,273` linear or affine classes store `RelevantToken`, changeable `PlainToken` or `Task<T>`, and `Resolve` awaits the owning field `Pending` directly. **4.3** “A linear or affine type can no longer hold: - an ordinary changeable class; - a `relevant` type; - a `Task<T>`.” **9.5** “Awaiting a task held in a field is a move out of that field, so criterion 1 applies to it.” Switch rewrite `Program.mist` deletes the inadmissible holders and its `LinearValueTaskHolder` takes from optional `Pending` before awaiting. |
| `samples/AsyncDropChaining` | `run` exit 0, 28 stdout lines | `run` exit 1, `MIST0556` | Removed on purpose | `Program.mist:61` `ResourceHandle Drop()` returns a linear handle without a tier. **1.8** “A return of an Owned_Value type SHALL be `owned`, and THE Compiler SHALL report a compile error for any other Tier or for no Tier.” Switch rewrite `Program.mist:61` returns `owned ResourceHandle`. |
| `samples/Ownership` | `run` exit 0, 100 stdout lines | `run` exit 1, `MIST0237` ×2, `MIST0554` ×31 | Removed on purpose | `Program.mist:47` and `StructCopyDemo.mist:8` `owned var w = new Widget(…)` and `public owned Widget Own` apply binding ownership to ordinary `Widget`. **1.4** “IF the `owned` specifier is applied to a local, parameter, return or field whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error stating that only an owned type can be owned.” Switch rewrite `Program.mist:5` keeps `Widget` ordinary, removes the owning `Widget` local, and deletes `StructCopyDemo.mist`. `ExchangeDemos.mist` uses `:=` and `=:` for the former partial-move demo. |
| `samples/NewtypeClones` | `run` exit 0, 52 stdout lines | `run` exit 1, `MIST0543` ×3, `MIST0554` ×6 | Removed on purpose | `Program.mist:97,103,280,317` `owned Tiger Clone()` returns the ordinary `Tiger` and reads local `copy` on return, as do the corresponding `Lynx` and `Node<T>` branches. **1.4** “IF the `owned` specifier is applied to a local, parameter, return or field whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error stating that only an owned type can be owned.” **6.2** “An Ordinary_Type's `Clone()` SHALL return a Fresh `T`.” Switch rewrite `Program.mist:97,263,308` uses ordinary return signatures with construction expressions for these returns. |
| `samples/OpenUnions` | `run` exit 0, 27 stdout lines | `run` exit 1, `MIST0554` | Removed on purpose | `Program.mist:197` `owned Held<K> Clone()` returns an ordinary class. **1.4** “IF the `owned` specifier is applied to a local, parameter, return or field whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error stating that only an owned type can be owned.” Switch rewrite `Program.mist:197` uses `Held<K> Clone()`. |
| `samples/Purity` | `run` exit 0, 23 stdout lines | `run` exit 1, `MIST0554` ×5 | Removed on purpose | `Program.mist:47,54,61,70,197` `owned var l = new List<int>()` and `Size(frozen List<int> xs)` tier an ordinary list. The other owning locals hold ordinary `Counter`, `List<int>` and `Dial` values. **3.1** “IF `owned`, `borrowed`, `borrowed ref` or `frozen` is applied to a local, parameter, return, field or `Func`-typed variable whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error.” Switch rewrite `Program.mist:42` uses a plain local in `Seeded` and the `Size` demo is deleted. |
| `samples/ResourceTransfer` | `run` exit 0, 125 stdout lines | `run` exit 1, `MIST0479`, `MIST0508`, `MIST0555` ×3, `MIST0556`, `MIST0621` ×4 | Removed on purpose | `Program.mist:66,75,240` `Keeper(Token kept)`, `Use(Token t)` and `Token Pass(Token t, …)` leave linear types untiered. **1.7** “IF a parameter of an Owned_Value type has no Tier, THEN THE Compiler SHALL report a compile error naming the valid Tiers.” **1.8** “A return of an Owned_Value type SHALL be `owned`, and THE Compiler SHALL report a compile error for any other Tier or for no Tier.” Switch rewrite `Program.mist:66,75,237` adds `owned`, and the rewrite removes the replacement inside the installed scope. |
| `samples/ResultFoundation` | `run` exit 0, 67 stdout lines | `run` exit 1, `MIST0536` ×8, `MIST0554` ×4, `MIST0591` ×4, `MIST0621` | Removed on purpose | `Resources.mist:32,45,52,64,69,117,118` `Result<Token, string>` and `Result<int, Token>` instantiate the unconstrained carrier with a linear `Token`. **5.2** “IF an Owned_Value type is supplied for a type parameter with none of those constraints, THEN THE Compiler SHALL report a compile error at the instantiation, except as criteria 3 and 4 state.” Switch rewrite `Resources.mist:22` returns `owned Token \| string` under Requirement 14.3. |
| `samples/AutomaticClone` | `run` exit 0, 21 stdout lines | `run` exit 1, `MIST0237` ×6, `MIST0506`, `MIST0554` ×13 | Removed on purpose | `Program.mist:51,73,213` `owned Style Rule`, `owned T Item` and `owned Point mine` apply `owned` to ordinary types, including the unconstrained `T`. **1.4** “IF the `owned` specifier is applied to a local, parameter, return or field whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error stating that only an owned type can be owned.” Switch rewrite `Program.mist:7,19,49,61,71` makes the participating types owned and constrains the generic holders. |
| `samples/AllFeaturesV2` | `run` exit 0, 2788 stdout lines | `run` exit 1, `MIST0237` ×12, `MIST0240` ×2, `MIST0479`, `MIST0506`, `MIST0508`, `MIST0536` ×10, `MIST0537` ×2, `MIST0543` ×3, `MIST0554` ×61, `MIST0555` ×9, `MIST0556` ×6, `MIST0584`, `MIST0591` ×4, `MIST0621` ×13 | Removed on purpose | `ResultFoundation/Resources.mist:32` (referenced project) `Result<Token, string>` has a linear payload in an unconstrained type parameter. The aggregate also compiles every removed standalone construct listed above. **5.2** “IF an Owned_Value type is supplied for a type parameter with none of those constraints, THEN THE Compiler SHALL report a compile error at the instantiation, except as criteria 3 and 4 state.” Switch rewrite `ResultFoundation/Resources.mist:22` replaces the carrier with `owned Token \| string`. |
| `book/snippets/advanced/drop-semantics/drop-elision.mist` | `run` exit 0, 4 stdout lines | `run` exit 1, `MIST0555` ×2, `MIST0556`, `MIST0621` ×2 | Removed on purpose | Line 27 and 33 `Send(Connection conn)` and `Connection Upgrade(Connection conn)` omit tiers for linear `Connection`. **1.7** “IF a parameter of an Owned_Value type has no Tier, THEN THE Compiler SHALL report a compile error naming the valid Tiers.” **1.8** “A return of an Owned_Value type SHALL be `owned`, and THE Compiler SHALL report a compile error for any other Tier or for no Tier.” |
| `book/snippets/advanced/drop-semantics/path-sensitive-drop.mist` | `run` exit 0, 8 stdout lines | `run` exit 1, `MIST0556` | Removed on purpose | Line 37 `Lease KeepOrReplace(bool keep)` returns linear `Lease` without a tier. **1.8** “A return of an Owned_Value type SHALL be `owned`, and THE Compiler SHALL report a compile error for any other Tier or for no Tier.” |
| `book/snippets/advanced/nested-scoping/ownership-scopes.mist` | `run` exit 0, 2 stdout lines | `run` exit 1, `MIST0554` ×2 | Removed on purpose | Line 13 and 20 `ReadOnly(frozen Resource r)` and `owned Resource res` apply tiers to ordinary `Resource`. **3.1** “IF `owned`, `borrowed`, `borrowed ref` or `frozen` is applied to a local, parameter, return, field or `Func`-typed variable whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error.” |
| `book/snippets/advanced/ownership/auto-derived-clone.mist` | `build` exit 0, 0 stdout lines | `build` exit 1, `MIST0237`, `MIST0554` | Removed on purpose | Line 45 `owned Style mine = shared` tries to own an ordinary `Style`. **1.4** “IF the `owned` specifier is applied to a local, parameter, return or field whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error stating that only an owned type can be owned.” |
| `book/snippets/advanced/ownership/borrowed.mist` | `build` exit 0, 0 stdout lines | `build` exit 1, `MIST0554` ×3 | Removed on purpose | Line 6 and 15 `MutatePair(borrowed Pair p)` and `owned Pair p` apply tiers to ordinary `Pair`. **3.1** “IF `owned`, `borrowed`, `borrowed ref` or `frozen` is applied to a local, parameter, return, field or `Func`-typed variable whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error.” |
| `book/snippets/advanced/ownership/cooperation-contract.mist` | `build` exit 0, 0 stdout lines | `build` exit 1, `MIST0237`, `MIST0554` ×2 | Removed on purpose | Line 27 `Envelope(owned Payload body)` takes an ordinary `Payload` as owned. **1.4** “IF the `owned` specifier is applied to a local, parameter, return or field whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error stating that only an owned type can be owned.” |
| `book/snippets/advanced/ownership/derived-subclass-clone.mist` | `build` exit 0, 0 stdout lines | `build` exit 1, `MIST0554` | Removed on purpose | Line 31 `owned Animal kept = pet` tries to own an ordinary `Animal`. **1.4** “IF the `owned` specifier is applied to a local, parameter, return or field whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error stating that only an owned type can be owned.” |
| `book/snippets/advanced/ownership/field-provenance.mist` | `build` exit 0, 0 stdout lines | `build` exit 1, `MIST0554` | Removed on purpose | Line 43 `owned Slot s = new Slot(new Node(1))` owns an ordinary `Slot`. **1.4** “IF the `owned` specifier is applied to a local, parameter, return or field whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error stating that only an owned type can be owned.” |
| `book/snippets/advanced/ownership/field-restoration.mist` | `build` exit 0, 0 stdout lines | `build` exit 1, `MIST0554` | Removed on purpose | Line 21 `owned var p = new Pair("alpha", "beta")` owns an ordinary `Pair`. **1.4** “IF the `owned` specifier is applied to a local, parameter, return or field whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error stating that only an owned type can be owned.” |
| `book/snippets/advanced/ownership/frozen.mist` | `build` exit 0, 0 stdout lines | `build` exit 1, `MIST0554` ×3 | Removed on purpose | Line 6 and 15 `FreezeAndRead(frozen Pair p)` and `owned Pair p` tier ordinary `Pair`. **3.1** “IF `owned`, `borrowed`, `borrowed ref` or `frozen` is applied to a local, parameter, return, field or `Func`-typed variable whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error.” |
| `book/snippets/advanced/ownership/iclonable.mist` | `build` exit 0, 0 stdout lines | `build` exit 1, `MIST0554` ×2 | Removed on purpose | Line 16 and 36 `owned Tag Clone()` and `owned Tag fresh = shared` tier ordinary `Tag`. **1.4** “IF the `owned` specifier is applied to a local, parameter, return or field whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error stating that only an owned type can be owned.” |
| `book/snippets/advanced/ownership/jagged-ownership.mist` | `build` exit 0, 0 stdout lines | `build` exit 1, `MIST0554` | Removed on purpose | Line 32 `owned var conn = new Connection(…)` owns an ordinary `Connection`. **1.4** “IF the `owned` specifier is applied to a local, parameter, return or field whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error stating that only an owned type can be owned.” |
| `book/snippets/advanced/ownership/move-semantics.mist` | `build` exit 0, 0 stdout lines | `build` exit 1, `MIST0554` ×3 | Removed on purpose | Line 22 and 30 `Consume(owned Handle h)` and `owned Handle h1` tier ordinary `Handle`. **1.4** “IF the `owned` specifier is applied to a local, parameter, return or field whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error stating that only an owned type can be owned.” |
| `book/snippets/advanced/ownership/non-owned-readonly.mist` | `build` exit 0, 0 stdout lines | `build` exit 1, `MIST0554` | Removed on purpose | Line 32 `owned Counter c = new Counter(10)` owns an ordinary `Counter`. **1.4** “IF the `owned` specifier is applied to a local, parameter, return or field whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error stating that only an owned type can be owned.” |
| `book/snippets/advanced/ownership/owned-binding.mist` | `build` exit 0, 0 stdout lines | `build` exit 1, `MIST0554` | Removed on purpose | Line 27 `owned Point p = new Point(3, 7)` owns an ordinary `Point`. **1.4** “IF the `owned` specifier is applied to a local, parameter, return or field whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error stating that only an owned type can be owned.” |
| `book/snippets/advanced/ownership/owned-field-declaration.mist` | `build` exit 0, 0 stdout lines | `build` exit 1, `MIST0554` | Removed on purpose | Line 29 `owned var doc = new Document("Hello", 1)` owns an ordinary `Document`. **1.4** “IF the `owned` specifier is applied to a local, parameter, return or field whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error stating that only an owned type can be owned.” |
| `book/snippets/advanced/ownership/owned.mist` | `build` exit 0, 0 stdout lines | `build` exit 1, `MIST0554` | Removed on purpose | Line 16 `owned Pair p = new Pair(3, 7)` owns an ordinary `Pair`. **1.4** “IF the `owned` specifier is applied to a local, parameter, return or field whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error stating that only an owned type can be owned.” |
| `book/snippets/advanced/ownership/partial-move.mist` | `build` exit 0, 0 stdout lines | `build` exit 1, `MIST0554` | Removed on purpose | Line 21 `owned var p = new Pair("alpha", "beta")` owns an ordinary `Pair` before the field extraction. **1.4** “IF the `owned` specifier is applied to a local, parameter, return or field whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error stating that only an owned type can be owned.” |
| `book/snippets/advanced/ownership/readonly-ref.mist` | `build` exit 0, 0 stdout lines | `build` exit 1, `MIST0554` ×2 | Removed on purpose | Line 15 `owned Pair p` owns the ordinary value before passing it to the readonly-ref call. **1.4** “IF the `owned` specifier is applied to a local, parameter, return or field whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error stating that only an owned type can be owned.” |
| `book/snippets/advanced/ownership/this-tier-inference.mist` | `build` exit 0, 0 stdout lines | `build` exit 1, `MIST0554` | Removed on purpose | Line 33 `owned var acct = new Account("Alice", 100)` owns an ordinary `Account`. **1.4** “IF the `owned` specifier is applied to a local, parameter, return or field whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error stating that only an owned type can be owned.” |
| `book/snippets/advanced/ownership/value-types.mist` | `build` exit 0, 0 stdout lines | `build` exit 1, `MIST0554` ×3 | Removed on purpose | Line 18, 23 and 28 `frozen Vec2 v`, `borrowed Vec2 v` and `owned Vec2 v` tier ordinary struct `Vec2`. **3.1** “IF `owned`, `borrowed`, `borrowed ref` or `frozen` is applied to a local, parameter, return, field or `Func`-typed variable whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error.” |
| `book/snippets/advanced/ownership/with-annotation.mist` | `build` exit 0, 0 stdout lines | `build` exit 1, `MIST0554` | Removed on purpose | Line 40 `owned var res = new Resource(42, 1)` owns an ordinary `Resource`. **1.4** “IF the `owned` specifier is applied to a local, parameter, return or field whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error stating that only an owned type can be owned.” |
| `book/snippets/advanced/purity/accessor-promises.mist` | `run` exit 0, 1 stdout line | `run` exit 1, `MIST0554` | Removed on purpose | Line 14 `owned var dial = new Dial()` owns an ordinary `Dial` in a pure body. **1.4** “IF the `owned` specifier is applied to a local, parameter, return or field whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error stating that only an owned type can be owned.” |
| `book/snippets/advanced/purity/owned-and-frozen.mist` | `run` exit 0, 4 stdout lines | `run` exit 1, `MIST0554` ×3 | Removed on purpose | Line 15, 22 and 37 `owned var items`, `Size(frozen List<int> xs)` and `owned var xs` tier ordinary lists. **3.1** “IF `owned`, `borrowed`, `borrowed ref` or `frozen` is applied to a local, parameter, return, field or `Func`-typed variable whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error.” |
| `book/snippets/advanced/purity/promises-on-types.mist` | `run` exit 0, 2 stdout lines | `run` exit 1, `MIST0554` | Removed on purpose | Line 44 `owned var tally = new Tally(10)` owns an ordinary `Tally`. **1.4** “IF the `owned` specifier is applied to a local, parameter, return or field whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error stating that only an owned type can be owned.” |
| `book/snippets/advanced/readonly-contexts/frozen-parameter.mist` | `run` exit 0, 2 stdout lines | `run` exit 1, `MIST0554` ×2 | Removed on purpose | Line 21 and 30 `FreezeAndRead(frozen Pair p)` and `owned Pair p` tier ordinary `Pair`. **3.1** “IF `owned`, `borrowed`, `borrowed ref` or `frozen` is applied to a local, parameter, return, field or `Func`-typed variable whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error.” |
| `book/snippets/advanced/readonly-contexts/lent-frozen.mist` | `run` exit 0, 2 stdout lines | `run` exit 1, `MIST0554` ×2 | Removed on purpose | Line 21 and 29 `WithFrozenRef(frozen Sensor s)` and `owned Sensor s` tier ordinary `Sensor`. **3.1** “IF `owned`, `borrowed`, `borrowed ref` or `frozen` is applied to a local, parameter, return, field or `Func`-typed variable whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error.” |
| `book/snippets/advanced/ref-parameters/borrowed.mist` | `run` exit 0, 2 stdout lines | `run` exit 1, `MIST0554` ×2 | Removed on purpose | Line 27 and 36 `MutateBorrowed(borrowed Pair p)` and `owned Pair p` tier ordinary `Pair`. **3.1** “IF `owned`, `borrowed`, `borrowed ref` or `frozen` is applied to a local, parameter, return, field or `Func`-typed variable whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error.” |
| `book/snippets/advanced/ref-parameters/readonly-ref.mist` | `run` exit 0, 2 stdout lines | `run` exit 1, `MIST0554` | Removed on purpose | Line 29 `owned Sensor s = new Sensor(42)` owns an ordinary `Sensor`. Requirement 3.2 still permits the `readonly ref` parameter as an ordinary alias. **1.4** “IF the `owned` specifier is applied to a local, parameter, return or field whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error stating that only an owned type can be owned.” |
| `book/snippets/advanced/substructural-field-discipline/compatibility-matrix.mist` | `run` exit 0, 5 stdout lines | `run` exit 1, `MIST0237` ×2, `MIST0240` | Removed on purpose | Line 48 and 49 linear `LinearHolder` holds relevant `Subscription Rel` and ordinary changeable `PlainData Plain`. **4.3** “A linear or affine type can no longer hold: - an ordinary changeable class; - a `relevant` type; - a `Task<T>`.” |
| `book/snippets/advanced/substructural-field-discipline/constraint-satisfaction.mist` | `run` exit 0, 6 stdout lines | `run` exit 1, `MIST0536`, `MIST0555`, `MIST0621` ×2 | Removed on purpose | Line 17 and 46 `AffineHolder(T value)` has no tier on its affine-constrained parameter and `RelevantHolder<Connection>` closes a relevant-only constraint with linear `Connection`. **1.7** “IF a parameter of an Owned_Value type has no Tier, THEN THE Compiler SHALL report a compile error naming the valid Tiers.” **5.2** “IF an Owned_Value type is supplied for a type parameter with none of those constraints, THEN THE Compiler SHALL report a compile error at the instantiation, except as criteria 3 and 4 state.” |
| `book/snippets/advanced/substructural-field-discipline/drop-guarantee-reasoning.mist` | `run` exit 0, 4 stdout lines | `run` exit 1, `MIST0237` | Removed on purpose | Line 29 affine `AffineContainer` holds ordinary changeable `PlainData Data`. **4.3** “A linear or affine type can no longer hold: - an ordinary changeable class; - a `relevant` type; - a `Task<T>`.” |
| `book/snippets/advanced/substructural-field-discipline/generic-constraints.mist` | `run` exit 0, 3 stdout lines | `run` exit 1, `MIST0555`, `MIST0556`, `MIST0621` | Removed on purpose | Line 20 and 25 `LinearBox(T value)` and `T Drop()` omit tiers where `T : linear`. **1.7** “IF a parameter of an Owned_Value type has no Tier, THEN THE Compiler SHALL report a compile error naming the valid Tiers.” **1.8** “A return of an Owned_Value type SHALL be `owned`, and THE Compiler SHALL report a compile error for any other Tier or for no Tier.” |
| `book/snippets/introduction/ticket-desk.mist` | `run` exit 0, 4 stdout lines | `run` exit 1, `MIST0237` | Removed on purpose | Line 13 linear `TicketDesk` stores a changeable ordinary `List<Seat>` in `bookings`. **4.3** “A linear or affine type can no longer hold: - an ordinary changeable class; - a `relevant` type; - a `Task<T>`.” |
| `book/snippets/type-system/newtypes/clonable-classes.mist` | `run` exit 0, 4 stdout lines | `run` exit 1, `MIST0554` ×2 | Removed on purpose | Line 13 and 35 `owned Tiger Clone()` and `owned Jaguar kept = (Jaguar)tiger` tier an ordinary class and its newtype. **1.4** “IF the `owned` specifier is applied to a local, parameter, return or field whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error stating that only an owned type can be owned.” |
| `book/snippets/type-system/newtypes/self-typed-field.mist` | `run` exit 0, 1 stdout line | `run` exit 1, `MIST0554` | Removed on purpose | Line 14 `owned Node Clone()` returns ordinary class `Node` as owned. **1.4** “IF the `owned` specifier is applied to a local, parameter, return or field whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error stating that only an owned type can be owned.” |
| `Test/Mist.Tests/Integration/CultureInvariantEmissionTests.cs` | `build` exit 0, runtime exit 0, 21 stdout lines | `build` exit 1, `MIST0554` | Removed on purpose | `Program.mist:29` in the extracted test source `owned var words = new List<string>()` applies `owned` to an ordinary list. **1.4** “IF the `owned` specifier is applied to a local, parameter, return or field whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile error stating that only an owned type can be owned.” |

## Regression reductions

None in the measured corpus.

## Undecided cases

None in the measured corpus.

## Programs already failing on main

| Program on main | OLD result | Reason |
| --- | --- | --- |
| `samples/TypeAliases` | `run` exit 1, `MIST0108` at `samples/TypeAliases/mist.toml` | `MIST0108` Project 'TypeAliases' produces an executable but declares no entry point. Add a 'static void Main()' method, or set output type to library. |
| `samples/TypeUnions` | `run` exit 1, `MIST0108` at `samples/TypeUnions/mist.toml` | `MIST0108` Project 'TypeUnions' produces an executable but declares no entry point. Add a 'static void Main()' method, or set output type to library. |
| `samples/Tuples` | `run` exit 1, `MIST0108` at `samples/Tuples/mist.toml` | `MIST0108` Project 'Tuples' produces an executable but declares no entry point. Add a 'static void Main()' method, or set output type to library. |
| `samples/ClrRefReadonly` | `run` exit 1, `MIST0108` at `samples/ClrRefReadonly/mist.toml` | `MIST0108` Project 'ClrRefReadonly' produces an executable but declares no entry point. Add a 'static void Main()' method, or set output type to library. |
| `book/snippets/advanced/ownership/re-lend.mist` | `run` exit 1, `MIST0298` at `book/snippets/advanced/ownership/re-lend.mist:3` (+2 diagnostics) | `MIST0298` The type 'Pair' could not be found. `MIST0296` The name 'ReadPair' could not be found in this scope. |
| `book/snippets/advanced/ownership/use-after-move.mist` | `run` exit 1, `MIST0298` at `book/snippets/advanced/ownership/use-after-move.mist:3` (+2 diagnostics) | `MIST0298` The type 'UniqueHandle' could not be found. `MIST0298` The type 'UniqueHandle' could not be found. |
| `book/snippets/advanced/structured-context/compile-time-verification.mist` | `run` exit 1, `MIST0298` at `book/snippets/advanced/structured-context/compile-time-verification.mist:5` | `MIST0298` The type 'Config' could not be found. |
| `book/snippets/advanced/structured-context/type-keyed.mist` | `run` exit 1, `MIST0298` at `book/snippets/advanced/structured-context/type-keyed.mist:4` (+3 diagnostics) | `MIST0298` The type 'Config' could not be found. `MIST0298` The type 'Locale' could not be found. |
| `book/snippets/advanced/unknown-type/chained-checks.mist` | `run` exit 1, `MIST0296` at `book/snippets/advanced/unknown-type/chained-checks.mist:3` (+2 diagnostics) | `MIST0296` The name 'value' could not be found in this scope. `MIST0296` The name 'value' could not be found in this scope. |
| `book/snippets/basics/namespaces/global-usings.mist` | `run` exit 1, `MIST0294` at `book/snippets/basics/namespaces/global-usings.mist/mist.toml` (+3 diagnostics) | `MIST0298` The type 'User' could not be found. `MIST0298` The type 'UserService' could not be found. |
| `book/snippets/basics/namespaces/same-namespace.mist` | `run` exit 1, `MIST0298` at `book/snippets/basics/namespaces/same-namespace.mist:4` (+1 diagnostics) | `MIST0298` The type 'AppConfig' could not be found. `MIST0390` The call to method 'WriteLine' matches no overload. No conversion is known from the given arguments to any of: (string), (unknown). |
| `book/snippets/basics/variables/scoping.mist` | `run` exit 1, `MIST0296` at `book/snippets/basics/variables/scoping.mist:3` | `MIST0296` The name 'condition' could not be found in this scope. |
| `book/snippets/getting-started/hello-world-class.mist` | `run` exit 1, `MIST0123` at `book/snippets/getting-started/hello-world-class.mist:5` | `MIST0123` Unexpected end of file at line 5. No grammar rule accepts it here, so the parser stopped before the end of the file. |
| `book/snippets/getting-started/hello-world-main.mist` | `run` exit 1, `MIST0123` at `book/snippets/getting-started/hello-world-main.mist:5` | `MIST0123` Unexpected end of file at line 5. No grammar rule accepts it here, so the parser stopped before the end of the file. |
| `book/snippets/getting-started/project-structure-using.mist` | `build` exit 1, `MIST0293` at `book/snippets/getting-started/project-structure-using.mist:3` | `MIST0293` The namespace 'Namespaces.Models' could not be found. |
| `book/snippets/type-system/cast-operators/cast-error.mist` | `run` exit 1, `MIST0298` at `book/snippets/type-system/cast-operators/cast-error.mist:3` (+1 diagnostics) | `MIST0298` The type 'Measurement' could not be found. `MIST0296` The name 'w' could not be found in this scope. |
| `book/snippets/type-system/cast-operators/cast-ok.mist` | `run` exit 1, `MIST0298` at `book/snippets/type-system/cast-operators/cast-ok.mist:3` (+1 diagnostics) | `MIST0298` The type 'Weight' could not be found. `MIST0298` The type 'Kelvin' could not be found. |
| `book/snippets/type-system/dependent-types/pattern-matching.mist` | `run` exit 1, `MIST0298` at `book/snippets/type-system/dependent-types/pattern-matching.mist:3` (+1 diagnostics) | `MIST0298` The type 'FixedBuffer<>' could not be found. `MIST0298` The type 'FixedBuffer<>' could not be found. |

### Refused by OLD and accepted by NEW

None in the measured corpus.

### Book projects compiled without an entry point

117 book projects were compiled as libraries on at least one side because the snippet has no entry point. Paths below are relative to `book/snippets/`.

```text
advanced/ownership/auto-derived-clone.mist
advanced/ownership/borrowed.mist
advanced/ownership/cooperation-contract.mist
advanced/ownership/derived-subclass-clone.mist
advanced/ownership/field-provenance.mist
advanced/ownership/field-restoration.mist
advanced/ownership/field-type-restriction.mist
advanced/ownership/frozen.mist
advanced/ownership/iclonable.mist
advanced/ownership/jagged-ownership.mist
advanced/ownership/move-semantics.mist
advanced/ownership/non-owned-readonly.mist
advanced/ownership/owned-binding.mist
advanced/ownership/owned-field-declaration.mist
advanced/ownership/owned-type-full-access.mist
advanced/ownership/owned-type.mist
advanced/ownership/owned.mist
advanced/ownership/ownership-inference.mist
advanced/ownership/partial-move.mist
advanced/ownership/readonly-ref.mist
advanced/ownership/this-tier-inference.mist
advanced/ownership/unrestricted.mist
advanced/ownership/value-types.mist
advanced/ownership/with-annotation.mist
advanced/readonly-contexts/readonly-block.mist
advanced/readonly-contexts/readonly-constructor.mist
advanced/structured-concurrency/async-modifier.mist
basics/namespaces/block-namespace.mist
basics/namespaces/deep-nested.mist
basics/namespaces/file-scoped.mist
basics/namespaces/inference.mist
basics/namespaces/multiple-blocks.mist
basics/namespaces/nested-dirs.mist
getting-started/hello-world-namespace.mist
getting-started/hello-world-using.mist
getting-started/project-structure-using.mist
object-model/abstract-types/child-implementation.mist
object-model/abstract-types/declaration.mist
object-model/abstract-types/default-method.mist
object-model/abstract-types/default-override.mist
object-model/abstract-types/extending.mist
object-model/abstract-types/implementation.mist
object-model/classes/constructor-chaining.mist
object-model/classes/constructors.mist
object-model/classes/fields.mist
object-model/classes/this-keyword.mist
object-model/enums/class-underlying.mist
object-model/enums/mixed-values.mist
object-model/enums/name-only.mist
object-model/enums/struct-underlying.mist
object-model/enums/typed.mist
object-model/enums/union-underlying.mist
object-model/extension-methods/declaring.mist
object-model/extension-methods/with-params.mist
object-model/inheritance/base-constructor.mist
object-model/inheritance/extending.mist
object-model/inheritance/method-overriding.mist
object-model/method-overloading/by-count.mist
object-model/method-overloading/by-type.mist
object-model/method-overloading/constructor-overloading.mist
object-model/method-overloading/instance-type-overloads.mist
object-model/properties/accessor-modifiers.mist
object-model/properties/auto-implemented.mist
object-model/properties/block-bodied.mist
object-model/properties/expression-bodied.mist
object-model/properties/init-accessor.mist
object-model/properties/initializers.mist
object-model/structs/declaration.mist
object-model/structs/inheritance.mist
object-model/structs/readonly-struct.mist
object-model/structs/ref-struct.mist
type-system/accessibility/defaults.mist
type-system/accessibility/four-levels.mist
type-system/accessibility/internal-access.mist
type-system/accessibility/nested-types.mist
type-system/accessibility/protected-access.mist
type-system/accessibility/protected-in-sealed.mist
type-system/accessibility/sealed-class.mist
type-system/accessibility/sealed-struct.mist
type-system/associated-types/declaration-syntax.mist
type-system/associated-types/generic-context.mist
type-system/associated-types/generic-slot.mist
type-system/associated-types/multiple-constraints.mist
type-system/associated-types/unconstrained-slot.mist
type-system/cast-operators/compile-time-resolution.mist
type-system/cast-operators/explicit-operator.mist
type-system/cast-operators/implicit-operator.mist
type-system/dependent-types/abstracts.mist
type-system/dependent-types/allowed-types.mist
type-system/dependent-types/classes.mist
type-system/dependent-types/methods.mist
type-system/dependent-types/refinement-constraints.mist
type-system/dependent-types/structs.mist
type-system/dependent-types/syntax.mist
type-system/dependent-types/type-identity.mist
type-system/dependent-types/using-values.mist
type-system/generic-constraints/abstract-constraint.mist
type-system/generic-constraints/abstract-struct-constraints.mist
type-system/generic-constraints/base-class-constraint.mist
type-system/generic-constraints/class-constraint.mist
type-system/generic-constraints/method-constraints.mist
type-system/generic-constraints/multiple-constraints.mist
type-system/generic-constraints/multiple-constructors.mist
type-system/generic-constraints/multiple-where.mist
type-system/generic-constraints/new-parameterized.mist
type-system/generic-constraints/struct-constraint.mist
type-system/generics/abstracts.mist
type-system/generics/classes.mist
type-system/generics/implementing.mist
type-system/generics/inference.mist
type-system/generics/methods.mist
type-system/generics/multi-param-demo.mist
type-system/generics/multiple-params.mist
type-system/generics/structs.mist
type-system/newtypes/declaration.mist
type-system/variadics/declaration-kinds.mist
type-system/variadics/declaration-syntax.mist
```

## Commands and raw output

The scratch directory is `TestResults/ownership-v3-main/` in the Implement worktree. It holds the two build logs, `main-programs/` from `git archive`, the detached `main-compiler/` worktree, `book-output-kinds.json`, the measurement and comparison scripts, the case inventory `inventory.tsv`, and `raw/{old,new}/<program>/`. `switch-control/` holds the separately run switch baseline control. Each raw case contains the exact command and exit status in `result.json`, separate `stdout` and `stderr`, and `diagnostics.json` when the compiler completed a diagnostic envelope. The JSON files retain Mist and Roslyn diagnostics with their original locations. Fixture extraction and the corrected setup trials are under `test-cases/` and `setup-attempts/`. The first fixture attempts lacked the sample’s relative C# dependency or used a mismatched reference key. The counted reruns use the main fixture and its declared assembly name.

```sh
scratch=TestResults/ownership-v3-main
git fetch origin refs/heads/main:refs/remotes/origin/main \
  refs/heads/ov3/port/switch-regressions:refs/remotes/origin/ov3/port/switch-regressions
git merge-base --is-ancestor 526bd887d HEAD
git worktree add --detach "$scratch/main-compiler" 2dd3e3b3a
git archive 2dd3e3b3a samples book | tar -xf - -C "$scratch/main-programs"
git archive 2dd3e3b3a Test/Mist.Tests.InteropFixtures | tar -xf - -C "$scratch/main-programs"
git submodule update --init -- Source/Storm.SourceGenerator
git -C "$scratch/main-compiler" submodule update --init -- Source/Storm.SourceGenerator
/usr/sbin/taskpolicy -a dotnet build Mist.slnx > "$scratch/build-new.log" 2>&1
(cd "$scratch/main-compiler" && /usr/sbin/taskpolicy -a dotnet build Mist.slnx) > "$scratch/build-old.log" 2>&1
python3 "$scratch/measure.py" sample book test
python3 "$scratch/prepare-tests.py"
MEASURE_JOBS=1 python3 "$scratch/measure.py" test
(cd "$scratch" && /usr/sbin/taskpolicy -a dotnet build book-kinds/Kinds.csproj)
(cd "$scratch" && /usr/sbin/taskpolicy -a dotnet book-kinds/bin/Debug/net10.0/Kinds.dll \
  book-kinds/inputs.json book-output-kinds.json)
python3 "$scratch/compare.py" > "$scratch/comparison.txt"
python3 "$scratch/render.py" > "$scratch/draft.md"
python3 "$scratch/verify-measurement.py" > "$scratch/verification.txt"
cmp "$scratch/raw/old/samples/AllFeaturesV2/stdout" "$scratch/main-programs/samples/__baselines__/AllFeaturesV2.out"
cmp "$scratch/switch-control/stdout" "$scratch/switch-programs/samples/__baselines__/AllFeaturesV2.out"
```

The measurement harness ran the built `Source/Mist.CLI/bin/Debug/net10.0/osx-arm64/mist` apphost from each compiler directly. The core invocation was the following, with `run`, `build` or `test` selected by the input. The bridge case built in place in its scratch copy. The nullability fixture also ran `dotnet build <generated>/Nullability.csproj -nologo -nodeReuse:false -p:UseSharedCompilation=false` through `taskpolicy -a`.

```sh
/usr/sbin/taskpolicy -a "$mist" "$command" "$project" --quiet \
  --diagnostic-file "$log/diagnostics.json" --output "$log/generated" --bin "$log/bin"
```

For the book, the CLI supplied full diagnostics and executable stdout. Each scratch project contains the main snippet, its transitive `// with:` companions, any nested `.support/` files in their original relative layout, and the main revision’s TOML sidecar where present. An auxiliary syntax pass called main’s own `SnippetOutputKind.Infer` on the prepared file sets. The harness applied the book tool’s `MIST0108` library fallback when needed and retained the executable attempt. Each invocation had a 60-second deadline, or 120 seconds for samples. The paired corpus produced 1,132 diagnostic envelopes and no timeouts. The Python runner started each command in its own process group and killed the group on timeout. The main queue used four workers. An additional worker handled the final 75 book projects from the opposite end after the bridge probes finished. There were at most five simultaneous compilations.

The comparison uses the process exit, Mist diagnostics, visible Roslyn diagnostics, and stdout. It removes scratch path prefixes and the measured timing fields in `mist test`, and compares Roslyn findings by code, severity, file and message after omitting generated line renumbering and hidden advisories. Raw files preserve the omitted fields. The generated project’s MSBuild probe compares its exit and C# warnings or errors. The scope is the enumerated main corpus on this host. The observable checks cover executable behavior and successful compilation for library snippets. The emitted C# remains available in the scratch logs.
