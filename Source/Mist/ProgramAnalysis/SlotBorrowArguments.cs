using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis;

internal readonly record struct SlotBorrowSite(Expression Argument, Parameter Parameter, IMistType? ParameterType, bool WrittenRef);

/// <summary>
/// The arguments a call lends as <c>borrowed ref</c> (ownership-v3 Requirement 7.3 to 7.6): each argument of an invocation, a
/// construction or a constructor chain whose parameter is written <c>borrowed ref</c>, with the type its position was bound
/// against and whether the author wrote <c>ref</c>. A parameter whose declared tier <see cref="DeclarationTiers"/> refuses is
/// left out, as <see cref="CallArguments"/> leaves it out, so the refusal at the declaration is the only one. A location of
/// another type than its parameter's reaches here under the conversion the binder wraps around it, which <see cref="Location"/>
/// reads through, since that conversion is what <see cref="TypeDiffers"/> exists to refuse.
/// </summary>
internal static class SlotBorrowArguments
{
    public static IEnumerable<SlotBorrowSite> Of(object node, CloneDerivation clones)
    {
        return node switch
        {
            InvocationExpression invocation => Sites(invocation.Arguments, invocation.Parameters, invocation.ParameterTypes, invocation.WrittenRef, invocation.Signature, clones),
            NewExpression creation => Sites(creation.Arguments, creation.Constructor?.ParametersList, creation.ParameterTypes, creation.WrittenRef, creation.Constructor, clones),
            _ => [],
        };
    }

    public static SlotBorrowSite? OfChain(SourceRoot root, CloneDerivation clones)
    {
        if(root is not { Member: Constructor { ChainedConstructor: { } chained } constructor, Root: Expression argument })
        {
            return null;
        }

        return Sites(constructor.ChainArgumentsList, chained.ParametersList, constructor.ChainParameterTypes, constructor.ChainWrittenRef, chained, clones)
            .Cast<SlotBorrowSite?>().FirstOrDefault(site => ReferenceEquals(site!.Value.Argument, argument));
    }

    public static IEnumerable<SlotBorrowSite> All(AnalysisContext context)
    {
        var clones = context.Model.Clones;

        foreach(var node in context.Nodes)
        {
            foreach(var site in Of(node, clones))
            {
                yield return site;
            }
        }

        foreach(var root in context.Bodies)
        {
            if(OfChain(root, clones) is { } chained)
            {
                yield return chained;
            }
        }
    }

    public static bool IsSlotBorrow(Parameter parameter, Method? callee)
    {
        return WrittenTiers.Of(parameter, callee).Tier == Tier.SlotBorrow;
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
        IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, IReadOnlyList<IMistType>? parameterTypes, IReadOnlyList<bool> written,
        Method? callee, CloneDerivation clones)
    {
        for(var i = 0; parameters is not null && i < arguments.Count; i++)
        {
            if(CallArguments.ParameterAt(parameters, i) is { } parameter && IsSlotBorrow(parameter, callee) && !DeclarationTiers.Refuses(parameter, callee, clones))
            {
                yield return new SlotBorrowSite(
                    arguments[i], parameter, parameterTypes is not null && i < parameterTypes.Count ? parameterTypes[i] : null, i < written.Count && written[i]);
            }
        }
    }
}