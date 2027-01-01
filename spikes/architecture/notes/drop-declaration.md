# MIST-4722 Drop declarations with parameters

MIST-4723 supersedes this investigation. The compiler now refuses `Drop(int)` at the method name with `MIST0737`.

The standard pipeline has no declaration rule for
[Drop semantics Requirement 2.3](../../../specs/drop-semantics/requirements.md#requirement-2-drop-method-declaration).
The built CLI accepted `Drop(int n)` on a linear class both as its only
`Drop` method and alongside a parameterless `Drop()`. Neither library
build produced a diagnostic. The brief calls for an investigation report
in this case. Compiler and test sources are unchanged.

[MethodBuilder.Resolve](../../../Source/Mist/ProgramModel/Construction/Members/MethodBuilder.cs)
admits these declarations through ordinary method construction.
[OwnedTypes.DeclaredDrop](../../../Source/Mist/ProgramAnalysis/OwnedTypes.cs)
selects the first method matching `IsDrop`, which requires the name
`Drop`, zero parameters, and an instance method. Its callers in ownership
analysis, release selection, and flow planning use that answer to identify
cleanup. [DropSynthesis](../../../Source/Mist/ProgramModel/Construction/DropSynthesis.cs)
uses a zero-parameter lookup to decide whether to synthesize cleanup.
[SlotFillers.MatchesSynthesizedDrop](../../../Source/Mist/ProgramAnalysis/SlotFillers.cs)
checks whether a synthesized cleanup can fill a slot. None of these checks
reports a declaration with parameters. There were zero declaration rules
for Requirement 2.3 before the investigation and there are zero after it.
The cleanup readers keep their existing behavior.

No tests were added or removed at any tier. No fields or settable
properties were added. The only reference to thread-static, thread-local,
or async-local storage under `Source/Mist` is the emitter naming
`AsyncLocal` for generated C#.

## Declaration probes

I built each declaration in its own library using the standard pipeline.
Exit 0 means both output streams were empty.

| Declaration | Result |
| --- | --- |
| Linear class with both `Drop()` and `Drop(int n)` | Exit 0 |
| Linear class with only `Drop(int n)` | Exit 0 |
| Linear class with only `Drop()` | Exit 0 |
| Linear class with static `Drop(int n)` | Exit 0 |
| `Drop(int n)` extension on `string` | Exit 0 |
| `Drop(int n)` extension on a linear class | Exit 1, `MIST0736` for extending an owned receiver. Renaming it to `Other` gives the same error. |
| Unrestricted class with `Drop(int n)` | Exit 0 |
| Abstract type with a `void Drop(int n);` slot | Exit 0 |

## For the owner

Requirement 2.1 calls `Drop()` a special method name and Requirement 2.3
says it shall accept no parameters. The smallest overload example still
builds as a library with exit 0 and empty stdout and stderr.

```mist
public linear class Item
{
    public void Drop() { }
    public void Drop(int n) { }
}
```

Deleting the first method leaves the same result. Enforcing 2.3 would
require a new declaration diagnostic. That addition is outside this brief.
