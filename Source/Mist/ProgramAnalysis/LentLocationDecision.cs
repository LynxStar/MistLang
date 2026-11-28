using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Where the C# backend falls short of lending by location (ownership-v3 Requirement 7.1 and 7.3): each answer is a reason for
/// <see cref="Common.Diagnostics.ProgramAnalysisDiagnostics.LentLocationUnsupported"/> or
/// <see cref="Common.Diagnostics.ProgramAnalysisDiagnostics.LentLocationInAsync"/>, a stand-in a later backend lifts, never a
/// rule of the language. A fresh value assigned to a lease is refused as a lease already, so only another value, which would
/// land in the caller's location, is an assignment answered here.
/// </summary>
internal static class LentLocationDecision
{
    public static string? Declared(Parameter parameter, object owner)
    {
        if(LendingConvention.ByLocation(parameter))
        {
            return owner switch
            {
                Operator or CastOperator => "an operator or a conversion cannot take a parameter by reference",
                Indexer => "an indexer cannot take a parameter by reference",
                _ => null,
            };
        }

        return parameter.Modifier is { IsRef: false, Ownership: OwnershipKind.Borrowed } && LendingConvention.HoldsLocated(parameter.Type)
            ? "an optional or a union cannot lend the struct it holds by location"
            : null;
    }

    public static string? Argument(Expression argument, Parameter parameter, IMistType? closed, bool chained)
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

        return !ReferenceEquals(location, argument) || (closed is { } type && type is not ErrorType
            && SlotBorrowArguments.DeclaredType(location) is var declared && declared is not ErrorType && SlotBorrowArguments.TypeDiffers(declared, type))
            ? "its declared type is not the parameter's"
            : null;
    }

    public static string? Assigned(Expression target, Expression? value)
    {
        return target is LocalReferenceExpression { Local.Parameter: { } parameter } && LendingConvention.ByLocation(parameter)
            && (value is null || !FreshLeaves.All(value))
                ? "assigning the parameter would overwrite the caller's value"
                : null;
    }

    public static string? Asynchronous(Parameter parameter)
    {
        return parameter.Modifier is { IsRef: true, IsReadonly: false, Ownership: OwnershipKind.Borrowed } || LendingConvention.ByLocation(parameter)
            ? "an async member cannot take a parameter by location"
            : null;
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