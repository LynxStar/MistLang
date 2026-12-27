using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

internal sealed partial class FlowContent
{
    private readonly Dictionary<object, object> subjects = new(ReferenceEqualityComparer.Instance);

    private RunReceiver Projection(object site)
    {
        return new RunReceiver(ReceiverKind.Projection, subjects.GetValueOrDefault(site) ?? site);
    }

    private void Project(Pattern pattern, object subject)
    {
        subjects[pattern] = subject;
        switch(pattern)
        {
            case PropertyPattern property:
                if(property.TypeTest is { } test)
                {
                    Project(test, subject);
                }

                foreach(var sub in property.Subpatterns)
                {
                    owners[sub] = property;
                    subjects[sub] = subject;
                    Project(sub.Pattern, new SubjectPath(subject, DeclarationOf(sub)));
                }

                break;
            case ListPattern list:
                foreach(var (index, element) in list.Elements.Index())
                {
                    subjects[element] = subject;
                    owners[element] = list;
                    if(element.Subpattern is { } child)
                    {
                        Project(child, new SubjectPath(subject, index));
                    }
                }

                break;
            case TuplePattern tuple:
                foreach(var (index, element) in tuple.Elements.Index())
                {
                    Project(element, new SubjectPath(subject, index));
                }

                break;
            case TypeTestPattern { Refinement: { } child }:
                Project(child, subject);
                break;
            case NegatedPattern negated:
                Project(negated.Operand, subject);
                break;
            case ConjunctionPattern or DisjunctionPattern:
                foreach(var operand in OperandsOf(pattern))
                {
                    Project(operand, subject);
                }

                break;
        }
    }

    private static IReadOnlyList<Pattern> OperandsOf(Pattern pattern)
    {
        return pattern switch
        {
            ConjunctionPattern conjunction => conjunction.Operands,
            DisjunctionPattern disjunction => disjunction.Operands,
            TuplePattern tuple => tuple.Elements,
            _ => [],
        };
    }

    private static PatternReads Reads(object node)
    {
        return node switch
        {
            SwitchExpression choice => new() { Arms = [.. choice.Arms] },
            SwitchArm arm => new() { Tests = arm.Guard is { } guard ? [arm.Pattern, guard] : [arm.Pattern] },
            IsPatternExpression test => new() { Tests = [test.Pattern] },
            PropertyPattern property => new()
            {
                Tests = [(object?)property.TypeTest ?? property, .. property.Subpatterns.Where(sub => PatternCalls.TestsOrBinds(sub.Pattern))],
            },
            ListPattern list => new()
            {
                RequiredLength = list.Elements.Count(element => !element.IsSlice),
                HasSlice = list.Elements.Any(element => element.IsSlice),
                Tests = [.. ListTests(list)],
            },
            Pattern pattern => new() { Parts = [.. OperandsOf(pattern)] },
            _ => new(),
        };
    }

    private static IEnumerable<object> ListTests(ListPattern list)
    {
        if(list.Elements is [{ IsSlice: true, Subpattern: null }])
        {
            yield break;
        }

        yield return list;
        var suffix = false;
        foreach(var (index, element) in list.Elements.Index())
        {
            if(PatternCalls.TestsOrBinds(element.Subpattern))
            {
                var getter = list.Indexer ?? list.Reads?.Indexer;
                var relative = suffix && getter is not null && !Indexability.IsIndex(getter.ParametersList[0].Type);
                yield return new ListPosition(suffix ? index - list.Elements.Count : index, element, relative);
            }

            suffix |= element.IsSlice;
        }
    }

    private IEnumerable<MemberRun> Element(ListPattern list, ListPatternElement element)
    {
        if(!PatternCalls.TestsOrBinds(element.Subpattern))
        {
            yield break;
        }

        var receiver = Projection(element);
        if(element.IsSlice && list.Slice?.Method is { } slice)
        {
            yield return new MemberRun(element, RunKind.Call, slice, receiver, Generated(element, slice.ParametersList));
        }
        else if((element.IsSlice ? list.Slice?.Indexer : list.Indexer ?? list.Reads?.Indexer) is { } getter)
        {
            yield return new MemberRun(element, RunKind.Get, getter, receiver, Generated(element, getter.ParametersList));
        }
    }

    public static bool RuntimeMember(IMistType subject, PropertySubpattern sub)
    {
        return subject is UnknownType && sub.Member is NotFoundResult;
    }

    public static object DeclarationOf(PropertySubpattern sub)
    {
        return sub.Member switch
        {
            PropertyResult property => property.Property,
            FieldResult field => field.Field,
            _ => sub,
        };
    }

    private static IEnumerable<Pattern> Alternatives(Pattern pattern)
    {
        return pattern switch
        {
            ConjunctionPattern or DisjunctionPattern => OperandsOf(pattern).SelectMany(Alternatives),
            NegatedPattern negation => Alternatives(negation.Operand),
            TypeTestPattern { Refinement: { } child } => Alternatives(child),
            _ => [pattern],
        };
    }

    public (IEnumerable<IGrouping<object, PropertySubpattern>> Members, IEnumerable<IEnumerable<Pattern>> Parts, IEnumerable<Property> Counts) SharedPaths(IEnumerable<Pattern> patterns)
    {
        var alternatives = patterns.SelectMany(Alternatives).ToList();
        var paths = alternatives.OfType<PropertyPattern>().SelectMany(pattern => Of(pattern).Pattern!.Members).GroupBy(DeclarationOf);
        var parts = alternatives.OfType<TuplePattern>().SelectMany(tuple => tuple.Elements.Index()).GroupBy(item => item.Index);
        var counts = alternatives.OfType<ListPattern>().Select(PatternCalls.CountOf).OfType<Property>().GroupBy(property => property);
        return (paths.Where(group => group.Skip(1).Any()), parts.Select(part => part.Select(item => item.Item)),
            counts.Where(group => group.Skip(1).Any()).Select(group => group.Key));
    }
}