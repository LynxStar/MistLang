using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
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
internal static class LentLocationDecision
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

    public static string? CelledReceiver(Method member, ThisTiers tiers)
    {
        return Cells.HoldsThis(member, tiers) && FillsSlot(member)
            ? "an async member that fills a slot cannot change its struct receiver, which the backend holds in a cell of a static member"
            : null;
    }

    public static string? CelledValue(Method member, ThisTiers tiers)
    {
        return Cells.HoldsThis(member.SourceDeclaration ?? member, tiers)
            ? "an async member that changes its struct receiver holds it in a cell, so it cannot be used as a value"
            : null;
    }

    private static bool FillsSlot(Method member)
    {
        if(NativeSlotFills.Fills(member))
        {
            return true;
        }

        if(member.DeclaringType is not ConcreteType owner)
        {
            return false;
        }

        var pending = new Stack<IMistType>(owner.BaseAbstractTypes.Concat(owner.ConformancesList.Select(conformance => conformance.AbstractType)));
        var seen = new HashSet<IMistType>(ReferenceEqualityComparer.Instance);
        while(pending.Count > 0)
        {
            var abstraction = Requirement.Unrefined(pending.Pop());
            if((abstraction is ConstructedType { Definition: var definition } ? definition : abstraction) is not MemberType slot || !seen.Add(slot))
            {
                continue;
            }

            if(slot.MethodsList.Exists(declared => declared.Name == member.Name))
            {
                return true;
            }

            foreach(var inherited in slot.BaseAbstractTypes)
            {
                pending.Push(inherited);
            }
        }

        return false;
    }

    public static string? Awaited(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter> parameters, int index)
    {
        return index < parameters.Count && LendingConvention.ByLocation(parameters[index]) && FreshLeaves.All(arguments[index])
            && arguments.Skip(index + 1).Any(Awaits)
                ? "a later argument awaits while the value made for this lend is held"
                : null;
    }

    private static bool Awaits(Expression argument)
    {
        return BodyWalker.DescendantsAndSelf(argument).OfType<InvocationExpression>().Any(call => call.Method is { Modifiers.IsAsync: true })
            && !BodyWalker.DescendantsAndSelf(argument).OfType<AsyncExpression>().Any(lift => !lift.IsLift);
    }
}