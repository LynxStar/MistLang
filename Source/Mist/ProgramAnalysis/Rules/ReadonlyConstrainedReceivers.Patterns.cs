using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Rules;

internal readonly record struct ConstrainedRead(SyntaxNode At, IEnumerable<object?> Members, TypeParameter Parameter);

internal static partial class ReadonlyConstrainedReceivers
{
    public static IEnumerable<ConstrainedRead> ReadsOf(Pattern pattern, Expression scrutinee)
    {
        return Reads(pattern, ParameterOf(scrutinee), scrutinee);
    }

    /// <summary>
    /// A pattern that names a type narrows to that type, which need not be the type parameter the value has, so the
    /// parameter is carried down from the value each pattern is matched against.
    /// </summary>
    private static IEnumerable<ConstrainedRead> Reads(Pattern pattern, TypeParameter? value, Expression? written = null)
    {
        value ??= Constrained(pattern.NarrowedType);

        return pattern switch
        {
            PropertyPattern properties => properties.Subpatterns.SelectMany(read =>
                At(read.Node, [PatternCalls.GetterOf(read)], value).Concat(Reads(read.Pattern, MemberOf(read, value)))),
            ListPattern list => At(list.Node, PatternCalls.Of(list), value).Concat(list.Elements.SelectMany(element =>
                element.Subpattern is { } inner ? Reads(inner, element.ScrutineeType is { } type ? Constrained(type) : null) : [])),
            TuplePattern tuple => TupleReads(tuple, value, written),
            ConjunctionPattern conjunction => ConjunctionReads(conjunction, value, written),
            DisjunctionPattern disjunction => disjunction.Operands.SelectMany(operand => Reads(operand, value, written)),
            NegatedPattern negated => Reads(negated.Operand, value, written),
            _ => [],
        };
    }

    private static IEnumerable<ConstrainedRead> At(SyntaxNode node, IEnumerable<object?> members, TypeParameter? value)
    {
        return value is null ? [] : [new ConstrainedRead(node, members, value)];
    }

    private static IEnumerable<ConstrainedRead> TupleReads(TuplePattern tuple, TypeParameter? value, Expression? written)
    {
        var literal = written is null ? null
            : Operands.Selected(written).OfType<TupleLiteralExpression>().FirstOrDefault(literal => literal.Elements.Count == tuple.Elements.Count);

        return tuple.Elements.SelectMany((element, index) =>
            Reads(element, ElementOf(tuple, index, value) ?? Stored(literal?.Elements[index]), literal?.Elements[index]));
    }

    private static TypeParameter? Stored(Expression? element)
    {
        return element is null || OwnedTypes.IsValueHolder(element.Type) ? null : ParameterOf(element);
    }

    private static IEnumerable<ConstrainedRead> ConjunctionReads(ConjunctionPattern conjunction, TypeParameter? value, Expression? written)
    {
        foreach(var operand in conjunction.Operands)
        {
            foreach(var read in Reads(operand, value, written))
            {
                yield return read;
            }

            value ??= Constrained(operand.NarrowedType);
        }
    }

    private static TypeParameter? MemberOf(PropertySubpattern read, TypeParameter? holder)
    {
        return Constrained(read.MemberType)
            ?? (read.Member is FieldResult { Field.Modifiers.IsStatic: false } && OwnedTypes.IsValueHolder(read.MemberType) ? holder : null);
    }

    private static TypeParameter? ElementOf(TuplePattern tuple, int index, TypeParameter? holder)
    {
        var types = PackTupleElements.Positions((tuple.NarrowedType as ITupleType)?.ElementTypes);
        return types?.Count != tuple.Elements.Count ? null
            : Constrained(types[index]) ?? (OwnedTypes.IsValueHolder(types[index]) ? holder : null);
    }
}