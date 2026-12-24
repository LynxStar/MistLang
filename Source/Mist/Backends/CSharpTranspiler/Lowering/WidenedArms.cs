using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The arms of a switch that C# would convert to another arm's type before they enter their union, so that the union
/// would hold them as another constituent than the one they enter alone: an <c>int</c> beside a <c>long</c> arm is a
/// <c>long</c> by the time <c>int | long</c> takes it. A value that enters no single constituent alone is left out,
/// since C# refuses it there and the common type is what lets it compile.
/// </summary>
internal static class WidenedArms
{
    public static IReadOnlySet<SwitchArm> Of(SwitchExpression choice)
    {
        var results = choice.Arms.Select(arm => (Arm: arm, Values: Results(arm.Result).ToList())).ToList();
        var types = results.SelectMany(result => result.Values).Select(value => value.Type)
            .Distinct(ReferenceEqualityComparer.Instance).Cast<IMistType>().ToList();

        return types.Count < 2
            ? new HashSet<SwitchArm>()
            : results.Where(result => result.Values.Exists(value => types.Exists(type => Changes(value, type, choice.Type))))
                .Select(result => result.Arm).ToHashSet();
    }

    private static IEnumerable<Expression> Results(Expression value)
    {
        return value is SwitchExpression nested ? nested.Arms.SelectMany(arm => Results(arm.Result)) : [value];
    }

    private static bool Changes(Expression value, IMistType common, IMistType slot)
    {
        var (from, to) = (Bare(value.Type), Bare(common));
        slot = Bare(slot);

        if(OptionalUnion.InnerType(slot) is { } wanted)
        {
            slot = Bare(wanted);
            to = Bare(OptionalUnion.InnerType(to) ?? to);
            if(OptionalUnion.InnerType(from) is { } present)
            {
                from = Bare(present);
                value = new ElementReadExpression(value.Node, from);
            }
        }

        if(slot is UnionType union)
        {
            if(Entered(value, from, union) is not { } own || Entered(new ElementReadExpression(value.Node, to), to, union) is not { } other)
            {
                return false;
            }

            if(!ReferenceEquals(own, other))
            {
                return Converts(from, to);
            }

            slot = Bare(own);
        }

        return slot is ITupleType slots && from is ITupleType source && to is ITupleType target
            && slots.ElementTypes.Count == source.ElementTypes.Count && slots.ElementTypes.Count == target.ElementTypes.Count
            && slots.ElementTypes.Where((element, i) => Changes(
                value is TupleLiteralExpression literal ? literal.Elements[i] : new ElementReadExpression(value.Node, source.ElementTypes[i]),
                target.ElementTypes[i], element)).Any();
    }

    private static IMistType? Entered(Expression value, IMistType from, UnionType union)
    {
        return from is UnionType || UnionEntry.Factory(from, union) is not null ? null : PlainConstituent.Converted(value, union);
    }

    private static bool Converts(IMistType from, IMistType to)
    {
        (from, to) = (Requirement.Unrefined(from), Requirement.Unrefined(to));
        return !ConversionRelation.IsIdentity(from, to) && !ConversionRelation.Inherits(from, to)
            && ConversionClassifier.IsImplicit(from, to, interner: null);
    }

    private static IMistType Bare(IMistType type)
    {
        return ConversionClassifier.Normalized(TypeNameEmitter.Closed(type), interner: null);
    }
}