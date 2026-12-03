using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis;

internal readonly record struct SlotBorrowSite(Expression Argument, Parameter Parameter, IMistType? ParameterType, bool WrittenRef);

/// <summary>
/// The arguments a call lends as <c>borrowed ref</c> (ownership-v3 Requirement 7.3 to 7.6): each argument of an invocation, a
/// construction or a constructor chain whose parameter is written <c>borrowed ref</c>, with the type its position was bound
/// against and whether the author wrote <c>ref</c>. A location of another type than its parameter's reaches here under the
/// conversion the binder wraps around it, which <see cref="Location"/> reads through, since that conversion is what
/// <see cref="TypeDiffers"/> exists to refuse.
/// </summary>
internal static class SlotBorrowArguments
{
    public static IEnumerable<SlotBorrowSite> Of(object node)
    {
        return node switch
        {
            InvocationExpression invocation => Sites(invocation.Arguments, invocation.Parameters, invocation.ParameterTypes, invocation.WrittenRef),
            NewExpression creation => Sites(creation.Arguments, creation.Constructor?.ParametersList, creation.ParameterTypes, creation.WrittenRef),
            _ => [],
        };
    }

    public static SlotBorrowSite? OfChain(SourceRoot root)
    {
        if(root is not { Member: Constructor { ChainedConstructor: { } chained } constructor, Root: Expression argument })
        {
            return null;
        }

        return Sites(constructor.ChainArgumentsList, chained.ParametersList, constructor.ChainParameterTypes, constructor.ChainWrittenRef)
            .Cast<SlotBorrowSite?>().FirstOrDefault(site => ReferenceEquals(site!.Value.Argument, argument));
    }

    public static IEnumerable<SlotBorrowSite> All(AnalysisContext context)
    {
        foreach(var node in context.Nodes)
        {
            foreach(var site in Of(node))
            {
                yield return site;
            }
        }

        foreach(var root in context.Bodies)
        {
            if(OfChain(root) is { } chained)
            {
                yield return chained;
            }
        }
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

    private static IEnumerable<SlotBorrowSite> Sites(
        IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, IReadOnlyList<IMistType>? parameterTypes, IReadOnlyList<bool> written)
    {
        for(var i = 0; parameters is not null && i < arguments.Count; i++)
        {
            var slot = ValuePack.SlotOf(parameters, arguments.Count, i);
            if(slot >= 0 && slot < parameters.Count && IsSlotBorrow(parameters[slot]))
            {
                yield return new SlotBorrowSite(
                    arguments[i], parameters[slot], parameterTypes is not null && slot < parameterTypes.Count ? parameterTypes[slot] : null, i < written.Count && written[i]);
            }
        }
    }
}