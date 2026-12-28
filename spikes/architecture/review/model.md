# Model, backend and parser review

**One losing overload can still make a program fail.** That failure predates the overnight work. Of 19 programs run on both compilers, three rejected programs changed diagnostics outside the corrections named in the notes. All 19 pairs agreed on exit status and stdout.

I compared `b077693296dbe6b630bd7bd646b11ba6d37d68d8` with main at `b4058233564a76af9713337e6724aa5809be129d`, including the 16 notes named in MIST-4710. All line references below are on that main revision. Paths start at `Source/Mist/` unless they start with `Source/`, `Test/` or `specs/`. For brevity, `B/` means `ProgramModel/Construction/Binding/` and `CS/` means `Backends/CSharpTranspiler/`.

## A back door

### A discarded type argument reaches accessibility analysis

**Run and reading, present on both revisions.** In [ValueSlot](programs/model/ValueSlot/Program.mist), `Pick<Box.N>(1)` can use the integer field on the value named `Box`. Adding `Pick<T>(string)`, which cannot take the integer argument, makes the compiler reject the private nested **type** `Box.N` with MIST0160. Removing that overload ([ValueOnly](programs/model/ValueOnly/Program.mist)) or making only the nested type public ([PublicType](programs/model/PublicType/Program.mist)) prints `value`.

`B/Expressions/StatedMethodArguments.cs:194–204` resolves each slot pattern against the live model while withholding diagnostics. `ProgramModel/Construction/Resolution/ScopeResolver.NestedTypes.cs:191` records the type use immediately, so discarding reports in `ProgramModel/Model/Expressions/MethodGroupExpression.cs:140–180` still leaves a naming for `ProgramAnalysis/ProgramAnalysisRunner.cs:132` and `ProgramAnalysis/Rules/AccessibilityAnalyzer.cs:112–118`.

**Smallest fix.** Keep a binding attempt per distinct slot pattern, including the shared fallback when it competes. Apply the selected pattern's records once. Preserve the existing choice of diagnostic when none wins. The three programs distinguish the losing type reading from ordinary private access.

### The conversion contract depends on a later write

**Reading.** `ProgramModel/Construction/Resolution/TypeInterner.cs:32–48` throws until someone registers the rules and copies the current nullable value into isolated interners. `CS/AmbientProvider/AmbientTypeProviderV2.cs:69–72` does register them, but the public builder accepts any `IAmbientTypeProvider` (`ProgramModel/Construction/ProgramModelBuilder.cs:18–40`), whose only method omits this obligation (`ProgramModel/Contracts/IAmbientTypeProvider.cs:6–11`). The interner and `IEmittedConversions` are internal. An independent provider using the public contract can therefore leave a later query such as `B/Expressions/ShapeConstruction.cs:24` without rules.

**Smallest fix.** Supply mandatory conversion rules at model creation through the builder's composition point. Keep registration of projected types after source shells exist. The CLI's provider was present in both builds, so these runs do not exercise a missing provider.

### Trial state still changes under existing readers

**Reading.** `B/BindingAttempt.cs:22–25,66–69` gives a child its own records, but temporarily redirects readers of the same model, enclosing scopes, interner and diagnostic bag. See `ProgramModel/Model/ProgramModel.cs:47–65,74–84`, `ProgramModel/Model/Scopes/BodyScope.cs:63–88`, `ProgramModel/Construction/Resolution/TypeInterner.cs:56–66` and `Common/Diagnostics/DiagnosticBag.cs:113–126`. Even replay swaps the current queue in `B/IndexReadings.cs:52–64`. The `finally` blocks protect properly nested synchronous calls. I found no run demonstrating a race.

**Smallest fix.** Start by passing a separate replay cursor into the nested bind. Give the child context its own record and diagnostic sinks and a scope overlay keyed by original scope identity, so a resolver using the parent continues to see its own state.

### Storm still publishes the last parse positions

**Reading, inherited dependency.** `Parsing/Grammar.cs:11–12` captures both positions immediately after calling the rule. The generated rule still communicates through thread-static fields (`Source/Storm.SourceGenerator/Emit/ParserEmitter.cs:55–72`), so another parse on the same thread must never intervene between the call and those reads. A Storm entry point returning the node and both positions together would remove the ordering requirement. I found no intervening call in the current adapter.

## A changed decision

### Empty lambda parameters change abstract-member recovery

**Run and reading.** `Parsing/MistParser.AbstractPropertyDefaults.cs:104–119,196–213` resumes recovery after a property arrow and also scans field initializers. When `()` fails the type trial, its opening parenthesis sets `skipBody`, hiding the next arrow.

- `abstract A { int f = () => 1; }` changes from MIST0127 to MIST0335 and the executable's missing-entry-point error. Changing `()` to `x` still gives MIST0127 on both. This narrows the preservation claim in `parser-bounds`.
- `abstract A { int P => () => 1; }` loses the second MIST0127. The property arrow is still diagnosed. Neither case is the attributed indexer correction in `abstract-indexer-default`.

**Smallest compatibility fix.** For a non-parameter parenthesis that fails the type trial, step over its balanced group before looking for markers. **Owner choice.** The newer results are consistent with `specs/abstract-type-unification/requirements.md:277`, which concerns the property body. If that is the desired correction, skip the complete parsed property expression and field initializer consistently, including the single-name lambda, and document the change.

### A balanced malformed generic hides the empty size

**Run and reading.** In `BrokenArgument`, `stackalloc A<n + 1>[]` loses MIST0124 while retaining MIST0123 at `+`. `Parsing/MistParser.cs:151–156` treats any `<` remaining after a named element type like an unfinished generic, even when a closing angle and empty brackets follow. This differs from the valid nested type and tuple corrections in `parser-bounds`.

**Smallest compatibility fix.** On that recovery path only, ask the recovering type-argument production for a closing boundary before checking for `[]`. Leave genuinely unfinished arguments to the parser. This is a secondary diagnostic on malformed input. `specs/stack-only-types/requirements.md:85–86` settles empty sizes for a valid element type.

### Cost of the new size check

**Reading only, no timing measurement.** `Parsing/MistParser.cs:41,144–151` starts a grammar trial for every `stackalloc`, including those in successfully parsed code. Each trial takes the entire remaining token suffix (`Parsing/Grammar.cs:19–21`), which the generated stream walks and copies again (`Source/Storm.SourceGenerator/Emit/AstEmitter.cs:163–169`). For a file made of repeated constant-size declarations this makes the token copying quadratic. Give the rule an offset into the existing default-channel stream or bound the trial to the enclosing statement.

## Two homes

### An indexer can have two destinations for one argument

**Reading and run.** `B/CallForm.cs:56–84,157–164` selects the element for a scalar supplied to a homogeneous collection. `B/Expressions/IndexBinder.cs:158,189–198` consults the form for literal settlement, then converts and records the separately substituted declared parameter. `B/Indexability.cs:110–114` also reconstructs it. `ProgramAnalysis/ValueTargets.cs:76–77` checks that recorded parameter. In `ParamIndex`, `new Bag()[1]` against `this[params int[] items]` fails with MIST0157 for `int` to `int[]` on both builds.

**Smallest fix.** Keep the declared storage type separate and use the match's conversion target for the supplied value. **Owner choice.** Variadics §13 describes methods. If expansion is forbidden for indexers, reject that declaration or disable expansion at candidate selection instead of giving different answers downstream.

**Reading only.** For an inherited indexer reached at multiple closings, `B/Indexability.cs:298–305,321–324` restores the selected declaration from a temporary closed copy while retaining the copy's form. The `Declared` parameter in `B/CallForm.cs:73–84` can then refer to a substituted parameter on the copy. Remap the original slot and declaration with the winner, keeping the closed targets.

### Stage 5 reconstructs the collection reading

**Reading and run.** The invocation already retains the selected form at `B/Expressions/PostfixBinder.cs:332`. `ProgramAnalysis/ValueTargets.cs:218–228` calls `ProgramAnalysis/Content/ArgumentTargets.cs:66–75`, which considers both enumerability and element assignability. `ProgramAnalysis/Content/ArgumentInput.cs:30–32,117–123` uses enumerability alone for a single non-tuple pack input in `ProgramAnalysis/PurityJudge.Calls.cs:222`. In `ArrayItem` an `int[]` supplies one row to `params Row[]` on both builds. The latter predicate would call that same array whole. I observed no purity diagnostic.

**Smallest fix.** Pass the retained form to the two readers for settled calls. Keep explicit fallbacks for unresolved packs and calls without a form. Preserve the separate ranking and implicit conversion policies documented in `call-form`.

### Structural rewrites can drop CLR identity

**Reading.** If a child changes, `B/TypeParts.cs:135–141,158–164` rebuilds without the array's `ClrNonVectorArrayRank` or the function's `ClrDelegateType`. Both default to null in `ProgramModel/Construction/Resolution/TypeInterner.cs:246–257,325–329`, even though `B/TypeIdentity.cs:115–122` distinguishes them and `B/TypeSubstitution.cs:403,594–604` carries them through. This omission also appears in the earlier capture rewrite. I did not establish an observable regression.

**Smallest fix.** Forward the rank and nominal delegate on reconstruction. If a rewrite also substitutes inside the nominal delegate, expose that child explicitly and use its rewritten type.

### The backend still walks and pairs type children itself

**Reading.** `CS/AmbientProvider/Conversions/EmittedType.cs:152–164` repeats the structural walk for unknowns. `CS/AmbientProvider/Conversions/UnionRepresentation.cs:147–155` repeats the count and zip for tuples and constructed arguments.

**Smallest fix.** Use `TypeParts.Any` with `TypePart.Structure` and an `UnknownType` predicate, and `TypePairs.Tuple` and `TypePairs.InOrder` with `Spelt`. Keep the current treatment of dependent arguments and owners. Emitted identity separately erases some lengths in `CS/AmbientProvider/Conversions/EmittedType.cs:147–150`.

## A lost proof

**Reading, Tier 2.** `Test/Mist.Tests/Backend/AmbientTypeProviderV2AliasTests.cs:34–62` now gets its test cases and expected declarations from `WellKnownTypeMap.Entries`. The old 19 same-name aliases were an independent expectation with an exact set check. Removing the bidirectional `Index` entry at `CS/AmbientProvider/WellKnownTypeMap.cs:57` would remove that iteration and leave the import-only assertion unchanged. I found no other direct proof that `FindQualifiedType("System.Index")` returns the Standard instance.

**Smallest fix.** Keep the round-trip loop and one independent expected set of required qualified aliases. Resolve each to its expected Standard instance and compare the set with the same-name imports.

## A list of shapes

**Reading.** `CS/AmbientProvider/Conversions/UnionRepresentation.cs:72–78` excludes five expression kinds from possible constant conversions and treats everything else as potentially constant after a failed check. That includes a binary sum containing a nonconstant local, which `CS/AmbientProvider/Conversions/EmittedConversion.cs:244–273` can distinguish from a foldable sum. `UnionInput` is refused on both compilers and does not prove which internal evidence was used. Share the constant classification and let each reader choose how to treat genuinely unknown evidence.

**Reading.** `CS/AmbientProvider/Conversions/EmittedArgument.cs:148–161` gates a call to `ValueTargets.Of` on five expression kinds. `B/Expressions/IndexTarget.cs:211–215` preselects three shapes before `ProgramAnalysis/Content/ValueDestination.cs:22–34` classifies them again. Filter the returned destination roles for each reader, retaining the target-typed array restriction, explicit tuple mapping and block-lambda returns.

## Layers

**Reading.** The emitter and analysis separately identify the Standard task combiner. `ProgramAnalysis/Content/TaskUse.cs:181–207` recognizes forwarding by method name, arity and declaring type name. `CS/Emitter/Storage/CallAdaptations.cs:83–91` additionally checks Standard origin, static dispatch and the input array, but its `WhenAll` result test accepts any single-argument construction containing an array. The declared result is specifically `Task<TResult[]>` in `Source/Standard/Bootstrap/Task.mist:8`. `TaskArray` and `TaskResult` both work on both builds.

**Smallest fix.** Identify the declared operation once when registering Standard members. Let analysis decide how the argument escapes and let the emitter verify the closed storage shape and choose its adaptation.

## What held up

- A search of C# files in `ProgramModel` and `ProgramAnalysis` found zero references to `Mist.Backends`, `CSharpTranspiler` or `Emitter.`. The model contract supports in-memory conversion queries. I found no analysis pass invoking emission.
- `CS/Emitter/Facts/ProgramFacts.cs:45–50` supplies setter backing information to lifetime analysis. The store transfer in `ProgramAnalysis/Flow/LocalLifetimes.Stores.cs:30–49` owns replacement. I found no emitter edit of the returned plan.
- Detached body gathering reads trial results without installing the setter local or constructor chain. `OperationFailure` keeps prior failure and pending analysis distinct. The lowered `OperationInputs` visitor supplies operands to shape checks, closure checking and step walking. These describe different stages.
- The special-call readers consume a closed signature's adaptation. A signature alone cannot specify invariant culture or full regex matching. `RegexRead` preserved both pattern text and full matching.
- `Driver/ProjectFileParser.cs:451–489` preserves the manifest's single-final-LF exception while keeping project property names strict. The invalid characters are distinct Unicode scalars in order. `Source/Mist.CLI/CliCommands.cs:32–46` gives both parsing passes, help and dispatch one ordered vocabulary. On both builds, `version ignored` printed `mist 0.318.0` and exited 0. `--warnings-as-errors version` exited 1 with MIST0422 and `--help` exited 1 with MIST0429 and usage. Both streams matched byte for byte for all three commands.
- I found no contradictory tier in the changed fixtures I traced. The alias fixture uses empty assembly input. Hand-built token streams that invoke parser productions moved to Tier 2. The removed primitive scan rows exercised a deleted table. The backing-write checks survive in `ReplacementLifetimePlanTests`. The final `TrialCaptureListingTests` class declares Tier 2 despite the earlier Tier 1 description in `backend-seam`.

## Paired CLI runs

I built `Source/Mist.CLI` in separate archives of the two commits with Storm at `b71f605438263e820b6271123f1eb703af458563` and .NET SDK 10.0.113. Both `taskpolicy -a dotnet build Source/Mist.CLI` builds finished with zero warnings and zero errors. From the review checkout I ran each CLI against the same project path, clearing generated output between runs.

```sh
taskpolicy -a dotnet "$cli" run "spikes/architecture/review/programs/model/$name" --quiet
```

Here `$cli` is the absolute path to that build's `Source/Mist.CLI/bin/Debug/net10.0/osx-arm64/mist.dll`. The exit and stdout columns apply to **each** revision. A dash means zero bytes. Stdout shows LF as `\n`. Stderr cells give lines in order from the key below, each including its final LF.

| Project | Exit on both | Stdout on both | Base stderr | Main stderr |
| --- | ---: | --- | --- | --- |
| [ValueSlot](programs/model/ValueSlot/Program.mist) | 1 | - | D1 | D1 |
| [ValueOnly](programs/model/ValueOnly/Program.mist) | 0 | `value\n` | - | - |
| [PublicType](programs/model/PublicType/Program.mist) | 0 | `value\n` | - | - |
| [LambdaField](programs/model/LambdaField/Program.mist) | 1 | - | D2 | D3 D4 |
| [FieldControl](programs/model/FieldControl/Program.mist) | 1 | - | D5 | D5 |
| [NestedLambda](programs/model/NestedLambda/Program.mist) | 1 | - | D6 D7 | D6 |
| [BrokenArgument](programs/model/BrokenArgument/Program.mist) | 1 | - | D8 D9 | D9 |
| [TupleSize](programs/model/TupleSize/Program.mist) | 0 | - | - | - |
| [ParamIndex](programs/model/ParamIndex/Program.mist) | 1 | - | D10 | D10 |
| [ArrayItem](programs/model/ArrayItem/Program.mist) | 0 | `1\n` | - | - |
| [TypedArray](programs/model/TypedArray/Program.mist) | 0 | `2\n` | - | - |
| [NamedLength](programs/model/NamedLength/Program.mist) | 1 | - | D11 | D11 |
| [LengthChoice](programs/model/LengthChoice/Program.mist) | 0 | `2\n` | - | - |
| [NestedIndex](programs/model/NestedIndex/Program.mist) | 1 | - | D12 | D12 |
| [OptionalByte](programs/model/OptionalByte/Program.mist) | 1 | - | D13 | D13 |
| [UnionInput](programs/model/UnionInput/Program.mist) | 1 | - | D14 | D14 |
| [RegexRead](programs/model/RegexRead/Program.mist) | 0 | `x\nFalse\n` | - | - |
| [TaskResult](programs/model/TaskResult/Program.mist) | 0 | `1\n` | - | - |
| [TaskArray](programs/model/TaskArray/Program.mist) | 0 | `1\n` | - | - |

### Stderr key

`$P` expands to `spikes/architecture/review/programs/model`. `$ROOT` is the absolute path of the review checkout. Remove the key and its following space to recover each line.

```text
D1 $P/ValueSlot/Program.mist(8,38): error MIST0160: The type 'Box.N' is inaccessible here: private types are accessible only within the declaring type.
D2 $P/LambdaField/Program.mist(1,25): error MIST0127: Property slots cannot have default implementations. Only methods can have defaults.
D3 $P/LambdaField/Program.mist(1,14): error MIST0335: This member is not permitted on abstract types.
D4 $ROOT/$P/LambdaField/mist.toml: error MIST0108: Project 'LambdaField' produces an executable but declares no entry point. Add a 'static void Main()' method, or set output type to library.
D5 $P/FieldControl/Program.mist(1,24): error MIST0127: Property slots cannot have default implementations. Only methods can have defaults.
D6 $P/NestedLambda/Program.mist(1,20): error MIST0127: Property slots cannot have default implementations. Only methods can have defaults.
D7 $P/NestedLambda/Program.mist(1,26): error MIST0127: Property slots cannot have default implementations. Only methods can have defaults.
D8 $P/BrokenArgument/Program.mist(1,9): error MIST0124: A 'stackalloc' expression requires an element type and a bracketed size, for example 'stackalloc T[n]'.
D9 $P/BrokenArgument/Program.mist(1,24): error MIST0123: Unexpected '+' at line 1. No grammar rule accepts it here, so the parser stopped before the end of the file.
D10 $P/ParamIndex/Program.mist(5,29): error MIST0157: Cannot implicitly convert type 'int' to 'int[]'.
D11 $P/NamedLength/Program.mist(3,33): error MIST0279: Dependent parameter 'N' cannot be forwarded to 'Length': an unconstrained parameter is not proven to imply '>= 0'.
D12 $P/NestedIndex/Program.mist(3,22): error MIST0275: Index 'int' is not proven within the bounds of 'a', which needs == 0 (fails when int <= -1).
D13 $P/OptionalByte/Program.mist(2,9): error MIST0380: 'byte | void' cannot be constructed, so 'new(...)' has nothing to create here. Only a class or a struct can be.
D14 $P/UnionInput/Program.mist(4,49): error MIST0157: Cannot implicitly convert type 'int' to 'byte | string'.
```
