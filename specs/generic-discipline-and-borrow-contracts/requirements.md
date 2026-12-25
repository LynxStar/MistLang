# Generic Discipline and Borrow Contracts

## Scope

This contract covers qualified generic fields, intrinsic arrays and containers built in Mist.
The [design](design.md) connects the rules to the compiler. The [examples](examples.md)
use the [running UserList](../../samples/QualifiedArrayStorage/UserList.mist).
The standard library and user code have the same storage rules.

A class declares one projection, as in `public @discipline class UserBox<@discipline T>`.
The slot determines the class's total discipline and supplies the qualification of stored
`T`. A field is written `T value`. A member declares capture with `with @discipline(value)`.
The receiver can use inferred access, or specify its tier separately with `with borrowed`.
A return annotation such as `borrow(value)` declares a dependency on a named input.

## Relationship to existing specifications

- [Ownership v3](../ownership-v3/requirements.md) supplies receiver access, the state
  transitions and the exchange operators. This contract describes the storage locations
  and lender relationships to which those rules apply.
- [Drop semantics](../drop-semantics/requirements.md) and
  [field discipline](../substructural-field-discipline/requirements.md) govern cleanup
  and declaration-level containment, including all closings admitted by a constraint.
- [Generic constraints](../generic-constraints/requirements.md) supply the proof rules
  for ordinary parameters. Requirement 15 applies them to individual members.
- [Runtime dependent values](../runtime-dependent-values/requirements.md) supplies
  captured argument identity, bounds and dependent member signatures. A value may be
  known only at runtime if its required relations are proven at compile time.

## Terminology

- **Owner:** The holder responsible for an owned value and its discipline obligation.
- **Lender:** The owner or borrower granting a loan. A borrower can lend onward without
  becoming the original owner.
- **Lease holder:** A binding or container retaining a loan. Holding a lease does not confer
  ownership of its referent.
- **Retained loan:** A loan that survives the operation receiving it and remains associated
  with a holder identified by the operation's contract.
- **Dependent reborrow:** A loan granted through another loan. Ending it restores its
  immediate lender's access. Upstream restrictions remain while their loans survive.
- **Shell:** The container instance, distinguished from its stored values and their owners.
- **Discipline:** The permitted and required Drop counts of a value.
- **Unknown qualifier:** A qualifier not concretely known in the open generic body. It is
  distinct from a concrete unrestricted or undisciplined choice.

## Requirement 1: Discipline and owning containment

1. Affine permits zero or one Drop, linear requires exactly one, and relevant permits one or
   more. Relevant intentionally permits repeated Drops.
2. Owning containment SHALL preserve the stored value's discipline. The containing type's
   discipline must be compatible with that obligation.
3. For owning storage, the container's Drop count must satisfy the owned value's discipline.

   | Stored value's discipline | Unrestricted container | Affine container | Linear container | Relevant container |
   |---|---|---|---|---|
   | Unrestricted | Valid | Valid | Valid | Valid |
   | Affine | Invalid | Valid | Valid | Invalid |
   | Linear | Invalid | Invalid | Valid | Invalid |
   | Relevant | Invalid | Invalid | Valid | Valid |

   Each cell answers only the Drop-count question. The field must also satisfy the
   ownership rules. For example, a linear container drops once, but a mutable relevant
   class is aliasable and cannot be an owned field of that container.

4. An affine container MAY retain a `borrowed`, `frozen`, or `readonly ref` lease of a
   linear value for the lifetime guaranteed by its lender. Each lease retains its own
   access restrictions. Ending retention releases the lease even if the affine container
   skips Drop. The original owner still owes exactly one Drop. Moving the same value
   into an owning slot of that affine container SHALL fail
   because the container may skip Drop. A linear owner MAY own an affine field because
   dropping it once is within the field's zero-or-one allowance.
5. These relations SHALL NOT authorize duplicated ownership, lost obligations, or invalid
   lifetime conversions. The container's label alone does not prove its cleanup handles
   every occupied field or slot correctly.
6. V1 preserves the existing rules for an unrestricted type that declares Drop. Merely
   having that method SHALL NOT reinterpret the type as affine, linear, or relevant.
7. The container's discipline is total: it governs the containing type as a whole. Every
   stored value must be compatible with that discipline. Compatibility does not require
   every stored value to have the identical discipline. The directional table still applies.
8. A generic discipline projected from a type-argument slot must obey the same containment
   rule. Naming that projection does not by itself establish which operations are valid
   inside the open generic body. Requirement 2.9 governs those operations: use the declared
   relationships and prove the operation for every admitted assignment.
9. A field is contained by `this`. The container supplies its containment lifetime and
   discipline contract. The generic field `T value` SHALL NOT require repetition of
   `@discipline` or a separate ownership binding merely to restate that contract. The
   field's actual type and retained dependencies must still be checked for compatibility;
   containment does not erase them or extend a borrowed referent's lifetime.
10. For a generic owning field, apply the ordinary containment relation to every
    assignment of qualified types that satisfies the declared constraints and projections.
    Preserve correlations between the container and the field. With a fixed affine or
    relevant container, its matching constraint on `T` is insufficient because it admits
    linear values. With a projected container discipline, check the actual container
    discipline and field discipline together for each permitted assignment. See
    [generic field containment](../substructural-field-discipline/requirements.md#requirement-4-generic-field-containment-validation).

## Requirement 2: Generic meaning and ordinary field access

1. A constraint such as `where T : affine` describes what `T` can be. The open body SHALL
   reason from the declared facts about `T` and declared qualifier relationships.
2. A constraint on `T` SHALL NOT independently grant permission for an enclosing type to own
   a field of `T`. The field's discipline must be compatible with the enclosing owner's.
3. Ordinary access to an affine field through `this` grants at most borrowed access.
   Its owner remains `this`.
4. A read SHALL NOT independently move or Drop an owned field. An exchange must
   preserve the obligations of both locations. Exchanging an owned element uses
   Requirement 7.6. Returning a forwarded field lease uses Requirement 10.
5. A plain relevant class is aliasable. For `UserList<Ticket>` where `Ticket` is relevant,
   `Add(ticket)` stores a shared reference. Caller aliases remain usable, including for mutation
   while the list holds the Ticket. Dropping the list invokes the Ticket's idempotent Drop for
   each occupied slot. Every caller local still incurs its own scope-exit Drop.
6. An unknown qualifier SHALL NOT be treated as an unrestricted default. Naming the
   underlying type SHALL NOT itself strip a value's obligations or loan dependencies.
7. Ownership-qualified type arguments SHALL retain meaningful distinctions in the generic
   type system. The same nominal type supplied as owned or borrowed must be distinguishable.
8. Closings SHALL be checked against the public generic contract. Bare `T` SHALL preserve
   the complete qualified argument through fields, parameters, optionals, and substitution.
   The `@discipline` binding names that qualification. It SHALL NOT erase it from `T` or
   require field-by-field reconstruction. Existing constraint satisfaction is unchanged.
   Forwarding a whole input under a returned-loan annotation grants borrowed access. It does not transfer
   the lender's stored owning qualification to the result. The referent's discipline and
   its owner's obligations remain intact.
9. A member body SHALL be valid for every argument admitted by the enclosing type's
   contract and the member's declared constraints. [Conditional members](#requirement-15-conditional-members-and-public-slots)
   let a member constrain an enclosing type parameter for that member's calls and body.
   `RemoveFirst` with `where T : owned` requires proof that the qualified argument is
   owned. The storage contract then establishes that the list owns the element.

## Requirement 3: Shell ownership and payload access

1. An owned shell MAY hold borrowed payloads without owning their referents.
2. Shell ownership, shell discipline, stored-element ownership, and receiver access SHALL
   be treated as distinct facts.
3. Exclusively borrowing a shell SHALL NOT erase aliases that already exist to a shared
   payload or create exclusive payload access from those aliases.
4. Frozen or live/read-only access SHALL NOT be silently upgraded to mutable exclusive
   access. V1 uses the existing ownership state table and receiver-tier rules for every
   supported qualification. A generic closing introduces no additional access conversion.
5. A borrowing container SHALL return affine or linear payload leases without dropping
   those referents or discharging their owners' Drop obligations.
6. Receiver access required by a capturing method and the mode of its retained input are
   independent. Retaining a frozen input does not require a frozen receiver. An insertion
   operation must have the receiver permission needed to mutate its storage while preserving
   the input's frozen restrictions. Ownership of the container does not imply ownership of
   those referents. `with borrowed` states the receiver access. A separate mode-bearing
   clause such as `with frozen(value)` states the retained input's mode.
7. A mode-bearing capture such as `with frozen(x)` declares the intended
   mode of the captured lease. It SHALL NOT be interpreted merely as a conversion of `x`
   or as a repetition of its parameter qualifier. Incoming permissions, receiver access,
   and captured-lease mode are distinct facts. The implementation must justify the capture
   and preserve required dependencies. Forming the lease must satisfy the existing
   lending permissions and lender bounds. The clause does not authorize an access upgrade.
8. The generic capture form is `with @discipline(variable)`, reusing the binding declared
   at the generic type-argument slot. It declares capture into `this` under the bound
   qualification, independently of receiver permission. The body must establish that the
   input and container support the capture. This form does not repeat qualifiers on the
   field or require a second ownership binding. The checker SHALL verify the declared
   capture in the body and apply its qualified transfer and dependencies at each call.
9. For an unconstrained `@discipline` slot with an undisciplined argument, the bare
   argument SHALL project ordinary storage for a Copyable_Value and owned storage
   for an Owned_Value. Explicit `owned` on an Owned_Type SHALL select owned storage
   even for a copyable value. `UserList<int>` is ordinary. `UserList<owned int>` and
   `UserList<owned Engine>` are owned when `Engine` is an owned class. The two integer
   list types are distinct. The existing field rules apply to each closed list type.
   Storing a copyable value in an owned list leaves the value copyable.
10. Ordinary storage includes ordinary function values and nested ordinary containers.
    An optional, union or tuple projects ordinary storage only when every constituent
    supports ordinary storage. A constituent carrying ownership, a retained lease or a
    discipline SHALL NOT lose that obligation through the composite. In an ordinary
    generic body, an unconstrained `T` selects the ordinary projection of `UserList<T>`.
    Substitution SHALL preserve that contract. A closing that would require another
    projection must fail the existing ownership or discipline checks.

## Requirement 4: Returned exclusive borrows

1. A public receiver/lender dependency contract MAY permit a returned borrow of a whole
   value, or a returned holder retaining input loans, when provenance and restrictions
   are preserved beyond the callee's frame. This does not authorize array-part borrowing.
2. V1 SHALL NOT form or export a loan of an array element. This includes getters,
   indexers, iterators, and returning a stored loan as an array-element loan. Keeping the
   whole array unavailable would not make such an operation part of v1.
3. An origin annotation alone is insufficient: a permitted returned loan must keep the
   required restrictions on its lender active after the call. The lender SHALL remain
   unavailable under the existing LentRef rules until that loan and its dependents end.
4. Dependency tracking SHALL survive bindings, holder movement, reborrows, forwarding,
   and control-flow joins. Access SHALL NOT be restored while a dependent loan needs it.
5. Receiver access during a call and retention by its result are separate contracts.
   `with borrowed` by itself SHALL NOT mark a result borrowed or transfer ownership of it.
   The lender name in a return claim identifies a dependency, not a second return value.
6. Whole-array lending, direct capture of input loans into array storage, in-place
   rearrangement and cleanup, and extraction of owned elements SHALL continue to use
   their existing contracts. None requires an array-element loan to be exposed to user code.
7. Observing indexed storage with an `is void` test SHALL NOT export a loan. Copying an
   indexed value requires the ordinary copying permissions for its full qualification
   and dependencies. The compiler SHALL NOT substitute an element loan when copying is
   forbidden. Writing and exchanging storage remain subject to their independent checks.
8. A container getter that reads an entry by value and leaves that entry in place
   SHALL require proof that the caller can receive a copy or a permitted alias.
   The container's ownership alone supplies no such proof. An explicitly owned
   integer remains copyable. A plain relevant reference can be aliased, with each
   alias retaining its own Drop obligation. An owned linear page requires a move
   and a retained lease cannot be exported. For an optional, union or tuple the
   read must be valid for every constituent. Enumeration that yields the stored
   value must meet the same condition.

## Requirement 5: Retention suspends the lender and release restores it

1. Once a container retains an exclusive loan from `value`, direct use of `value` SHALL be
   rejected while that loan is outstanding.
2. When that container's lifetime ends and its retained loan is released, `value` SHALL
   become usable again, provided no dependent loan still requires the restriction.
3. The restored `value` MAY lend again. Handing a lease to the container does not permanently
   consume the lender's binding.
4. A generic container SHALL expose retained capture through its bound qualification and
   `with @discipline(value)` contract. Retention SHALL remain visible at a call boundary.
5. The holder's containment lifetime sets the latest release point for a stored lease. The
   holder MAY release the lease earlier by ending its retention and all dependent access.
6. Across a call boundary, the caller SHALL treat a stored lease as potentially outstanding
   until its established release point unless the call contract proves earlier release.
   An in-place cleanup can release a lease internally while the caller still relies on the
   original bound.
7. A borrower MAY re-lend to another holder when it proves that holder's retention ends
   within the available lender guarantee. A borrowed method parameter can supply that
   guarantee for a local container whose retention ends before the method returns. The
   checker SHALL combine the called method's public capture contract with the caller's
   local lifetime proof.
8. The checker SHALL reject a borrowed capture at compile time when the call site lacks a
   proof that the retained lease ends within its lender guarantee. The diagnostic SHALL
   identify the failing capture at the call. A receiver borrowed from the caller can retain
   its contents after the receiver parameter's loan ends.
9. A borrowed local SHALL be initialized at its declaration with a live loan whose lender
   the checker can account for. The checker SHALL reject an uninitialized borrowed local.

For example, a method can lend a borrowed parameter to a local list that ends before
the parameter is due back. After `list.Add(page)`, use of `page` in that block fails.
After the list ends, `page` is usable again. A caller-owned list passed to that method
may outlive its frame, so a local owner cannot supply a retained borrow to that list.

## Requirement 6: Carrying a parameter's loan into a returned holder

```mist
public static borrow(input) UserList<borrowed Page> Collect(borrowed Page input)
{
    owned var list = new UserList<borrowed Page>();
    list.Add(input);
    return list;
}
```

1. `borrow(value)` SHALL express that the result carries the loan dependency associated
   with `value`. The newly created shell can itself be owned while retaining borrowed data.
2. `Add(T value) with @discipline(value)` separates mutable receiver access
   from capture of the qualified input into that receiver. A borrowing closing retains
   the input loan under its existing lender bounds.
3. Returning the container SHALL carry its retained loan into the result. Ending the
   callee's local binding or parameter frame SHALL NOT release a loan the result still holds.
4. At a call, the compiler SHALL substitute the actual argument's provenance for the formal
   dependency. That includes upstream receiver loans when the argument is itself borrowed.
5. Moving the result SHALL preserve its dependencies and bounds. The moved-from holder
   SHALL NOT release loans that moved with it.
6. A holder SHALL NOT escape beyond the guarantees of its retained loans. A move must
   preserve and satisfy every retained dependency at its destination. Owning the shell
   does not independently prove that the move is bounded.
7. Multiple retained inputs impose all their lifetime bounds: the holder's usable lifetime
   must fit their intersection. The bounds need not be identical.
8. When an owned result can carry retained inputs, all possible lenders SHALL remain
   restricted through the result as well as the original holder. This conservative bound
   cannot prove that the result carries any particular named lender.
9. The same ancestry proof SHALL apply to a returned whole loan and to a loan in
   a returned holder. An available borrowed local MAY stand for the named input
   through a chain of active, exclusive whole-value reborrows proven on every
   path to the return. A holder must carry a proven loan of the named input and
   every loan it takes out of the method must satisfy the return contract.
   A loan of another parameter or a method-local owner SHALL fail this check.

## Requirement 7: Accountable lease destinations

1. A lease SHALL NOT go somewhere its lender/owner cannot account for it.
2. Crossing a storage or call boundary SHALL preserve the loan's provenance, restrictions,
   and responsibility for release. Merely proving that the referent remains alive is
   insufficient to establish exclusive access.
3. Caller reasoning SHALL use public contracts and local flow. The implementation must
   establish that its actual retention and result provenance honor those contracts.
4. A use SHALL NOT erase a borrow dependency into ordinary shared storage and later restore
   the lender while an untracked alias can still use that borrow.
5. Ending a dependent reborrow SHALL restore the immediate lender, not prematurely restore
   an upstream owner whose retained loan remains active.
6. Extracting an owned element with `=:` or `:=` applies the ownership v3 exchange
   rules to its source slot. The qualified storage contract proves the container owns the
   element. A mutable receiver borrow supplies exclusive access to move that element
   and leave valid storage behind. Forwarding a lease under a declared capture,
   including the early return in Requirement 10, preserves the original ownership and
   lender dependency.
7. Rearranging entries under the same `this` SHALL use the ordinary `:=:` operator.
   Both destinations must accept the incoming qualification and its lifetime bounds.
   A swap of owned values requires distinct, live, writable owning slots.
8. A replacement (`=:`) of an exclusive borrowed reference in an intrinsic array MAY
   transfer the displaced loan to a borrowed local when the same slot has a definite,
   unique lender on every incoming path. The binding SHALL preserve that loan's ancestry
   and deadline. A named return still requires the proof in Requirement 4. A plain
   indexed read SHALL NOT transfer a loan.
9. Rearrangement MAY cross backing arrays when both are provably storage under the same
   responsible `this` and the operation preserves that holder's containment responsibilities
   and retained dependencies. The checker must establish and preserve this common holder
   through the storage paths and public call contracts. Equal lexical end points alone
   do not prove common containment. Access and compatible-storage checks still apply.
10. A mutable borrow of a container MAY end its retention of an element lease during in-place
    cleanup, provided no dependent access remains. The operation ends that lease within the
    existing containment bound. Caller access follows Requirement 5.
11. A mutable borrow of the array SHALL invalidate its slot identities while preserving
    restrictions on all possible lenders. A frozen borrow SHALL preserve the identities.
    A proven swap SHALL exchange the identities, and an ownership move SHALL transfer
    them with the array. A write at an unknown index SHALL invalidate all identities
    it may affect. A subsequent known replacement MAY establish a new identity for
    that slot. See [Indexed lease provenance](array-contract.md#indexed-lease-provenance).

## Requirement 8: Compiler-managed release and Drop are separate

1. Retained-lease release SHALL be managed by the compiler independently of user Drop.
2. A holder need not be linear merely to release its retained loans.
3. At holder/loan lifetime end, release SHALL respect the dependency chain. Dependent
   borrowers must no longer require the loan being released.
4. Cleanup that uses borrowed data SHALL execute while its required loans remain valid.
5. Releasing a loan SHALL NOT Drop its referent. Discipline obligations remain with their
   owners unless an operation explicitly transfers ownership under a valid contract.
6. An explicit Drop SHALL use the existing consuming or non-consuming behavior of the
   holder's discipline and access mode. A consuming Drop of an owned holder ends its
   retention after required cleanup. A non-consuming Drop SHALL NOT by itself restore
   lenders while that holder can still use their loans. Error, unwinding, and Drop-failure
   behavior stay outside this spec.

## Requirement 9: Containers are expressible as Mist libraries

1. The standard-library `List<T>` SHALL be definable in Mist. Users SHALL be able to define
   their own containers with the same storage, qualifier, loan, and cleanup contracts.
2. The compiler SHALL judge these containers through general language rules. The name
   `List`, membership in the standard library, or recognition of a particular container
   implementation SHALL NOT grant exceptions to ownership or discipline checking.
3. `Array` SHALL provide the intrinsic storage foundation. Its Mist definition and compiler
   support must express discipline- and ownership-aware element operations so that ordinary
   Mist implementations of lists, dictionaries, and user-defined collections can build on
   those contracts. Requirement 7 fixes the mutable borrow's rearrangement/transfer boundary;
   its selected storage, transfer, and cleanup behavior is developed in [array-contract.md](array-contract.md).
   No array-element lending accessor is part of this contract. Indexing and enumeration
   SHALL NOT hide a forbidden copy or move behind an implicit element loan.
4. The generic contract must support owning disciplined elements and retaining borrowed,
   frozen, or live elements, including valid combinations with element disciplines. The
   supported combinations and their operational permissions must be defined explicitly.
5. A completed design must explain how the Mist implementation preserves occupied-element
   obligations and retained loans through its supported operations. Merely annotating the
   container's shell does not satisfy this requirement.
6. Array initializer callbacks SHALL obey the existing function-capture restrictions.
   A qualified TValue result, a one-element array, or immediate invocation by the constructor
   SHALL NOT permit a forbidden capture. V1 adds no consuming Func invocation or callback
   returned-loan effect to bypass those restrictions. The constructor SHALL NOT obtain
   multiple owned copies or conflicting retained exclusive loans from one source.
7. A callback MAY supply fresh valid elements on successive invocations or untracked values
   such as void under the ordinary contracts. Borrowing storage MAY instead be initialized
   with void and receive loans through the selected direct input-capture operations. Each
   write still requires bounds, access, and the no-tracked-old-content proof.

## Requirement 10: Early return of a forwarded lease

1. Leasing a field SHALL retain the identity of the lease and its originating storage. The
   field remains unavailable under that lease while it is outstanding.
2. Forwarding the lease through an alias, parameter capture, or returned holder SHALL
   preserve that identity and origin. A binding that hands the lease onward becomes
   unavailable. Forwarding SHALL NOT silently replace it with an unrelated lease.
3. Assignment of the current lease-bearing value to its originating field SHALL be recognized
   as early return of that same lease. The destination's unavailability caused by that lease
   SHALL NOT by itself reject the matching return as an ordinary conflicting write.
4. Successful return SHALL install the result at the origin, end that lease's restriction on
   the origin, and make the returning binding unavailable. Intermediate bindings that
   forwarded the lease SHALL NOT become usable again merely because it returned to its origin.
5. The checker SHALL establish that this is the lease responsible for the destination's
   restriction. An unrelated value, matching nominal type, matching field name on a different
   receiver, or assignment to a different destination SHALL NOT discharge that restriction.
6. Return SHALL NOT invalidate outstanding dependent leases or remove restrictions imposed
   by other loans. Payload loans retained inside the result and outer loans of the enclosing
   container SHALL preserve their existing bounds and responsibilities.
7. Flow analysis SHALL preserve the required identity, origin, and current-holder relation
   through the expanded multi-statement example and control-flow joins. Early return need
   not wait for lexical scope exit or occur in the same expression that created the lease.
8. `Array<T | void, next>.FromSource(this.backing)` forwards the exclusive
   lease from the source to the grown array. The assignment must restore the same
   field on all paths that perform the relocation. The [Array contract](array-contract.md) gives both forms.

## Requirement 11: Overwriting array elements

1. Ordinary assignment that discards an array element's previous contents SHALL require
   establishing that those contents do not contain a tracked lifetime item.
2. A void value is one case with no tracked payload lifetime. An existing value with no
   tracked lifetime MAY also satisfy the overwrite condition. The slot need not be empty.
3. The checker SHALL NOT treat an unknown lifetime state as untracked. A generic element
   type, compatible assignment type, available capacity, or list count does not independently
   establish that the current contents can be discarded.
4. This condition is additional to receiver access, conflicting-loan checks, destination
   compatibility, and the incoming value's capture contract. It SHALL NOT erase the incoming
   value's discipline or dependencies.
5. An exchange that preserves both values and the matching lease return in Requirement 10
   remain distinct operations. Neither is permission to silently discard a tracked lifetime
   item through an ordinary overwrite.

[Indexed storage](array-contract.md#indexed-storage) describes location identity,
mutation, joins and calls. The caller's guard discharges the precondition in Requirement 14.

## Requirement 12: Discipline operations on qualified unions

1. Every discipline operation permitted on a union SHALL be safe for every fully qualified
   constituent. Containment SHALL check this compatibility without requiring identical
   nominal discipline declarations on all constituents.
2. The discipline's permitted usage counts SHALL preserve each constituent's obligations.
   Safety of a single cleanup invocation SHALL NOT justify a contract that permits omitting
   a required cleanup or repeating a forbidden one.
3. Dropping void SHALL be a no-op. Void SHALL NOT require a fabricated payload, borrow, or
   user-defined empty Drop to participate in compatible disciplined storage.
4. `Array<borrowed ValueTask<int> | void, 5>` SHALL retain each present loan.
   Cleanup releases that loan and does nothing for an absent value.
   Releasing the lease SHALL NOT fulfill
   or cancel the original owner's linear referent obligation.
5. Forming T? SHALL preserve T's full qualification and dependencies in the T alternative.
   A void alternative SHALL NOT erase another alternative's obligations or authorize an
   otherwise invalid operation. The container's total discipline remains fixed across cases.
6. Unknown qualifications SHALL NOT count as proof of operation safety. Any neutral treatment
   of an untracked alternative SHALL follow from the operation being safe for that alternative.
   This rule SHALL NOT authorize ordinary overwrites that violate Requirement 11.

A union can have several qualified alternatives. Each incoming lease must identify
one alternative by referent type. Two lease modes matching the same input do not
establish a unique capture. For `borrowed Page | frozen TicketView | void`, the first
two alternatives have distinct access restrictions. A guard that proves absence
of a payload cannot cancel a separate lease of the enclosing storage.

## Requirement 13: Owning captures across a call boundary

1. An owning capture SHALL receive ownership of its input and transfer it into compatible
   owned storage in the declared destination. The source binding SHALL become unavailable,
   and cleanup responsibility SHALL follow the transfer into the holder.
2. The holder SHALL preserve the input's original discipline obligation. A transferred linear
   item still requires exactly one Drop. Destination compatibility SHALL check that obligation
   under the container's total contract. Existing non-array field lending leaves the
   holder's ownership and cleanup responsibility intact. It grants no array-part loan.
3. A borrowed capture SHALL retain only the loan and its existing lender bounds. The
   receiver's discipline SHALL NOT authorize it to Drop a borrowed linear referent. An
   explicit call-site ownership request SHALL NOT change borrowed storage into owned storage.
4. The public type and method contracts SHALL expose whether a capture owns or borrows
   its input. The bound qualification in with @discipline(value) supplies that mode in the
   generic case. An owning capture's signature supplies the consuming effect at the call.
5. Moving an owned shell SHALL preserve all dependencies already retained inside it. The
   destination's lifetime and cleanup contract must satisfy those dependencies too.
6. A mutable receiver borrow MAY provide access to perform the capture while the container
   remains owned by its caller. The definition checker SHALL establish that the body fulfills
   the public capture and cleanup contract. The caller checks its source rights and retained
   dependencies against that contract.
7. Replacement, removal, growth, and holder cleanup SHALL preserve or discharge transferred
   obligations. Ending the exposed view alone SHALL NOT lose its transferred responsibility.

## Requirement 14: Explicit storage preconditions across methods

1. V1 SHALL support explicit method preconditions about current storage. The
   form for an empty array slot is `where backing[index] is void`.
2. The guarded StoreAt call below SHALL work in v1. Given separately proven bounds and
   the ordinary receiver/input permissions, the guard proves the helper's precondition:

   ```mist
   private void StoreAt(int index, T value) with @discipline(value)
       where index >= 0
       where backing[index] is void
   {
       if (index < this.backing.Length)
       {
           this.backing[index] = value;
       }
   }

   if (index >= 0 && index < this.backing.Length && this.backing[index] is void)
   {
       this.StoreAt(index, value);
   }
   ```

   The call proves the lower bound and content fact. The helper checks the upper bound.
3. The caller SHALL prove the declared preconditions at the call using its current flow
   facts after argument evaluation. The callee SHALL assume the matching entry facts and
   be checked independently of callers. No body inspection or caller specialization is
   needed at the call, and no runtime precondition check is silently inserted.
4. The fact identifies the actual storage and evaluated index, after substituting the
   receiver and parameters. Names alone do not identify a location. Rebinding a storage
   path, changing an index, or a possibly aliasing write SHALL update or invalidate facts
   under the existing flow rules. Entry conditions are not permanent properties of a slot.
5. A write replaces the old-content fact. A StoreAt call that may install a tracked value
   SHALL NOT leave the caller free to reuse its earlier void fact for another overwrite.
   A later write requires its own surviving proof.
6. Receiver access, bounds, incoming qualification, containment, and retained-loan bounds
   remain independent obligations. A storage precondition grants none of those rights.
   Void is one untracked case, not the only safe old value. Pattern refinement must preserve
   the complete qualification and any remaining dependencies of the alternative it proves.
7. A precondition may read mutable storage as an entry-state observation. It SHALL NOT be
   treated as an immutable type-level refinement over that storage. It must have a defined,
   side-effect-free observation and use the existing visibility rules.
8. Preconditions SHALL be published with the method's public contract and substituted at
   uses across compilation boundaries. V1 requires the explicit declaration. It does not
   infer a required storage precondition from an otherwise unconstrained helper body.
9. The intrinsic setter and ordinary helper use the same requirement/proof machinery.
   Intrinsic Array supplies storage identity and its setter's semantic effect, not a special
   exception for a named List or StoreAt. General postcondition syntax is not added here;
   calls invalidate possibly changed content facts unless an existing public effect
   establishes a replacement fact.

## Requirement 15: Conditional members and public slots

1. A member constraint on an enclosing type parameter SHALL affect that member's calls and
   body, not which arguments construct the enclosing type. The body is checked under the
   enclosing contract together with its declared member conditions.
2. Determine applicability using the caller's available proof after substitution and
   inference, then apply the existing overload ranking. Tied candidates remain ambiguous.
   Reordering a conjunction of declared constraints does not create a distinct overload.
   Existing normalization determines duplicate declarations. Arbitrary logical equivalence
   solving is not required as an additional overload feature.
3. A call selected inside an open generic body SHALL retain that selected declaration when
   the body is later instantiated. Method-group conversion requires the same applicability
   proof. No implicit later redispatch or return-type-based ranking is introduced.
4. An implementation or override SHALL accept every call admitted by its public slot.
   Under the enclosing type facts and slot conditions, its own conditions must follow.
   For example, a member available only under T : owned cannot by itself implement an
   unconditional slot over arbitrary T. All existing result, capture, and dependency
   guarantees must also be fulfilled.
5. Slot matching SHALL use the existing conformance and overload rules. An ambiguous match
   is not repaired by invented constraint specificity. Existing explicit mappings can
   identify a valid implementation. They do not waive its contract proof.
6. A member of a projected class that needs a stored element by value SHALL exist only
   where that read leaves the stored value intact. This is the rule a by-value indexer
   follows, applied to the actual projection. Ordinary storage always has the member.
   Storage that lends its elements or must track their obligations never has it. Owned
   storage has it at each closing whose element can be copied or aliased, such as
   `owned int`, and not at one whose element is an owned class.
7. A member needs the element by value when it closes an ordinary generic or a function
   type over `T`, as `Action<T>` and `IEnumerable<T>` do, when it returns an array of `T`
   without `owned`, when it binds a stored element with `is T name`, or when it uses
   another such member. A member that states `where T : owned` is not one of these. It is
   checked as written. No other syntax marks such a member.
8. Requirement 15.6 SHALL also decide whether the class conforms to an abstract closed
   over `T`, and whether a type nested in the class and built on such an abstract is
   available. A `List<owned int>` can be enumerated. A `List<owned Engine>` over an owned
   `Engine` has no `GetEnumerator`, does not conform to `IEnumerable<Engine>`, and a
   generic caller that knows only `where T : owned` cannot enumerate it either.
9. A nested type of 15.8 MAY keep the array that stores the elements in order to read it.
   The class keeps every Drop obligation. Where `T` is relevant this requires that the
   nested type declares its constructors and that none of them is public, so other
   assemblies cannot give it an array whose elements nobody drops.

## Acceptance examples

These are semantic acceptance cases, not assertions that tests have been written or run.

| Case | Required behavior |
|---|---|
| An affine owner stores an owned linear field | Reject incompatible containment. |
| An affine holder retains a linear Page through `borrowed`, `frozen`, or `readonly ref` storage | Require a lease within the lender's bound. Calling the Page's consuming Drop through any of the three leases is a compile-time error. After retention ends the owner can use and Drop the Page. |
| A fixed affine or relevant owner stores an owned `T` under its matching discipline constraint alone | Reject the declaration because the constraint admits linear elements. |
| A linear owner stores `T` under either the affine or relevant constraint | The Drop-count check passes for both bounds. Field ownership must also hold for every admitted `T`, including an aliasable relevant type when the bound admits it. |
| A linear owner stores an owned affine field | Admit this discipline relationship, subject to other ownership rules. |
| Ordinary access to the discussed affine generic field | Borrowed access; `this` remains owner. |
| A container retains `value`'s exclusive lease | Reject `value.Work()` while the lease survives. |
| Foo lends its borrowed parameter into a local container that releases it before Foo returns | Admit the retention through ReplaceAt's borrowed-input capture contract. |
| AnotherMethod passes a borrow of its local f to ReplaceAt on a caller-held container that can retain it past f's scope | Reject the capture at the ReplaceAt call at compile time. |
| That holder ends and all dependent loans have ended | Restore `value`. Another lend is permitted. |
| `Foo` returns a holder retaining its parameter's loan | Preserve the loan in the result. Callee return does not release it. |
| An accessor or iterator attempts to export an array-element loan | Reject the first such loan, including one that would keep the entire array unavailable. |
| A destination attempts to ingest array-element loans from a source collection | Reject forming those source loans. Direct captures from independent lenders remain permitted. |
| A reborrow of a retained input ends while its holder retains an upstream loan | Restore the immediate lender. Retain the upstream restriction. |
| An owned shell retains borrowed affine/linear payloads | Release leases without dropping their referents. |
| A holder with several retained input loans moves | Preserve every dependency and lifetime bound. |
| A mutable borrower exchanges existing entries within the same holder | Permit rearrangement with unchanged containment and dependencies, absent conflicting loans. |
| A mutable borrower replaces a stored borrow, with no dependent access | Release the old lease during replacement. Without a proven early release at the call boundary, keep the caller's original restriction. |
| A mutable borrower exchanges an owned entry into a result | Move the element and its obligations when the storage contract proves the container owns the entry and the slot is available. The receiver loan ends normally. |
| A call to `RemoveFirst` can prove the list's qualified `T` is owned | Admit the call with exclusive receiver access and move the list's element into the result. |
| A call to `RemoveFirst` has a borrowed `T` or cannot prove ownership for an open `T` | The member's declared constraint fails applicability. |
| `ExchangeAndReturn` replaces `first` at a proven index, directly or after a frozen call | Accept `borrow(first)`. The caller regains `next` when the local array ends. |
| The same exchange follows a mutable call, even with an empty body | Reject use of the displaced loan. The callee could rearrange or replace entries. |
| An exchange attempts to return a stored loan under a particular original lender | Reject the return when the slot's lender and lease identity cannot be proven. |
| Entries relocate between backing arrays proven to be storage under the same `this` | Admit the containment relationship as rearrangement, subject to access, qualification, and dependency preservation. |
| backing lends L1 to alias; FromSource forwards L1 into newCollection. Backing receives newCollection | Recognize return of L1, restore backing's availability, and make newCollection unavailable. |
| An unrelated value is assigned to backing while L1 remains outstanding | Do not treat it as return of L1 or clear L1's restriction. |
| Ordinary assignment would discard a tracked lifetime item currently in an array slot | Reject the overwrite without an operation that accounts for that tracked lifetime. |
| An array slot contains an ordinary value with no tracked lifetime item | The existing contents satisfy the overwrite condition. Access and incoming capture checks still apply. |
| A five-slot Array holds borrowed ValueTask or void in each slot | Admit the union. Cleanup releases present leases and performs no operation for void slots. |
| A union includes void and an alternative incompatible with an operation | Reject that operation. Void does not mask the incompatible alternative. |
| An owned linear local is passed to an owning Add on a mutable borrow of a compatible container | Move the local into owned storage and retain its cleanup responsibility in the container beyond the call. |
| A caller attempts to transfer ownership into a container slot qualified only for a borrowed loan | Reject the owning transfer. |
