using Mist.Backends.CSharpTranspiler.AmbientProvider.Conversions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// The type C# gives every arm of a switch before any of them enters the switch's slot: the arm's type that all the others
/// convert to. An arm that would not enter the slot alone does so through it. The arms of a nested switch are arms of the
/// outermost one that has such a type.
/// </summary>
internal static class CommonArmType
{
    public static IReadOnlyDictionary<Expression, IMistType> Of(IEnumerable<object> nodes, TypeInterner interner)
    {
        var common = new Dictionary<Expression, IMistType>(ReferenceEqualityComparer.Instance);
        foreach(var choice in nodes.OfType<SwitchExpression>())
        {
            var values = Results(choice).ToList();
            if(values.Select(value => value.Type).FirstOrDefault(type => values.TrueForAll(value => StandardConversion.Exists(value.Type, type, interner))) is { } type)
            {
                values.ForEach(value => common.TryAdd(value, type));
            }
        }

        return common;
    }

    public static IEnumerable<Expression> Results(Expression value)
    {
        return value is SwitchExpression nested ? nested.Arms.SelectMany(arm => Results(arm.Result)) : [value];
    }

    public static bool Carries(Expression value, IMistType common, IMistType slot, TypeInterner interner)
    {
        return enters(value, common) && enters(new ElementReadExpression(value.Node, common), slot);

        bool enters(Expression entering, IMistType target)
        {
            return Assignability.JudgeSlot(ValueTarget.Of(entering, target), interner) is null
                && TupleRefinementSites.Enters(entering, target, interner)
                && !TupleRefinementSites.Ambiguous(entering, target, interner, byBase: true).Any();
        }
    }
}