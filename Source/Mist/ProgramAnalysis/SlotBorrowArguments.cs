using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis;

internal readonly record struct SlotBorrowSite(Expression Argument, Parameter Parameter, IMistType? ParameterType, bool WrittenRef);

/// <summary>
/// The arguments a call, a construction or a constructor chain lends as <c>borrowed ref</c> (ownership-v3 Requirement
/// 7.3 to 7.6). A location of another type than its parameter's reaches here under the conversion the binder wraps around
/// it, which <see cref="Location"/> reads through, since that conversion is what <see cref="TypeDiffers"/> exists to refuse.
/// </summary>
internal static class SlotBorrowArguments
{
    public static IEnumerable<SlotBorrowSite> Of(object node)
    {
        return node switch
        {
            InvocationExpression invocation => Sites(invocation, invocation.ParameterTypes),
            NewExpression creation => Sites(creation, creation.ParameterTypes),
            _ => [],
        };
    }

    public static SlotBorrowSite? OfChain(SourceRoot root)
    {
        if(root is not { Member: Constructor { ChainedConstructor: not null } constructor, Root: Expression argument })
        {
            return null;
        }

        return Sites(constructor, constructor.ChainParameterTypes)
            .Cast<SlotBorrowSite?>().FirstOrDefault(site => ReferenceEquals(site!.Value.Argument, argument));
    }

    public static bool IsSlotBorrow(Parameter parameter)
    {
        return WrittenTiers.Of(parameter).Tier == Tier.SlotBorrow;
    }

    public static bool TypeDiffers(IMistType location, IMistType parameter)
    {
        return !Assignability.Identical(location, parameter);
    }

    public static bool NeedsRef(bool written, ParameterModifier parameter)
    {
        return !written && parameter is { IsRef: true, IsReadonly: false, Ownership: OwnershipKind.Borrowed };
    }

    public static Expression Location(Expression argument)
    {
        return argument is ImplicitConversionExpression { Operator: null } conversion ? Location(conversion.Operand) : argument;
    }

    public static IMistType DeclaredType(Expression location)
    {
        return location switch
        {
            LocalReferenceExpression { Local: var local } => local.Type,
            _ => location.Type,
        };
    }

    private static IEnumerable<SlotBorrowSite> Sites(object node, IReadOnlyList<IMistType>? parameterTypes)
    {
        foreach(var input in ArgumentInput.Of(node))
        {
            if(input.Formal is { } parameter && IsSlotBorrow(parameter))
            {
                yield return new SlotBorrowSite(input.Source, parameter, input.In(parameterTypes), input.WrittenRef == true);
            }
        }
    }
}