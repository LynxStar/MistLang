# Switch expression binding

The [port requirements](../requirements.md) and [design](../design.md) apply to
the path from `PostfixBinder.BindPostfixSuffix` through `BindSwitch` to the bound
`SwitchExpression`. The behavior is fixed by
[switch expressions](../../switch-expressions/requirements.md) requirements 2 to 5,
8 and 9. [Result pattern selection](result-pattern-selection.md) still decides which
arms test a payload and [common type](common-type.md) still decides agreement.

| Source responsibility | Mist contract and evaluation |
| --- | --- |
| BindSwitch, no arms | `SwitchBinding.Bind(node, scrutinee, ISwitchSteps, ITypeReading): IFailureValue`. Report once on the switch suffix, then return a childless error on the same node. Nothing else is asked. |
| BindSwitch, arm list and projection | Collect arm nodes and patterns in source order. Ask for the payload map first. Without one, ask once for the projected scrutinee. With one, keep the original scrutinee and read its Result shape once. |
| BindArm | `EnterArm` and `LeaveArm` bracket each arm, so its bindings reach its guard and result only. An arm whose pattern cannot bind still leaves its scope, then the whole switch is unresolved and no later arm is bound. |
| BindArmParts, pattern | A payload arm tests the payload type under the whole Result and wraps the bound pattern through Value. Every other arm tests the scrutinee's own type under the Result a projected Value was read from. Both pass on whether the scrutinee already failed. |
| BindArmParts, guard and result | `ArmTarget` carries the target type, its failure and its tuple elements. The guard gets an empty one and then the condition conversion. The result gets the enclosing one unchanged. |
| CommonArmType | Only without a target type. `CommonTypeDecision.Infer` and, when it finds none, `Disagreement` read one shared context. Report the first disagreeing pair on the switch suffix. |
| Result assembly | No result type, or every result already reported, wraps the unconverted switch in an error. Otherwise convert each result in source order. |

There are no source out parameters, yield methods or record copies. The LINQ
iterators over arms were exhausted before the method returned and are now direct
loops. `BoundArm` and `ArmTarget` are readonly values with no structural key. The
switch borrows syntax, model entities and the context for one call. Syntax, types,
locals, patterns and bound expressions keep their identity. The finished model holds
one `SwitchArm` list that is never mutated after construction. As before, an
exception leaves the arm scope in place, while target frames are restored.

## Bridges

* Remove `SwitchBinding.ProgramModelSeed.cs` when the default compiler bootstraps
  from Mist.
* Remove `SwitchSteps` in `PostfixBinder.Switch.cs` when Mist can call the pattern,
  condition and expression binders, the conversions and the diagnostic bag, and can
  construct the bound nodes. Until then C# owns the mutable context and its target
  frames. Mist decides when to enter a scope and which target each part sees.
* Remove `IArmPattern` when bound patterns have a contract of their own. `Pattern`
  implements it so that an arm can hold its pattern without a wrapper object.
* `ResultShape` is turned back into `ResultTypes` at the boundary until the pattern
  binder reads the shape.

## Allocation and proof

A Debug build on macOS arm64 with .NET 10 bound pre-parsed syntax through
`PostfixBinder.BindPostfix`, 2,000 warm-up calls and then 10,000 calls measured with
`GC.GetAllocatedBytesForCurrentThread`. Bytes per call include the scrutinee, the arms
and every bound node. The base is `4c51e1986`. `r` is a `Result<int, string>`.

| Input | C# base | Seed twin | Mist-backed base | Mist helper |
| --- | ---: | ---: | ---: | ---: |
| `n switch { _ => n }` | 2,152 | 2,400 | 2,224 | 2,472 |
| `n switch { 1 => n, 2 => n, _ => n }` | 5,192 | 5,440 | 5,200 | 5,448 |
| `n switch { int i when i > 0 => i, _ => n }` | 8,640 | 8,888 | 10,528 | 10,776 |
| `r switch { int i => i, _ => n }` | 6,264 | 6,592 | 6,408 | 6,736 |
| `r switch { int i => i, var rest => n }` | 6,920 | 7,200 | 7,064 | 7,344 |
| `n switch { }` | 2,230 | 2,238 | 2,374 | 2,382 |
| `n switch { 1 => s, _ => n }` | 27,390 | 27,582 | 29,006 | 29,198 |

The added cost is 192 to 328 bytes for a switch with arms, for the steps object, the
arm lists and the Result conversions. It does not grow between one arm and three.

`SwitchBindingDecisionTests` carries a tier on each test. At Tier 1 it checks the
selected assembly and, for a switch with a target type, the order of every step, the
target each part receives and the choice between conversion and error. At Tier 2 it
checks an untargeted switch through the real common type decision and a mixed switch
through the real Result recognition.
`SwitchBindingContextTests` checks the restored context, retained failures, guard and
result targets and a failed Result scrutinee at Tier 2. It passes unchanged on the C#
base. The existing switch, Result pattern, common type and flags tests exercise the
same path on both builds.
