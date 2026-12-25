# Generic disciplines and borrow contracts

[Requirements](requirements.md) defines the language contract. The implementation uses
the [ownership state table](../ownership-v3/requirements.md#requirement-21-how-a-use-is-judged)
for every container operation. [Array](array-contract.md) supplies indexed storage.
[UserList](../../samples/QualifiedArrayStorage/UserList.mist) is ordinary Mist.

## Projecting a storage contract

```mist
public @discipline class UserBox<@discipline T>
{
    private T value;

    public UserBox(T value) with @discipline(value)
    {
        this.value = value;
    }
}
```

One annotated slot supplies the discipline of the whole class. Its qualification follows
the argument through substitution, including through an optional. Plain `T` retains this
information. Individual lenders are properties of values flowing through the program.

The compiler checks the declaration under every admitted storage mode. It keeps the
field and its projected owner correlated in each check. Independently constrained
parameters still vary independently. A method with an additional condition only needs
to hold where that condition is satisfied. These checks apply even if the current
program happens to construct a single closing. Each projection has its own nested
declarations. A nested enumerator resolves the enclosing parameter and members
through the scope of the projection that declares it.

| Storage in the list | Effect of Add | Effect of ending storage |
|---|---|---|
| Owned linear | Move the input | Drop each remaining item once |
| Owned affine | Move the input | At most one Drop per item |
| Owned without a discipline | Move the input | Follow the type's cleanup contract |
| Borrowed | Suspend the lender's access | Release the exclusive loan |
| Frozen | Permit compatible reads and freezes | Release this freeze |
| Readonly ref | Preserve live reads and permit owner mutation | Release this view |
| Plain relevant | Store another alias | Perform the reference's idempotent Drop |
| Ordinary copyable | Use normal value semantics | Follow ordinary cleanup |

The lease rows require a lendable referent and sufficient lifetime. A plain relevant
class remains aliasable. Its aliases do not gain exclusive access through the list.
An affine shell can retain a loan of a linear page because the page's owner still
performs its Drop. It cannot take over the page's linear obligation. The full
[containment relation](../substructural-field-discipline/requirements.md) also checks
fields independent of the projected parameter, optional storage and array elements.

## Calls and results

- The parameter declares what can be supplied. `with borrowed` sets the receiver's
  access during the call. Receiver inference can supply this access.
- A capture clause defines what the receiver can keep. `with frozen(x)` retains a
  freeze. `with @discipline(x)` applies the projected mode. The effect of an owning
  capture is a move, including when the receiver itself is borrowed.
- A return annotated `borrow(x)` carries the named parameter's loan. Returning
  the parameter or a borrowed alias forwards the whole loan. Returning an owned
  holder preserves its ownership and its dependency on the parameter.
- A helper that relies on empty storage publishes the entry observation in a
  `where` clause. Callers prove that observation independently of the body.

The model records parameter captures, return dependencies, storage preconditions
and member constraints in the declaration. Applicability and public-slot checks use
those facts after substitution. A caller cannot acquire a stronger guarantee by
converting the method to a function value that forgets its effects.

## Conditional members

`public T? RemoveFirst() with borrowed where T : owned` is available when the list
owns the element. `T` in this condition denotes the qualified slot. Thus an owning
closing over a linear page can extract it, and a borrowed closing over the same page
cannot. The method uses a mutable receiver loan. After the call the caller still
owns the list.

A by-value indexer returning the projected parameter `T` or its optional `T?`
requires the same proof as a read of the array element. The result type supplies
the condition. It needs no additional syntax. In a projection that can store
either a copyable owned value or a move-only value, check the getter under the
copy assumption for that parameter alone. Resolve each use against the actual
argument, including through a constructed base. A generic caller that knows only
`where T : owned` cannot assume the value can be copied. A reference result,
a write and a read of an unrelated field receive no such permission.

An explicit `where T : owned` on the class leaves no ordinary storage to select, so the
class is owned in every storage mode it admits. `Box<int>` and `Box<owned int>` then
name the same owned type. The bound proves ownership and not copying, so its getters
follow the same rule.

The same condition applies to a method, a listed abstract and a nested type that need the
element by value (Requirement 15.6 to 15.9). The members concerned are found once from
the declaration of the class. A borrowed, frozen, readonly ref, affine or linear
projection omits them. The projection that owns its element without a discipline checks
them with `T` standing for a copyable value, and each use proves the copy at its own
closing. No caller loses a member it could use before, because each of these forms was
already refused when the borrowed projection was checked.

Apply existing overload ranking to applicable candidates. If two candidates tie,
the call remains ambiguous. A result type never breaks the tie. Inside open generic
code the proof uses the facts visible there, and a later instantiation preserves
the chosen member. An implementation must accept all calls allowed by its public
slot, including the slot's receiver access and capture effects.

## Preserving lender bounds

A retained grant records the lender, the access tier and the holder whose lifetime
bounds it. A capture into a local owner must fit every lender's guarantee. A loan of
a local cannot be stored in a caller-owned container that might outlive the method.
An owning argument may move there if the destination supports its obligations and
every dependency already inside it.

Moves carry all grants to the new holder, including moves into an owning array,
constructor or another projected container. The previous holder no longer releases
them. A consuming Drop releases the holder's grants after cleanup. Ending a
dependent loan restores its immediate lender. Other grants remain in effect.

To check `borrow(x)`, trace the returned borrower or the holder's retained lender
back to `x`. Each intermediate link must be a definite, active reborrow of the
whole value. A task can suspend access until it ends without itself being a
reborrow. The checker keeps each immediate lender suspended during the walk.
For a holder, it also checks every possible retained lender against the contract.
At the call, the result depends on the caller's actual argument.

Flow joins keep every possible restriction, while a specific promised dependency
requires proof on every incoming path. If an owned result could contain a retained
input, keep that restriction through both the receiver and the result. For example,
after removing a list of borrowed pages from an owning outer list, ending the outer
list alone cannot restore access to a page. This rule supplies a lifetime bound
without claiming which item occupied a given index.

For [intrinsic Array exchanges](array-contract.md#indexed-lease-provenance), the
checker can attach a known index to the holder of a retained grant. A successful
`=:` transfers the grant to the displaced borrower's binding. Both direct and
displaced loans then use the same ancestry check. When mutation makes positions
unknown, the grants stay with the array and the per-index proofs expire.

## Compiler responsibilities

| Layer | Responsibility |
|---|---|
| Grammar and pretty printer | Preserve qualifications on individual alternatives, projection, capture, named results and explicit storage conditions |
| Program model | Resolve projected types, substitute dependent arguments and retain the selected member's contracts |
| Stage 5 | Judge containment, simultaneous uses, lifetime bounds, storage facts and restoration of the original field |
| C# lowering | Relocate storage once, dispatch cleanup on the active alternative and omit moved or leased payloads |

The emitted representation may erase a qualification only after checking. A runtime
test against that representation cannot establish a missing ownership or loan proof.
