using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Content;

internal abstract record PatternStep
{
    public PatternAccess? Access => this switch
    {
        Match match => PatternAccess.AtSite(match.Pattern),
        Member member => PatternAccess.AtSite(member.Site),
        _ => null,
    };

    public sealed record Match(Pattern Pattern) : PatternStep;

    public sealed record Test(TypeTestPattern Site, IMistType? Input) : PatternStep;

    public sealed record Member(PropertyPattern Owner, PropertySubpattern Site) : PatternStep
    {
        public Field? Field => SourcePlace.ReadMember(Site) as Field;
        public Property? Getter => PatternCalls.GetterOf(Site);
        public bool InValueStorage => StoresValue(Site.MemberType);
        public bool PartOfHolder => SourcePlace.MemberOf(Site.Member) is Field { Modifiers.IsStatic: false } && OwnedTypes.IsValueHolder(Site.MemberType);
    }

    public sealed record Element(ListPattern Owner, int Index, ListPatternElement Site) : PatternStep;

    public sealed record Position(int Index, Pattern Site, IMistType? Storage, IMistType? Declared, Expression? Written) : PatternStep
    {
        public bool InValueStorage => Storage is not null && StoresValue(Storage);
        public bool PartOfHolder => Declared is not null && OwnedTypes.IsValueHolder(Declared);
        public Expression? StoredReference => Written is not null && !OwnedTypes.IsValueHolder(Written.Type) ? Written : null;
    }

    private static bool StoresValue(IMistType type)
    {
        return OwnedTypes.IsValueHolder(type) || Origins.HeldInOptional(type);
    }
}

internal readonly record struct PatternAccess(object Site, SyntaxNode At)
{
    public static PatternAccess? AtSite(object site)
    {
        return site switch
        {
            PropertySubpattern member => new(member, member.Node),
            ListPattern list => new(list, list.Node),
            _ => null,
        };
    }

    public IEnumerable<object> Members
    {
        get
        {
            var use = SourceUse.Of(Site);
            return use.Tested is { } getter ? [getter] : use.PatternMembers;
        }
    }
}

internal sealed partial record PatternReads
{
    public static void Project<T>(Pattern pattern, Expression? written, T root, Func<T, PatternStep, T> select, bool includeRefinements)
    {
        _ = new Projection<T>(select, includeRefinements).Visit(pattern, written, written?.Type, root);
    }

    private sealed class Projection<T>(Func<T, PatternStep, T> select, bool includeRefinements)
    {
        public T Visit(Pattern current, Expression? source, IMistType? input, T receiver)
        {
            var matched = select(receiver, new PatternStep.Match(current));
            switch(current)
            {
                case PropertyPattern property:
                    var holder = property.TypeTest is { } test ? Narrow(matched, test, input, property.NarrowedType) : matched;
                    foreach(var member in property.Subpatterns)
                    {
                        var part = select(holder, new PatternStep.Member(property, member));
                        _ = Visit(member.Pattern, null, member.MemberType, part);
                    }

                    break;

                case TypeTestPattern tested:
                    _ = Narrow(matched, tested, input, tested.NarrowedType);
                    break;

                case ListPattern list:
                    foreach(var (index, element) in list.Elements.Index())
                    {
                        var item = select(matched, new PatternStep.Element(list, index, element));
                        if(element.Subpattern is { } inner)
                        {
                            _ = Visit(inner, null, null, item);
                        }
                    }

                    break;

                case TuplePattern tuple:
                    var literal = source is null ? null : Operands.Selected(source).OfType<TupleLiteralExpression>()
                        .FirstOrDefault(candidate => candidate.Elements.Count == tuple.Elements.Count);
                    var declared = PackTupleElements.Positions((tuple.NarrowedType as ITupleType)?.ElementTypes);
                    var storage = tuple.NarrowedType is ITupleType ? declared
                        : PackTupleElements.Positions((OwnedTypes.Unwrapped(tuple.NarrowedType) as ITupleType)?.ElementTypes);
                    foreach(var (index, element) in tuple.Elements.Index())
                    {
                        var part = new PatternStep.Position(index, element, index < storage?.Count ? storage[index] : null,
                            declared?.Count == tuple.Elements.Count ? declared[index] : null, literal?.Elements[index]);
                        _ = Visit(element, part.Written, null, select(matched, part));
                    }

                    break;

                case ConjunctionPattern conjunction:
                    var previous = matched;
                    foreach(var operand in conjunction.Operands)
                    {
                        previous = Visit(operand, source, input, previous);
                    }

                    break;

                case DisjunctionPattern disjunction:
                    foreach(var operand in disjunction.Operands)
                    {
                        _ = Visit(operand, source, input, matched);
                    }

                    break;

                case NegatedPattern negation:
                    _ = Visit(negation.Operand, source, input, matched);
                    break;
            }

            // Only the operand's own narrowing reaches the next conjunct. Its projections stay inside it.
            return matched;
        }

        private T Narrow(T matched, TypeTestPattern test, IMistType? input, IMistType narrowed)
        {
            var value = select(matched, new PatternStep.Test(test, input));
            if(includeRefinements && test.Refinement is { } refinement)
            {
                _ = Visit(refinement, null, narrowed, value);
            }

            return value;
        }
    }
}