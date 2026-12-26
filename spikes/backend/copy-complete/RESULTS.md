# Copying everything known: the sample suite, and which generics code stops running

**With `MIST_SPIKE_SPECIALIZE_ALL=1` the combined sample program now compiles, runs and prints its baseline, apart from the four lines that were expected to differ.** No sample is left out. With the switch off the output is still the baseline byte for byte.

**No file and no class of the backend stops running when everything known is copied.** Of the 10,431 lines of generics and struct machinery that one compile of the samples runs today, 226 do not run with the switch on, and 262 others start running.

This continues [One copy per closing](../specialize-all/RESULTS.md). The branch is `spike/backend-copy-complete`. Nothing here is meant for main.

## The answer in one paragraph

With everything known copied, 226 of 16,886 executable lines in the five mechanism groups stop running (2.2% of the 10,431 that run today), and none of the 115 files or their classes goes quiet. In the same program without the two samples that close a generic with a run-time value, where the plan shares exactly one declaration, 608 of 9,295 stop (6.5%). The lines that still run serve four things, which overlap a little. 1,540 run only because some closing is a run-time value. 647 serve struct inheritance and default methods, which copying does not touch. 2,197 make and place the copies, 154 more than before. Most of the rest are questions asked of every declaration and call site whose answer is now "nothing needed": the `d_gen_witness` group, which passes facts about `T` into shared bodies, still runs 1,176 lines in a program whose generated C# has no such parameter left. Line coverage counts the asking, so it understates the change. The generated code shows it better: hidden parameters fall from 124 to 31, and all 31 are in one file of the run-time values sample.

## Part 1. The six error groups

The starting point was commit `b0813dda8`: 49 C# errors with the switch on. Each row is one commit. Sizes are lines added and removed in `Source/`.

| # | Group | Errors | Left after | Commit | Size | Belongs to |
| ---: | --- | ---: | ---: | --- | ---: | --- |
| 1 | Receiver and method arguments planned independently | 20 | | `090b1f0eb` | +27 −2 | Patch |
| 2 | Generic forwarding to a copied default | 6 | 23 | `babcfeaa3` | +19 −4 | Patch |
| 3 | Delegates that lose their result | 7 | 16 | `1c8cca3f6` | +7 −0 | Patch |
| 4 | Pack bindings and wrong-width branches | 11 | 5 | `9530c0550` | +39 −1 | Part idea, part patch |
| 5 | Impossible closed tuple tests | 4 | 1 | `90163d3fc` | +14 −3 | Idea |
| 6 | Constructor factory collision | 1 | 0 | `188569dee` | +3 −1 | Patch |
| | All six | 49 | 0 | | +109 −11 | |

The order was largest first except twice. Groups 1 and 2 were worked and counted together: the count passed through 33, with new errors mixed in, before it reached 23. The delegate group went before the larger pack group because it was a change at one site.

No group needed new machinery. Every change is guarded by the switch.

### 1. Receiver and method arguments planned independently

- **Cause.** The planner keeps one list of argument lists per generic method, apart from the copies of the type that declares it. Every receiver copy was given every method copy. In [DefaultSlot](../specialize-all/DefaultSlot/Program.mist) the string receiver got a body that returns an integer, and the integer receiver one that returns a string.
- **Change.** Where copies of a method are listed for a receiver copy, a copy is skipped if a bound on one of the method's parameters, closed with the receiver copy's arguments, refuses the method copy's argument. A bound that is still open after that is not judged, and neither is a pack parameter.
- **Belongs to.** A patch. It removes only the pairs that cannot type-check. A pair that type-checks and that no call uses is still written. The idea needs the planner to key a method copy by its receiver copy.

### 2. Generic forwarding to a copied default

- **Cause.** A conformer's explicit implementation of a slot on a value-routed abstract was written once, still generic, and forwarded type arguments. The slot and the restated method had already become one non-generic member per copy.
- **Change.** The explicit implementation is written once per copy of the member, inside that copy's naming.
- **Belongs to.** A patch. One emitter did not know about copies. The idea adds nothing here.

### 3. Delegates that lose their result

- **Cause.** A method `R Invoke<R>(func<R> f)` copied at `R = Void` returns the value `Standard.Void` in its body. Substituting the same closing into the function type spelled `Action`.
- **Change.** In a copy, a function type whose written result is a parameter keeps a value-returning delegate when the closing fills that result with void.
- **Belongs to.** A patch. It covers the function type that is itself the parameter's type. The idea needs void as a type argument to stay distinct from "returns nothing" everywhere a type is spelled. [NestedVoid](NestedVoid/Program.mist) puts the function type inside another type argument and fails in both modes, differently. See the defects below.

### 4. Pack bindings and wrong-width branches

- **Cause.** Tuple patterns over a pack read the width from the per-width scope. A copy made per closing has no such scope, so the patterns were lowered as if no width matched. Bindings became `object`. A branch written for another width survived with a call to a generic that no longer exists.
- **Change.** Three parts. The width is read from the copy's closing. A pack element past that width is spelled `object`. An `if` that tests the pack against another width is left out of the copy and its `else` is written in its place.
- **Belongs to.** Leaving out the branch belongs to the idea: a copy knows the width and can answer the test when it is written. The other two parts are patches. The width now has two sources.

### 5. Impossible closed tuple tests

- **Cause.** A copy spells its pack tuple as one C# value tuple. C# refuses a type test of that value against a different tuple type. The shared body could run the same test and answer false.
- **Change.** The rule of group 4 also leaves out a tuple type test whose tested tuple is spelled differently from the copy's own.
- **Belongs to.** The idea. The copy's closing answers the test.

### 6. Constructor factory collision

- **Cause.** Constraints `new(int)` and `new(A)` each demand a static factory. In the copy at `A = int` both became `__New(int)`.
- **Change.** A second factory with the same C# parameters and member name is skipped. One member answers both constraint interfaces.
- **Belongs to.** A patch. The demands should be reconciled after substitution, where they are collected.

### A seventh obstacle outside the six groups

`Standard.IClonable<>` stayed one shared generic in the combined build only by accident. Two samples close some generic with a run-time value, and the spike keeps a declaration shared when any closing does that. Without `RuntimeDependentValues` and `QualifiedArrayStorage` the contract was copied and the build failed with 1,797 errors. The generated clone helper tests and builds the open interface at run time.

Commit `a2de87a72` (+3 −1) never seeds the clone contract. This is a patch. A clone helper written per copy would not need the open contract.

### State of the combined build

Checked at `01393a94b`, the last commit that changes `Source/`. "The head" below means that commit. Later commits add only this report and its tables.

| Switch | Exit | Lines | Compared with the baseline |
| --- | ---: | ---: | --- |
| Off | 0 | 3,863 | Identical. SHA-256 `2a07f1ae…cb52` for both. |
| On | 0 | 3,863 | Lines 2,307 to 2,310 differ. Nothing else. |

The four lines are the `stated`, `widened`, `inferred` and `group` lines of `GenericExtensionMethods`. Each prints a .NET type name, and ``Shelf`1[GenericExtensionMethods.Animal]`` becomes `Shelf__GenericExtensionMethods_Animal`. Standard error is empty in both modes.

With the switch on the plan has 375 copied and 134 shared generic declarations. Of the shared, 132 belong to `RuntimeDependentValues` (four of them extension members), one to `QualifiedArrayStorage`, and one is the clone contract.

### Other checks at the head

- **Samples that failed alone before.** `AutomaticClone`, `CallableInference`, `ConstructorConstraintSignatures`, `FirstClassFunctions`, `Ownership`, `RuntimeDependentValues`, `Variadics` and `VariadicSpecialization` each exit 0 with the switch on and print what they print with it off.
- **`GenericExtensionMethods` alone.** Exit 0. Only the four type-name lines differ.
- **The program without run-time closings.** 117 samples. Exit 0, 3,360 lines, the same four lines differ from its own run with the switch off. One declaration is shared, the clone contract.
- **Small programs of the earlier report.** `Associated`, `CloneContract`, `DefaultSlot`, `Factories`, `PackElement`, `PackTest`, `RoutedDefault`, `RuntimeSlot` and `VoidResult` print the same in both modes. So do `ClosingBridge`, `ContextView`, `FactoryView`, `Mixed`, `RuntimeConstruction` and `RuntimeDefault` of [copy-witnesses](../copy-witnesses/RESULTS.md).
- **Still different, as recorded before.** `Names` prints the copy's type name. `Growth` stops with `MIST0027` (Part 3). `DefaultView` stops with `MIST0424` with the switch on. `LengthState` prints `True True False` off and `True False False` on for its three array tests.

## Part 2. What runs

### Method

Line coverage by `coverlet.collector` 6.0.4. A [small harness](coverage/CompileOnce.cs) calls the CLI's own entry point once, in the test process, with `build samples/AllFeaturesV2`. Only `Mist.Core` is instrumented. One run is one compile. The switch is the only difference between the two runs.

A line counts as run if it was hit at least once. Lines are source lines with a sequence point, so a declaration or a brace is not counted. A lambda's lines are counted with the class that wrote it.

The measurement was taken twice, at `a2de87a72` and at the head. The two agree except for the lines the later commits added.

A mechanism is a file `Name.cs` or `Name.*.cs` whose name is listed in sections `d_gen_slots` to `d_struct` of [the map digest](../map-digest.md). `d_gen_witness` names 14 mechanisms though its heading says 13. `d_gen_other` names 18 of its 21. The three unnamed ones are not in any group here.

### Tables

- [FILES.tsv](coverage/tables/FILES.tsv): each of the 697 files with executable lines, lines run off, lines run on, lines only off, lines only on, mechanism and group.
- [CLASSES.tsv](coverage/tables/CLASSES.tsv) and [METHODS.tsv](coverage/tables/METHODS.tsv): the same per class and per method. The method table also has the six comparison runs.
- [SUMMARY.md](coverage/tables/SUMMARY.md): totals, every mechanism, the methods that stop, the files that run in neither mode, and the comparisons below.

### Totals for one compile of the samples

| Scope | Files | Executable | Run off | Run on | Only off | Only on | Neither |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `Source/Mist/Backends` | 697 | 81,966 | 48,288 | 48,098 | 617 | 427 | 33,251 |
| `d_gen_slots` | 25 | 4,587 | 3,189 | 3,190 | 25 | 26 | 1,372 |
| `d_gen_witness` | 20 | 2,922 | 1,705 | 1,642 | 66 | 3 | 1,214 |
| `d_gen_copies` | 43 | 5,143 | 2,740 | 2,902 | 16 | 178 | 2,225 |
| `d_gen_other` | 18 | 3,018 | 2,036 | 1,973 | 118 | 55 | 927 |
| `d_struct` | 9 | 1,216 | 761 | 760 | 1 | 0 | 455 |
| The five groups | 115 | 16,886 | 10,431 | 10,467 | 226 | 262 | 6,193 |

Line executions in the five groups rise from 179.7 million to 197.7 million. The machinery does more work with the switch on.

Of the 178 lines of `d_gen_copies` that run only with the switch on, 37 are the spike's own file.

### What stops

- **Files:** none.
- **Classes:** none.
- **Methods:** 53, with 316 lines. 21 of them, with 101 lines, are in the five groups. [SUMMARY.md](coverage/tables/SUMMARY.md) lists all 53.

The lines that stop are concentrated in the two things copying replaces.

| Where | Lines only off | What stops |
| --- | ---: | --- |
| `MonomorphSet`, `Monomorph` | 86 | One declaration per pack width. Copies fix the width. |
| `MonomorphReference`, `MonomorphEmitter`, `ShiftedPackElements` | 77 | The same, outside the five groups. |
| `AccessorHolder`, `AccessorTarget`, `UnsafeAccessors` | 92 | Unsafe accessors over a generic definition's own parameters. Outside the five groups. |
| `ConstructorWitnesses`, `DefaultWitnesses`, `ContextKeyWitnesses`, `DefaultConstraintWitness` | 65 | Naming and passing a hidden parameter. |
| `StorageStamping`, `SlotLift` | 47 | Storage registry writes, and associated types answered at each closing. |
| `ConstructorInitializers` | 23 | Outside the five groups. |

### What the lines that still run serve

Three comparison programs separate the reasons. Each was compiled with the switch off and on.

- **Without run-time closings.** The samples without `RuntimeDependentValues` and `QualifiedArrayStorage`. Everything except the clone contract is copied.
- **`HelloMist` alone.** A program that declares no generic. The standard library compiled with it does.
- **`GenericTypes` alone.**

| Scope | Run on | Also without run-time closings | Only with run-time closings | Also in `HelloMist` alone |
| --- | ---: | ---: | ---: | ---: |
| `d_gen_slots` | 3,190 | 2,531 | 659 | 1,674 |
| `d_gen_witness` | 1,642 | 1,174 | 468 | 835 |
| `d_gen_copies` | 2,902 | 2,656 | 246 | 1,739 |
| `d_gen_other` | 1,973 | 1,866 | 107 | 990 |
| `d_struct` | 760 | 700 | 60 | 361 |
| The five groups | 10,467 | 8,927 | 1,540 | 5,599 |

The same lines by what each mechanism is for. The purposes are my reading of the digest, not a measurement.

| Purpose | Executable | Run off | Run on | Only off | Run on without run-time closings | Only off there |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| A value known only at run time | 3,030 | 2,160 | 2,168 | 2 | 1,463 | 34 |
| A fact about `T` passed into a shared body | 2,451 | 1,432 | 1,369 | 66 | 958 | 255 |
| A view closed with `unknown` | 1,276 | 820 | 817 | 3 | 649 | 131 |
| Struct inheritance and default methods | 1,029 | 647 | 647 | 0 | 621 | 0 |
| Making and placing the copies | 4,246 | 2,043 | 2,197 | 16 | 2,162 | 31 |
| One declaration per pack width | 342 | 284 | 198 | 86 | 198 | 86 |
| Associated types | 434 | 285 | 264 | 21 | 258 | 27 |
| An abstract's member on a struct | 374 | 129 | 145 | 0 | 138 | 5 |
| Union carriers | 568 | 452 | 460 | 0 | 438 | 0 |
| Defaults and storage that starts from them | 1,975 | 1,515 | 1,484 | 31 | 1,355 | 36 |
| Naming the member C# must call | 1,161 | 664 | 718 | 1 | 689 | 3 |

What this shows:

- **Run-time values.** 1,540 lines of the five groups run only when the program closes something with a run-time value. This is the part copying cannot reach. A further 1,463 lines of the run-time value mechanisms run even without such a closing. They discover and mark parameters before anything decides whether a value is needed. 1,079 of those run for `HelloMist`.
- **`unknown` views.** 817 lines, three fewer than with the switch off. 649 run without run-time closings.
- **Struct inheritance and default methods.** 647 lines in both modes. Copying does not touch them.
- **Something else: questions whose answer is now no.** The mechanisms that pass a fact about `T` still run 958 lines in the program without run-time closings. That program's generated C# has no hidden parameter. The lines are the query entry points. `ConstructorWitnesses.Of` executes 637,418 line-hits with the switch on, `ClosingWitnesses.Factored` 426,882 and `ClosingWitnesses.Decide` 372,475. Each is asked at every site and answers that nothing is needed.
- **Something else: the copies.** The copy planner and placement run 2,197 lines, 154 more than before.
- **A floor.** 5,599 of the 10,467 lines run for a hello program with the standard library. They are not specific to any sample.

### What the generated code shows

Line coverage cannot tell a mechanism that produced output from one that was only asked. The spike's site counter can. These are sites in the generated C# of the two programs, at the head.

| Emitted | Samples off | Samples on | Without run-time closings off | On |
| --- | ---: | ---: | ---: | ---: |
| Hidden closing parameters | 27 | 25 | 0 | 0 |
| Hidden constructor parameters | 56 | 3 | 52 | 0 |
| Hidden default parameters | 30 | 3 | 27 | 0 |
| Hidden context key parameters | 11 | 0 | 11 | 0 |
| All hidden parameters | 124 | 31 | 90 | 0 |
| Storage stamp calls | 7 | 6 | 6 | 5 |
| Width forms outside the copy plan | 57 | 2 | 57 | 2 |

All 31 hidden parameters left with the switch on are in `RuntimeDependentValues/ClosingOperations.cs`. Hidden value fields appear in the same 13 generated files in both modes, 12 of `RuntimeDependentValues` and one of `QualifiedArrayStorage`, and in none without those two samples.

The earlier report counted 136 hidden parameters with the switch on. That was at its own commit, in a build that did not compile.

One mechanism still writes output nobody reads. `ConstructorConstraintInterfaces` runs the same 80 lines in both modes. With the switch on the generated code of the samples still declares five constraint interfaces and 13 static factories that implement them, and calls none. With the switch off the program without run-time closings calls them at nine sites.

### Code that runs in neither mode

33,251 executable lines of the backend run in neither mode, 6,193 of them in the five groups. One compile of the samples reaches 59% of the backend's lines. The measurement says nothing about the rest.

66 files with 5,392 lines run in neither mode. [SUMMARY.md](coverage/tables/SUMMARY.md) lists them. Seven are in the five groups.

| File | Group | Executable |
| --- | --- | ---: |
| `UnionSpecialization.CopiedBodies.cs` | `d_gen_copies` | 375 |
| `UnionSpecialization.ClosedBodies.cs` | `d_gen_copies` | 129 |
| `ReceiverDefaults.cs` | `d_gen_witness` | 93 |
| `UnionSpecialization.CopyNames.cs` | `d_gen_copies` | 41 |
| `DividedSlots.cs` | `d_gen_slots` | 32 |
| `ClosingWitnesses.Handed.cs` | `d_gen_witness` | 28 |
| `SlotReach.Outside.cs` | `d_gen_slots` | 28 |

At method level 2,409 methods with 20,649 lines run in neither mode, 541 of them with 3,819 lines in the five groups. [METHODS.tsv](coverage/tables/METHODS.tsv) has them as rows with zero in both columns.

## Part 3. Following only the members a program uses

[Growth](../specialize-all/Growth/Program.mist) calls `Read` on `Nest<int>`. The type also has `Next`, which returns `Nest<T[]>`. Nothing calls `Next`. The planner follows the signature of every member of every copy, so it reaches `Nest<int[]>`, `Nest<int[][]>` and so on, and stops with `MIST0027`.

### What it takes in today's planner

The planner already drops members from a copy. A member whose `where` clause refuses the closing is excluded, and its signature and body are then not followed. Following use means adding the unused members to that same exclusion, and making the emitter skip them in copies. Three things make it more than that.

- **Use must be reachability.** The right set is the members reachable from the entry points, per copy. The planner would have to grow the set of used members and the set of copies together, since a newly reached member can add a copy and a new copy can reach a member.
- **The backend calls members the model does not show.** Generated code calls `Result.Success` and `Result.Failure`, clone and drop members, `ToString`, and members that fill an abstract's slot. Each generator would have to declare what it calls.
- **A public generic has callers the program does not contain.** A library cannot know which members are used. This is the closed-world limit of the earlier report.

### The trial

Commit `1e370bdf8` (+43 −1) is a small version behind a second switch, `MIST_SPIKE_USED_MEMBERS=1`. It needs the first switch as well. A method of a generic class or struct is left out of the copies when no call or method reference in any emitted body names it. Types of `Standard`, members that fill a slot, and the names the backend calls are exempt.

| Program | Result with both switches |
| --- | --- |
| `Growth` | Prints `7`. No `MIST0027`. `Next` is not in the copy. |
| The samples | Exit 0, 3,863 lines, the same four lines differ from the baseline. |
| Generated C# of the samples | 82,537 lines become 81,796. 23 files differ. |

Limits of the trial:

- "Named nowhere" is weaker than reachability. A member called only from an unused member is kept.
- The standard library is exempt, so its unused members are still followed.
- Only methods are left out. Properties, operators and nested types are followed as before.
- `Growth` emits three copies of `Nest`: the one for `int` and two array closings. I did not find what interns the two extra closings.

## Defects found in passing

- **A function type with a void result inside another type argument.** [NestedVoid](NestedVoid/Program.mist) passes `Holder<func<Void>>` to `R Invoke<R>(Holder<func<R>> h)`. With the switch off the build stops: C# cannot convert `Holder<System.Action>` to `Holder<System.Func<Standard.Void>>`. With it on the build stops with `CS0029`, `void` to `Standard.Void`. The switch-off failure is on main's behaviour, not on this spike.
- **`DefaultView` and `LengthState`.** Both were recorded in [copy-witnesses](../copy-witnesses/RESULTS.md) and are unchanged.
- **The digest's counts.** `d_gen_witness` lists 14 names under a heading that says 13. `d_gen_other` lists 18 under a heading that says 21.

## Not reached

- The 119 samples were not each run alone. The eight that failed alone before and `GenericExtensionMethods` were, at the head.
- The three unnamed mechanisms of `d_gen_other` are not in the group totals.
- Branch coverage was not collected. A line that runs only to return "no" counts the same as one that does work.
- The trial of Part 3 was not measured for coverage.
- No tests were added and the full test run was not made, as the assignment asks. `dotnet build Mist.slnx` has no warnings and `dotnet format Mist.slnx --verify-no-changes` passes at the head.

## Reproduce

Use an SDK 10 shell at the repository root, with the Storm submodule initialized. On macOS I ran everything at background priority.

```sh
taskpolicy -a dotnet build Mist.slnx
cli=Source/Mist.CLI/bin/Debug/net10.0/osx-arm64/mist.dll

# Part 1
taskpolicy -a dotnet "$cli" run samples/AllFeaturesV2 --quiet > off.out
cmp off.out samples/__baselines__/AllFeaturesV2.out
MIST_SPIKE_SPECIALIZE_ALL=1 taskpolicy -a dotnet "$cli" run samples/AllFeaturesV2 --quiet > on.out
diff samples/__baselines__/AllFeaturesV2.out on.out

# Part 2: one report per run, then the tables
cov=spikes/backend/copy-complete/coverage
taskpolicy -a dotnet build $cov/Coverage.csproj
taskpolicy -a dotnet test $cov/Coverage.csproj --no-build --settings $cov/coverage.runsettings \
    --collect:"XPlat Code Coverage" --results-directory reports/full-off
MIST_SPIKE_SPECIALIZE_ALL=1 taskpolicy -a dotnet test $cov/Coverage.csproj --no-build \
    --settings $cov/coverage.runsettings --collect:"XPlat Code Coverage" --results-directory reports/full-on
# move each coverage.cobertura.xml to reports/full-off.xml and reports/full-on.xml, then
python3 $cov/tables.py reports $cov/tables

# the program without run-time closings, and the other comparison programs
python3 $cov/variant.py scratch/NoRouted RuntimeDependentValues QualifiedArrayStorage
MIST_SPIKE_COVERAGE_PROJECT=scratch/NoRouted taskpolicy -a dotnet test $cov/Coverage.csproj ...   # norouted-off, norouted-on
MIST_SPIKE_COVERAGE_PROJECT=samples/HelloMist ...                                                  # hello-off, hello-on
MIST_SPIKE_COVERAGE_PROJECT=samples/GenericTypes ...                                               # generic-off, generic-on

# Part 3
MIST_SPIKE_SPECIALIZE_ALL=1 MIST_SPIKE_USED_MEMBERS=1 taskpolicy -a dotnet "$cli" run spikes/backend/specialize-all/Growth --quiet
```

`tables.py` writes the comparison sections only when all eight reports are present. Do not run two compiles of one project at the same time; they share its `out` folder. If a coverage run is interrupted, rebuild the harness from a clean `bin` and `obj`, since the collector instruments `Mist.Core.dll` in place and restores it only at the end.
