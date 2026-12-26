# Probe results for the suspected wrong-output cases

Task MIST-4557. Leads: [`../probe-leads.md`](../probe-leads.md). Compiler built from `2449e4922` with .NET SDK 10.0.113 on macOS arm64. Nothing was fixed.

Of the 23 leads, **17 make a valid program misbehave**: 13 print wrong output and 4 emit C# that does not compile. The control L00 also reproduces.

| Classification | Count | Leads |
|---|---|---|
| Wrong output | 13 (14 with the control) | L01, L02, L03, L05, L06, L08, L11, L13, L16, L19, L20, L21, L22 (and L00) |
| C# compile error | 4 | L14, L15, L17, L23 |
| Runtime failure | 0 | |
| Refused by the compiler | 1 | L09 |
| Correct | 5 | L04, L07, L10, L12, L18 |
| Could not construct | 0 | |

Three leads fail, but not quite as described:

- **L05**: the switch shape in the lead is correct. The same `IsAuto` mistake gives wrong output in a tuple switch.
- **L16**: the predicted `await` in a lambda does not appear. Instead the lifted value is never dropped, even when its `Drop` is not async.
- **L17**: the predicted `await` error appears, but a second C# error in the same line appears without it too.

## Running a probe

From the repository root, with a .NET 10 SDK (a compiler built with SDK 11 emits programs that need a newer runtime):

```bash
dotnet run --project Source/Mist.CLI -- run spikes/backend/probes/L02 --quiet
```

A lead with several shapes has one project per letter. The compiler reports C# errors as `MIST0003`.

## Results

A lead with several programs is classified by its failing program. "Expected" is what the lead's rule or the control line in the same program gives.

| Lead | Program | Expected | Observed | Classification | Cause |
|---|---|---|---|---|---|
| L00 | `L00` | both `read before` | method call `read before`, conversion `read after` | wrong output | `RunsCode` omits a cast with a user operator, so the tuple element is not copied first. |
| L01 | `L01` | the initializer throws before `Bump` runs | `bump ran`, then the throw | wrong output | `IsStable` leaves `default(Counter)` in the call while the later `Bump()` moves ahead of it. |
| L02 | `L02` | `N 1`, as with the property read | `N 0` | wrong output | The getter in the `is` pattern is not seen as an effect, so the inserted clone is taken before it runs. |
| L03 | `L03` | all `read before` | interpolation and `+` give `read after` | wrong output | `RunsCode` does not count the `ToString` that formatting calls, so `n` is not copied. |
| L04 | `L04/a`, `L04/b` | 1 conversion each | 1 conversion each | correct | Both conversions are written into the C# once; only the lead's two shapes were tried. |
| L05 | `L05` | tuple over the abstract type: `read before` | `read after` | wrong output | `RunsCode` skips the abstract `get;` because it is flagged auto; the lead's plain switch reads once and is correct. |
| L06 | `L06` | both `read before` | list pattern `read after` | wrong output | `RunsCode` has no list pattern case, so the `Count` getter's write is missed. |
| L07 | `L07` | handle dropped in both | dropped in both | correct | Emission guards operands with `HeldOperands.Of`, which does not ask `StatementExits`; only a purity check uses the differing answer. |
| L08 | `L08` | both `1` | ref method `1`, ref property `0` | wrong output | `Place` copies the struct a ref property returns into a temporary, and the call changes the temporary. |
| L09 | `L09/a`, `L09/b`, `L09/c` | refused, or the component is passed correctly | `MIST0732`, `MIST0209`, `MIST0253` | refused | Stage 5 refuses an owned struct component, a component passed to `readonly ref`, and a writing receiver. |
| L10 | `L10` | selection behaves as the named variable: `0` ordinary, `1` owned | same | correct | The selection is emitted as a C# location (`ref a : ref b`) for both structs; an ordinary struct's extension receiver is a copy anyway. |
| L11 | `L11` | both `1 then 1` | method `1 then 1`, getter `1 then 0` | wrong output | `WrittenReceivers` ignores getters, so the hosted argument method takes the struct by value. |
| L12 | `L12` | `one`, field `0` in both | same | correct | The emitted switch shares each read in a cell and runs the getter on a copy, for nested and direct patterns. |
| L13 | `L13` | both `1` | method `1`, getter `0` | wrong output | A getter through `?.` is written as plain C# `?.`, which runs it on the copy `Nullable<T>` returns. |
| L14 | `L14/a`, `L14/b` | `L14/b`: `work done`, `end` | C# error on `await t;` | C# compile error | `Nested` skips the `else if` body, so the method is not made async; `L14/a` compiles because its task comes from an async method. |
| L15 | `L15/a`, `L15/b` | `L15/b`: `work 0 done`, `work 1 done`, `end` | C# error on `await t;` | C# compile error | `Nested` has no `for` case; `L15/a` compiles for the same reason as `L14/a`. |
| L16 | `L16/a`, `L16/b` | `read`, `source dropped`, `result 5` | `source dropped` never printed | wrong output | The lift emits no release for the temporary at all, so a linear value leaks. |
| L17 | `L17` | `side work done`, `result 7` | two C# errors | C# compile error | The struct's copy of the default awaits inside a lambda that is not async; the lambda also uses a struct's `this`. |
| L18 | `L18/a`, `L18/b` | `55` and `3`; `1` and `1` | same | correct | No extra copy and no refusal appeared for a borrowed struct parameter or a ref local. |
| L19 | `L19/a`, `L19/b` | `one` in both, one read | `other` after 2 and 3 reads | wrong output | Each arm becomes its own C# `switch`, so the getter runs again for each arm. |
| L20 | `L20/a`, `L20/b` | 0 elements missed; `7` | 1 of 257 missed; `0` | wrong output | `StampInstantiations` stops at 256 closings and at 16 rounds, and the element falls back to all zeros. |
| L21 | `L21/a`, `L21/b`, `L21/c` | `7` everywhere | `L21/c` prints `0` from 5 levels of nesting | wrong output | Deeper closings are not registered; `L21/a` and `L21/b` are correct because the body names the struct and builds the default itself. |
| L22 | `L22/a`, `L22/b`, `L22/c` | `L22/b`: `101` on both | `-1` on the derived struct | wrong output | `KeptDefaults.Refused` drops the kept default for a ref struct; the two async conditions are refused with `MIST0626`. |
| L23 | `L23/a`, `L23/b` | two separate copies | C# error, cannot convert one type to the other | C# compile error | `Identifier` turns `A_B.C` and `A.B_C`, or `'+'` and `'-'`, into one name, so only the first copy is written. |

## Emitted C# for each failing lead

These are the smallest programs reached. Lines are copied from `out/<name>/Program.cs`.

### L00 to L03, L05, L06: order of evaluation

The lead's reasoning is what happened in L00, L01, L02, L03 and L06. In each case the emitter copies an operand first when it sees a later effect, and misses the effect in the failing form.

```csharp
// L01: default(Counter) stays in the call, Bump() moves ahead of it
int __e1 = Bump();
return Keep(Counter.__CreateDefault(), box.Clone(), __e1);

// L02: pattern, then the property read that is handled
return Keep(box.Clone(), box is { Next: 1 });
bool __e1 = box.Next == 1;
return Keep(box.Clone(), __e1);

// L03: ToString call (copied), interpolation and + (not copied)
return ((n is var __e1 ? __e1 : default!), probe.ToString()) switch { ... };
return (n, $"{probe}") switch { ... };
return (n, "" + probe) switch { ... };

// L05: abstract type (not copied), class (copied)
return (n, p is { Next: 5 }) switch { ... };
return ((n is var __e1 ? __e1 : default!), p is { Next: 5 }) switch { ... };

// L06: Count read (copied), list pattern (not copied)
return ((n is var __e1 ? __e1 : default!), bag.Count == 1) switch { ... };
return (n, bag is [7]) switch { ... };
```

- **L01** needs an initializer that a program can observe. Stage 5 refuses one that writes or calls impure code (`MIST0143`), so the probe uses one that throws: an array longer than .NET allows.
- **L02** expects `N 1` because `ArgumentCloneSequencingTests` states that an inserted clone is taken after the calls the program wrote.
- **L03** needs a type whose `ToString` really is called by formatting. A plain Mist class hides `object.ToString` instead of overriding it, so `Probe` extends a .NET class.

### L08, L11, L13: a write that lands on a copy

The lead's reasoning is what happened in all three.

```csharp
// L08: ref method (in place), ref property (copied to __e1)
System.Runtime.CompilerServices.Unsafe.Add(ref byCall.SlotCall(), (byCall.Size switch { _ => 0 })).Grow<Buffer>();
Counter __e1 = byProperty.Slot;
__e1.Grow<Buffer>();

// L11: method passes c by ref, getter passes it by value
public ByMethod(Counter c) : base(__ChainArgument581(ref c), c.N)
public ByGetter(Counter c) : base(__ChainArgument695(c), c.N)

// L13: method keeps the write, getter does not
int? v = (MistOwnership.PresentPayload(ref this.Slot) is { IsEmpty: false } __e1 ? __e1[0].Take() : default(int?));
int? v = this.Slot?.Next;
```

### L14, L15, L17: `await` where C# does not allow it

The lead's reasoning is what happened in L14 and L15. The task must come from `async` on an ordinary method. When it comes from an async method, the enclosing method is emitted as async and the program is correct.

```csharp
// L14/b and L15/b: the method is not async
private static void InElseIf(bool a, bool b)
    System.Threading.Tasks.Task<int> t = System.Threading.Tasks.Task.Run(() => Work());
    ... finally { await t; }

private static void InFor()
    System.Threading.Tasks.Task<int> t = System.Threading.Tasks.Task.Run(() => Work(i));
    ... finally { await t; }

// L17: the default as written on the struct, then as written on the interface
System.Threading.Tasks.Task<int> t = System.Threading.Tasks.Task.Run(() => await Compute());
System.Threading.Tasks.Task<int> t = System.Threading.Tasks.Task.Run(() => Compute());
```

L17 has two causes. The `await` is the lead's. The other error is that a C# lambda in a struct cannot use `this`. A control in which `Compute` holds no task still gives that second error, so fixing the lead alone would not make this program compile.

### L16: the lifted temporary is never dropped

This is not the lead's reasoning. No release is written for `Open()`, so no `await` can appear in the lambda. `L16/b` shows that a `Drop` without `async` is lost too, and that the same call without the lift drops correctly.

```csharp
// lifted
System.Threading.Tasks.Task<int> t = System.Threading.Tasks.Task.Run(() => Open().Read());

// not lifted
return MistOwnership.Taken(__e1 = Open(), ref __e2).Read();
... finally { if (__e2) { __e1.Drop(); } }
```

### L19: one property read per arm

The lead's reasoning is what happened, for both cases it names. Requirement 8, criterion 6 of `specs/switch-expressions/requirements.md` says each property path is read once per switch evaluation. The same class switch without the propagating guard reads once.

```csharp
// L19/a
switch (__e5) { case { Next: 2 }: ... }
switch (__e5) { case { Next: 1 }: ... }

// L19/b
switch (__e3) { case { Next: 1 }: ... var __e4 = Allowed(); ... break; }
switch (__e3) { case { Next: 1 }: ... }
switch (__e3) { case { Next: 2 }: ... }
```

### L20, L21: a declared default replaced by zeros

The lead's reasoning is what happened. No diagnostic is given. Every failing program reads its element through this line, and `MistStamp.Default` has no entry for the type:

```csharp
T[] items = MistStamp.Array(new T[1]);
// in __Stamping.g.cs
MistStamp.Default(typeof(T)) is T stamped ? stamped : default(T);
```

- **L20/a**: 257 structs is the smallest failing count. 256 gave no misses.
- **L20/b**: 16 forwarding generics is the smallest failing chain. 15 prints `7`.
- **L21/c**: `MistStamp.Default` lists `Cell<int>` up to five nested `Cell`s and then returns `null`. That fits the nesting limit of 6 in `DefaultClosings`, which I inferred from the list and did not trace.
- **L21/b** has 1,093 closings and is correct, because the body writes `A<T>.__CreateDefault()` directly.

### L22: the derived struct's answer runs in the base's body

The lead's reasoning is what happened, for one of its three conditions. Changing `Leaf` from `ref struct` to `struct` prints `101`.

```csharp
// in Leaf
public int Go() { return Label(); }
public readonly int Label() { return -1; }
```

### L23: two closings, one copy

The lead's reasoning is what happened, but C# refuses the program, so it never prints wrong output in these shapes.

```csharp
// L23/a
Keep__A_B_C first = new Keep__A_B_C(new A_B.C());
Keep__A_B_C second = new Keep__A_B_C(new A.B_C());

// L23/b
Keep__L23b_Sign___ plus = new Keep__L23b_Sign___(new Sign<Const_Char_0x002b>());
Keep__L23b_Sign___ minus = new Keep__L23b_Sign___(new Sign<Const_Char_0x002d>());
```

## Limits

- Each lead was tried in one to three shapes. "Correct" means those shapes are correct, not that the helpers agree everywhere.
- For L10, I did not trace which rule chose the location form.
- The controls for L17, L20 and L22 (no held task; 256 structs; a chain of 15; a plain struct) were scratch programs and are not on the branch.
