# Slice: what a write to a local invalidates

MIST-4896, under [the requirements](../requirements.md) and [the design](../design.md).

**Path.** It starts where the binder learns that a local was narrowed, aliased, rebound, lent or written. It decides which
storage a name stands for, which other names share it, and which narrowings end in which body. It ends where a later read
asks what a local is narrowed to.

Declaring and finding locals and local functions, and choosing when a trial's state reaches its parent, are not on it.

## Mapping

A *name* is a `LocalVariable`. That class is C# and internal, so the slice declares an empty `abstract IAliasName`, which
`LocalVariable` implements, and only compares names. Mist cannot key a dictionary by `object`, which it reads as `unknown`.
"Borrowed" has the meaning the design gives it. The first column names what `BodyScope` and its `State` held in C#.

| C# helper | Form | Mist contract | Ownership and lifetime | Identity and equality | Errors | Evaluation and allocation |
|---|---|---|---|---|---|---|
| `State.Aliases`, `Rebound`, `Narrowed`, `Forgotten` | four collections | `class AliasFacts`, one for each body state | The body state owns it; names and types are borrowed | Names by reference, through the slice's own `NameIdentity`, since Mist does not pass `ReferenceEqualityComparer` as a comparer of names. A rebinding is a pair of names, equal when both are the same objects | None | The same four collections, in one more object |
| `new State(source)`, its four copies | copy constructor | `AliasFacts Copy()` | New collections over the same names. Neither side sees the other's later writes | New identity | None | Eager, as before |
| `Forgotten.UnionWith`, `Rebound.UnionWith` in `Changes.Apply` | set union | `void AbsorbNested(AliasFacts nested)` | Keeps the names, not the nested facts | By reference | None. Aliases and narrowings of the nested body stay in it | As before |
| `(LocalVariable Root, bool Whole)` | value tuple | `readonly struct AliasTarget`: `Root`, `Whole` | Root is borrowed | Not compared as a whole | None | No allocation |
| The walk over `Scope.Parent` that keeps bodies | loop over C# scopes | `abstract IAliasBody`: `Enclosing`, `Facts`, `Changing` | The scope implements it. The slice never stores a body | Not compared | `Enclosing` is absent at the outermost body | `Facts` reads. `Changing` makes a trial's own copy on its first write |
| `Resolve(scope, local)` | value tuple result | `AliasTarget Resolve(IAliasBody? body, IAliasName name)`, private | Result borrows | Nearest body that aliases the name wins | A name no body aliases is the whole of itself | No allocation |
| `Aliases(scope)` | iterator | None. Each caller walks the bodies and their aliases in place | | Innermost body first, then the order written | | Lazy, as before, without the iterator object |
| `Aliases(scope).ToList()` and the list of rebindings | materialized list | `List<(IAliasName, IAliasName)>` of links, private to `Sharing` | Lives for one call | | | One list, filled only when a body in reach has a rebinding |
| `Sharing(scope, local)` | list result | `HashSet<IAliasName> Sharing(IAliasBody? body, IAliasName name)`, private | Caller owns it | Each name once, by reference, in the order found | At least the root or the name itself | Eager. One set per call instead of a set and a list |
| `Narrow(local, type)` | method | `void Narrow(IAliasBody body, IAliasName name, IMistType? to)` | Stores the type | | An absent type ends the narrowing of every sharing name, in this body only | As before |
| `Alias(alias, root, whole)` | method | `void Alias(IAliasBody body, IAliasName alias, IAliasName root, bool whole)` | Stores the resolved root | An alias of a partial alias is partial | | As before |
| `Rebind(scope, alias, source)` | method | `void Rebind(IAliasBody? body, IAliasName alias, IAliasName? source)` | Stores the pair in every body in reach | | Without a source only the alias is forgotten | As before |
| `Forget(scope, local)`, `ForgetInside(scope, holder)`, `ForgetOne` | methods | `void Forget(IAliasBody? body, IAliasName name)`, `void ForgetInside(IAliasBody? body, IAliasName holder)` | | | | `ForgetInside` writes while it walks, as before. A write never changes the aliases it walks: a trial's first write replaces the facts and leaves the old ones alone |
| `NarrowedIn(scope, local)` | nullable result | `IMistType? NarrowedIn(IAliasBody? body, IAliasName name)` | Result is borrowed | The entity that was stored | Absent for both a name never narrowed and one whose narrowing ended; an ended one hides an outer narrowing | No allocation |
| `Settle()` | method | `void AliasFacts.Settle()` | | | | As before |

No `out` parameter and no record is declared on this path. `Dictionary.TryGetValue` stays a CLR call, and its miss
resets the variable, so `Resolve` keeps its default answer in another one.

The methods are static members of `BodyAliases`. `BodyScope` keeps every signature its callers use.

## A trial

`BodyScope.Changes` stays C#, because it also carries declarations. A trial reads its parent's `AliasFacts` through `Facts`
until its first write, when `Changing` gives it a `Copy`. An abandoned trial drops its copies. An applied one replaces the
parent's state, or hands over its forgotten names and rebindings with `AbsorbNested` when it is a nested body.

## Cost

Measured on an Apple arm64 machine with .NET 10. The harness and the compiler assemblies are both Debug builds, the best of
three rounds of 300,000 calls after warm-up. Three nested bodies, with four aliases of one local in the outermost.

| Operation | Before | Seed twin | In Mist |
|---|---|---|---|
| `Forget` of the aliased local | 474 ns, 648 B | 430 ns, 400 B | 509 ns, 424 B |
| The same with one rebinding | 886 ns, 1,048 B | 1,009 ns, 640 B | 1,010 ns, 664 B |
| `Forget` of a local without aliases | 258 ns, 424 B | 211 ns, 208 B | 217 ns, 232 B |
| `ForgetInside` | 225 ns, 152 B | 203 ns, 0 B | 215 ns, 0 B |
| `NarrowedIn`, never narrowed | 24 ns, 0 B | 46 ns, 0 B | 54 ns, 0 B |
| A trial with one write | 177 ns, 1,296 B | 192 ns, 1,320 B | 223 ns, 1,392 B |
| A new body | 93 ns, 656 B | 65 ns, 680 B | 108 ns, 752 B |

The materialized links are one pair for each rebinding and alias in reach. They cost nothing in a body without a
`ref` rebinding.

## The bridge

| File | Role | Removed when |
|---|---|---|
| `Model/Scopes/BodyAliases.ProgramModelSeed.cs` | Seed twin for the default build | The default build starts from a Mist compiler |
| `Model/Scopes/BodyScope.cs`, its `IAliasBody` members and the methods that call `BodyAliases` | Skips scopes that are not bodies, and keeps the API the binder calls | `Scope` and its bodies are Mist's |
| `IAliasName` on `LocalVariable` | Lets the slice hold a local it cannot name | `LocalVariable` is Mist's |

## Proof

| Claim | Where |
|---|---|
| Whole and partial aliases, rebinding, shadowing, identity, and what stays narrowed | `BodyAliasesTests` and `BodyScopeForgetTests`, Tier 1 |
| An abandoned trial changes nothing in its parent, and an applied one does | `BodyAliasesTests`, Tier 1; `BindingAttemptTests`, Tier 2 |
| The binder ends narrowings at lends, rebinds and loops | `RefArgumentNarrowingBindingTests`, `RefRebindBindingTests`, Tier 2 |
| The selected assembly supplies the facts `BodyScope` reads | `BodyAliasesTests`, Tier 1 |
| Everything else is unchanged | The full suite on both builds |
