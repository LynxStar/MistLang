# Plain defaults and values through discovery

MIST-4651 compares the staged emitter with `fd0faf365` on `main`.

## Default construction

The lowering step requests a storage constructor with an empty field list when a class default must bypass the constructor written in Mist. The empty constructor leaves the instance's storage at CLR zero. Any subsequent default fills still run in their original order. A struct default that bypasses its constructor still uses C# `default`.

### OptionalDefaultability.Program.g.cs

Before

```csharp
Config t7 = ((Config)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Config)));
Chosen_Of_String t107 = ((Chosen_Of_String)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Chosen_Of_String)));
```

After

```csharp
Config t7 = new Config(default(System.ValueTuple), default(System.ValueTuple));
Chosen_Of_String t107 = new Chosen_Of_String(default(System.ValueTuple), default(System.ValueTuple));
```

### Ownership.DefaultDemo.g.cs

Before

```csharp
Engine e1 = ((Engine)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Engine))).Clone();
Engine e2 = ((Engine)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Engine))).Clone();
```

After

```csharp
Engine e1 = new Engine(default(System.ValueTuple)).Clone();
Engine e2 = new Engine(default(System.ValueTuple)).Clone();
```

### Ownership.PartialMoveDemo.g.cs

Before

```csharp
Engine t3 = ((Engine)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Engine)));
```

After

```csharp
Engine t3 = new Engine(default(System.ValueTuple));
```

The corresponding constructors added to `OptionalDefaultability.Config.g.cs`, `OptionalDefaultability.Chosen_Of_String.g.cs` and `Ownership.Engine.g.cs` are

```csharp
internal Config(System.ValueTuple arg0, System.ValueTuple arg1)
{
}

internal Chosen_Of_String(System.ValueTuple arg0, System.ValueTuple arg1)
{
}

internal Engine(System.ValueTuple arg0)
{
}
```

The tags distinguish these constructors by arity. `Config` and `Chosen_Of_String` already have one-argument constructors, and `Engine` has a two-argument constructor.

## Fields and properties

`StepWalk` supplies the parent statement's index when it enters a nested block. `WaitSafety` uses that index to read the suffix and passes no mutable `After` property between visits. Declaration discovery updates a pass-local refusal, then returns it with the entry key. It still reports the last growth refusal in discovery order in ordinary and census modes.

The field-store audit of `Mist.Core.dll` covers staged types, backing fields and field addresses. It excludes compiler-generated local and delegate storage and init-only properties. It found these source-defined fields or properties assigned outside construction.

| Revision | Field or property | Writers |
| --- | --- | --- |
| Before and after | `BodyLowering.temporaries` | `Temporary` in `BodyLowering.cs`, `Acquire` in `BodyLowering.Places.cs` and `Flag` in `BodyLowering.Releases.cs` |
| Before | `WaitSafety.Scope.After` | `Visit` |
| Before | `CloseDeclarations.unbounded` | `Admit` |

The field criterion applies to checked-in Mist source, as confirmed by the operator. Checked-in `Source/Mist` declares no thread-static, thread-local or async-local fields. The `AsyncLocal` reference in `TreeBuilder.Contexts.cs` names a type emitted into Mist programs. While building Mist, the pinned Storm generator emits nine `[ThreadStatic]` fields in `MistParser` under `Source/Mist/obj`, and these are present in `Mist.Core.dll` before and after. Their emitter is `Source/Storm.SourceGenerator/Emit/ParserEmitter.cs`.

## Verification

On macOS arm64, .NET SDK 10.0.113 ran at background priority with `DOTNET_USE_POLLING_FILE_WATCHER=1` for program runs. The replay compared exit status, stdout bytes and stderr bytes at identical working and output paths for each project. Libraries and `GrowingUse` used `build`. The other projects used `run`. Both versions also ran `mist test` on `Testing` and passed all five tests. Its extra output differed in restore and test durations.

| Projects | Count | Exit 0 on both | Exit 1 on both | Other exits on both |
| --- | ---: | ---: | ---: | --- |
| Samples | 125 | 121 | 4 | |
| Staged programs | 293 | 250 | 41 | `ChosenExit` 7, `ConstructorThatThrows` 134 |
| Facts programs | 39 | 14 | 25 | |

All 457 projects matched exactly. A scan of 4,290 emitted C# files found zero `GetUninitializedObject` calls after the change, down from ten across the composed and standalone samples. The 1,376 files from staged programs had zero calls on both versions. The only C# diffs were the default allocations and storage constructors shown above, including their standalone copies.

`AllFeaturesV2` exited 0 with empty stderr and matched the unchanged 112,314-byte stdout baseline on both versions. Its 1,343 emitted C# files kept the same paths, and its five reflection calls became zero. `LandTwoLoops` exited 1 with empty stdout and reported MIST0027 for `Program.Next` at line 9, column 61 before and after, in ordinary and census modes.

The hand-built tests cover selecting empty class storage (Tier 1), passing enclosing suffixes to a nested wait (Tier 2), and choosing the last independent growth refusal in both ordinary and census modes (Tier 2). The focused ledger passed 27 cases. The solution build reported zero warnings and errors, and `dotnet format Mist.slnx --verify-no-changes` passed. The full ledger at `TestResults/ledger/20261228-023352-2-nanbb9/` passed 29,371 tests across four assemblies with zero failures or skips.
