using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Where the C# backend falls short of lending by location (ownership-v3 Requirement 7.1 and 7.3): each answer is a reason for
/// <see cref="Common.Diagnostics.ProgramAnalysisDiagnostics.LentLocationUnsupported"/> or
/// <see cref="Common.Diagnostics.ProgramAnalysisDiagnostics.LentLocationInAsync"/>, a stand-in a later backend lifts, never a
/// rule of the language. Assigning a lease rebinds it, as for a class, and C# cannot rebind a <c>ref</c> to another location; a
/// fresh value assigned to a lease is refused as a lease already, so only another value is an assignment answered here. A
/// pattern variable is a copy of the value it tests (Requirement 10.1 makes it a lease), so only one that owns a temporary
/// scrutinee (10.2) is a location.
/// </summary>
internal static partial class LentLocationDecision
{
    public static string? Declared(Parameter parameter, object owner)
    {
        if(!LendingConvention.ByLocation(parameter))
        {
            return null;
        }

        return owner switch
        {
            Operator or CastOperator => "an operator or a conversion cannot take a parameter by reference",
            Indexer => "an indexer cannot take a parameter by reference",
            _ => null,
        };
    }

    public static string? Argument(
        Expression argument, Parameter parameter, IMistType? closed, bool chained, IReadOnlyDictionary<LocalVariable, Expression>? narrowed = null)
    {
        if(!LendingConvention.ByLocation(parameter))
        {
            return null;
        }

        if(FreshLeaves.All(argument))
        {
            return chained ? "a constructor chain or a collection initializer cannot hold a value made for the lend" : null;
        }

        var location = SlotBorrowArguments.Location(argument);
        if(StorageLocations.NotALocation(location) is { } what)
        {
            return $"{what} is not a storage location";
        }

        if(OwnershipAnalyzer.Unwrapped(location) is ThisExpression self && !ThisTiers.IsValue(Requirement.Unrefined(self.Type)))
        {
            return "'this' of a class is not a storage location the backend can lend";
        }

        if(narrowed is not null && Root(location) is { Ownership: not OwnershipKind.Owned } bound && narrowed.TryGetValue(bound, out var scrutinee)
            && !FreshLeaves.All(scrutinee))
        {
            return $"the pattern variable '{bound.Name}' holds a copy of the value it tests";
        }

        return !ReferenceEquals(location, argument) || (closed is { } type && type is not ErrorType
            && SlotBorrowArguments.DeclaredType(location) is var declared && declared is not ErrorType && SlotBorrowArguments.TypeDiffers(declared, type))
            ? "its declared type is not the parameter's"
            : null;
    }

    public static bool InstalledByLocation(IMistType key, CloneDerivation clones)
    {
        return !RefStructs.Is(key) && (Requirement.Unrefined(key) is TypeParameter open
            ? !ClassConstrained(open) && OwnedTypes.IsOwnedValue(key, clones)
            : HeldInPlace(key, clones));
    }

    public static string? Installed(WithBlockStatement scope, CloneDerivation clones)
    {
        if(!HeldInPlace(scope.KeyType, clones) || Requirement.Unrefined(scope.KeyType) is TypeParameter)
        {
            return null;
        }

        return RefStructs.Is(scope.KeyType) ? "a with scope installs a struct that is not copyable by location, and the backend cannot install a ref struct"
            : FreshLeaves.All(scope.Value) || Reinstalled(scope, clones) is not null ? null
            : "a with scope installs a struct that is not copyable by location, and the backend can install only a value made for the scope or a context binding it already holds there";
    }

    public static LocalVariable? Reinstalled(WithBlockStatement scope, CloneDerivation clones)
    {
        return scope.Value is LocalReferenceExpression { Local: { IsContextBound: true } bound } && InstalledByLocation(scope.KeyType, clones) && InstalledByLocation(bound.Type, clones)
            ? bound
            : null;
    }

    public static string? Bound(ContextBinding binding, CloneDerivation clones)
    {
        if(!HeldInPlace(binding.ContextType, clones))
        {
            return null;
        }

        return RefStructs.Is(binding.ContextType) ? "a context clause reads a struct that is not copyable by location, and the backend cannot read a ref struct from the context"
            : Requirement.Unrefined(binding.ContextType) is TypeParameter open && !ClassConstrained(open)
                ? "a context clause reads a 'linear' or 'affine' value by location, and the backend cannot read a value of a type parameter that is not a class from the context in place"
            : null;
    }

    /// <summary>
    /// A context value one holder changes for every other: a <c>linear</c> or <c>affine</c> struct, which a copy would give a
    /// second holder, and any other struct that is an Owned_Value, whose copy would take a change made through one binding
    /// away from the value the scope installed and releases. A Copyable_Value stays a copy, a change to it reaching no one else.
    /// A type parameter constrained <c>owned</c> is an Owned_Value whatever closes it, so a value of one that may be a struct is
    /// held in place too.
    /// </summary>
    private static bool HeldInPlace(IMistType key, CloneDerivation clones)
    {
        return LendingConvention.Located(key) || (ThisTiers.IsValue(Requirement.Unrefined(key)) && OwnedTypes.IsOwnedValue(key, clones));
    }

    private static bool ClassConstrained(TypeParameter open)
    {
        return open.ConstraintsList.OfType<KeywordConstraint>().Any(constraint => constraint.Kind == TypeParameterConstraintKind.Class);
    }

    public static string? Assigned(Expression target, Expression? value)
    {
        if(target is not LocalReferenceExpression { Local: var local } || (value is not null && FreshLeaves.All(value)))
        {
            return null;
        }

        return local.Parameter is { } parameter && LendingConvention.ByLocation(parameter) ? "assigning the parameter would overwrite the caller's value"
            : StructLeases.IsDeclaredLease(local) ? "assigning the lease would overwrite its lender's value"
            : null;
    }

    private static LocalVariable? Root(Expression location)
    {
        var current = OwnershipAnalyzer.Unwrapped(location);
        while(current is MemberAccessExpression { Member: FieldResult, Receiver: var receiver })
        {
            current = OwnershipAnalyzer.Unwrapped(receiver);
            if(!ThisTiers.IsValue(Requirement.Unrefined(current.Type)))
            {
                return null;
            }
        }

        return (current as LocalReferenceExpression)?.Local;
    }

    public static string? Asynchronous(Parameter parameter, Method member, CloneDerivation clones)
    {
        return member.Modifiers.IsAsync && parameter.Modifier.IsRef && !Cells.Holds(parameter, clones) && !Cells.ByValue(member, clones).Contains(parameter)
            ? "an async member can take by reference only an owned value, which stays lent to it until its task completes"
            : null;
    }

    public static string? Receiver(Method member, ThisTiers tiers, CloneDerivation clones, IEnumerable<MistType> types, TypeInterner interner)
    {
        if(!member.Modifiers.IsAsync || member.Body is not { } body)
        {
            return null;
        }

        if(Cells.HoldsThis(member, tiers, clones))
        {
            return FillsSlot(member, types, interner)
                ? "an async member that fills a slot cannot change its struct receiver, which the backend holds in a cell of a static member"
                : null;
        }

        return (StructReceivers.Changes(member, tiers) || ReplacesThis(body)) && Cells.ReceiverType(member) is { } receiver && ThisTiers.IsValue(Requirement.Unrefined(receiver))
            && OwnedTypes.IsOwnedType(receiver, clones) && OwnedTypes.IsCopyable(receiver, clones)
                ? "an async member cannot change the receiver of a copyable struct, since its task would change a copy that nothing keeps lent"
                : null;
    }

    public static string? CelledValue(Method member, ThisTiers tiers, CloneDerivation clones)
    {
        return Cells.HoldsThis(member.SourceDeclaration ?? member, tiers, clones)
            ? "an async member that changes its struct receiver holds it in a cell, so it cannot be used as a value"
            : null;
    }

    private static bool ReplacesThis(Block body)
    {
        return BodyWalker.DescendantsAndSelf(body).Any(node => node switch
        {
            AssignmentExpression assignment => Deconstructions.Pairs(assignment).Any(pair => OwnershipAnalyzer.Unwrapped(pair.Target) is ThisExpression),
            SwapExpression or ReplaceExpression => Exchanges.Written(node).Any(written => OwnershipAnalyzer.Unwrapped(written) is ThisExpression),
            _ => false,
        });
    }

    private static bool FillsSlot(Method member, IEnumerable<MistType> types, TypeInterner interner)
    {
        var declaration = member.SourceDeclaration ?? member;
        return NativeSlotFills.Fills(member) || NativeSlotFills.Fills(declaration)
            || types.OfType<ConcreteType>().Any(type => ContextCalls.Answers(type, interner)
                .Any(answer => ReferenceEquals(answer.Answer.Member, declaration) || ReferenceEquals(answer.Answer.Member.SourceDeclaration, declaration)));
    }

    public static string? Awaited(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter> parameters, int index)
    {
        return index < parameters.Count && LendingConvention.ByLocation(parameters[index]) && FreshLeaves.All(arguments[index])
            && arguments.Skip(index + 1).Any(Awaits)
                ? "a later argument awaits while the value made for this lend is held"
                : null;
    }

    /// <summary>
    /// A context value read in place is the box the context holds it in, unboxed by reference, and C# keeps no reference across
    /// an await, which a member the backend makes async holds at every call of an async member: so a call cannot take it as its
    /// struct receiver while any argument awaits, nor by location while a later one does, and a compound or coalescing assignment
    /// cannot update a field of it while its value awaits.
    /// </summary>
    public static (LocalVariable Subject, string Reason)? InPlaceAwaited(Expression node, CloneDerivation clones)
    {
        switch(node)
        {
            case CompoundAssignmentExpression compound when ReadInPlace(compound.Target, clones) is { } updated && AwaitedCall(compound.Value) is { } awaited:
                return (updated, Remedied(awaited, "the update holds the context value it changes in place", "the update"));

            case AssignmentExpression { IsCoalescing: true } coalescing when ReadInPlace(coalescing.Target, clones) is { } updated && AwaitedCall(coalescing.Value) is { } awaited:
                return (updated, Remedied(awaited, "the assignment holds the context value it changes in place", "the assignment"));

            case InvocationExpression call:
                var arguments = CallArguments.Of(call, clones) ?? [];
                if(ThisTiers.ReceiverOf(call) is { } receiver && ThisTiers.IsValue(Requirement.Unrefined(receiver.Type)) && ReadInPlace(receiver, clones) is { } held
                    && arguments.Select(pair => AwaitedCall(pair.Argument)).FirstOrDefault(awaited => awaited is not null) is { } first)
                {
                    return (held, Remedied(first, "the call holds the context value it changes in place", "the call"));
                }

                for(var i = 0; i < arguments.Count; i++)
                {
                    if(LendingConvention.ByLocation(arguments[i].Parameter) && ReadInPlace(SlotBorrowArguments.Location(arguments[i].Argument), clones) is { } lent
                        && arguments.Skip(i + 1).Select(pair => AwaitedCall(pair.Argument)).FirstOrDefault(awaited => awaited is not null) is { } later)
                    {
                        return (lent, Remedied(later, "the call holds the context value it lends in place", "the call"));
                    }
                }

                return null;

            default:
                return null;
        }
    }

    private static string Remedied(string awaited, string holding, string site)
    {
        return $"the call of '{awaited}' awaits while {holding}; compute that value into a local before {site}";
    }

    private static string? AwaitedCall(Expression value)
    {
        return Awaits(value) ? BodyWalker.DescendantsAndSelf(value).OfType<InvocationExpression>().First(call => call.Method is { Modifiers.IsAsync: true }).Method!.Name : null;
    }

    private static LocalVariable? ReadInPlace(Expression location, CloneDerivation clones)
    {
        return Root(location) is { IsContextBound: true } bound && InstalledByLocation(bound.Type, clones) ? bound : null;
    }

    private static bool Awaits(Expression argument)
    {
        return BodyWalker.DescendantsAndSelf(argument).OfType<InvocationExpression>().Any(call => call.Method is { Modifiers.IsAsync: true })
            && !BodyWalker.DescendantsAndSelf(argument).OfType<AsyncExpression>().Any(lift => !lift.IsLift);
    }
}