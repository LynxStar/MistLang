using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class SlotBases
{
    public static Discovered Discover(ProgramModelClass model)
    {
        var asked = new HashSet<MemberType>(ReferenceEqualityComparer.Instance);
        var answering = new HashSet<MemberType>(ReferenceEqualityComparer.Instance);
        var bindings = new List<(LocalVariable Local, MemberType Definition, bool Copied)>();
        var reaches = new List<(Reach Reach, IMistType? Type, bool MethodGroup)>();
        var lent = new Dictionary<LocalVariable, bool>(ReferenceEqualityComparer.Instance);
        var properties = new List<PropertyPattern>();
        var lists = new List<ListPattern>();
        var writtenProperties = new HashSet<(MemberType Definition, Property Property)>();
        var sites = new List<(Pattern Pattern, IMistType Held)>();
        var carriers = new HeldInCarriers(model);
        asked.UnionWith(carriers.InSignatures());
        asked.UnionWith(Erased(model));

        foreach(var root in SourceBodies.Of(model))
        {
            foreach(var node in WithRefinements(root.Root))
            {
                foreach(var read in node is IndexExpression index && BaseMembers.CountRead(index, index.Receiver) is { } count ? [node, count] : new[] { node })
                {
                    if(BaseMembers.Of(read) is { Closing.Definition: MemberType reached } reach && !IsRouted(reached))
                    {
                        _ = asked.Add(reached);
                        reaches.Add((reach, (read as Expression)?.Type, read is FunctionReferenceExpression));
                    }
                }

                foreach(var target in node switch
                {
                    AssignmentExpression assignment => [assignment.Target],
                    CompoundAssignmentExpression compound => [compound.Target],
                    _ => Exchanges.Written(node),
                })
                {
                    RecordPropertyWrites(target, writtenProperties);
                }

                if(node is PropertyPattern property)
                {
                    properties.Add(property);
                }
                else if(node is ListPattern list)
                {
                    lists.Add(list);
                }
                else if(node is IsPatternExpression tested)
                {
                    sites.Add((tested.Pattern, tested.Scrutinee.Type));
                }
                else if(node is SwitchExpression switched)
                {
                    foreach(var arm in switched.Arms)
                    {
                        sites.Add((arm.Pattern, switched.Scrutinee.Type));
                    }
                }

                foreach(var (local, target) in LentWhole(node))
                {
                    lent[local] = lent.GetValueOrDefault(local) || ObjectLocation(target);
                }

                asked.UnionWith(carriers.At(node));

                if(Placed(node) is { Definition: MemberType placed })
                {
                    _ = asked.Add(placed);
                }

                foreach(var named in Named(node))
                {
                    if(Asked(named) is not { Definition: MemberType definition } closing || definition.TypeParametersList.Exists(SlotRoutes.IsValueRouted))
                    {
                        continue;
                    }

                    _ = asked.Add(definition);

                    if(NeedsGetters(node, closing))
                    {
                        _ = answering.Add(definition);
                    }

                    if(node is TypeTestPattern { Binding: { } local })
                    {
                        bindings.Add((local, definition, IsCopied(closing)));
                    }
                }
            }
        }

        _ = FollowMemberTypes(reaches, asked);
        var aggregates = DiscoverAggregates(model, asked);
        var matched = new Dictionary<Pattern, IMistType>(ReferenceEqualityComparer.Instance);
        var subjects = new MatchedSubjects(matched, asked);

        // Pattern lowering needs the nominal bases before their pattern forwarders can be collected.
        using(Enter(asked, answering, aggregates))
        {
            foreach(var (pattern, held) in sites)
            {
                subjects.Record(pattern, held);
            }
        }

        foreach(var property in properties)
        {
            var subject = matched.GetValueOrDefault(property) ?? property.NarrowedType;

            foreach(var subpattern in property.Subpatterns)
            {
                if(BaseMembers.PatternRead(subject, subpattern) is { } reach)
                {
                    reaches.Add((reach, subpattern.MemberType, false));
                }
            }
        }

        reaches.AddRange(lists.SelectMany(list => BaseMembers.PatternReads(list, matched.GetValueOrDefault(list) ?? list.NarrowedType)));

        if(FollowMemberTypes(reaches, asked))
        {
            aggregates = DiscoverAggregates(model, asked);
        }

        var forwarded = new Dictionary<MemberType, IReadOnlyList<Forwarded>>(ReferenceEqualityComparer.Instance);

        foreach(var (reach, _, methodGroup) in reaches.Where(each => asked.Contains(each.Reach.Closing.Definition) && BaseMembers.Owner(each.Reach) is null))
        {
            var definition = (MemberType)reach.Closing.Definition;
            var forwards = forwarded.TryGetValue(definition, out var found) ? found : [];

            var existing = forwards.FirstOrDefault(each => ReferenceEquals(each.Member, reach.Member));
            if(existing is null)
            {
                var writesProperty = reach.Member is Property property && writtenProperties.Contains((definition, property));
                forwarded[definition] = [.. forwards,
                    new Forwarded(reach.Member, reach.Path, writesProperty, reach.ThroughConstraint, methodGroup, reach.InPattern)];
            }
            else
            {
                var combined = existing with
                {
                    ThroughConstraint = existing.ThroughConstraint || reach.ThroughConstraint,
                    MethodGroup = existing.MethodGroup || methodGroup,
                    ReadInPattern = existing.ReadInPattern || reach.InPattern,
                };

                if(combined != existing)
                {
                    forwarded[definition] = [.. forwards.Select(each => ReferenceEquals(each, existing) ? combined : each)];
                }
            }
        }

        var based = bindings.Where(binding => asked.Contains(binding.Definition)).ToList();

        return new Discovered(
            asked,
            answering,
            aggregates,
            [.. based.Where(binding => binding.Copied).Select(binding => binding.Local)],
            [.. based.Select(binding => binding.Local)],
            [.. based.Where(binding => lent.GetValueOrDefault(binding.Local)).Select(binding => binding.Local)],
            forwarded,
            matched);
    }

    public static IEnumerable<MemberType> Erased(ProgramModelClass model)
    {
        return model.TypeInterner.ConstructedTypes.ToList().Select(Asked).OfType<ConstructedType>()
            .Select(closing => (MemberType)closing.Definition).Where(definition => Erases(definition) && !IsRouted(definition));
    }

    internal static IEnumerable<object> WithRefinements(object root)
    {
        foreach(var node in BodyWalker.DescendantsAndSelf(root))
        {
            yield return node;

            if(node is TypeTestPattern { Refinement: { } refinement })
            {
                foreach(var descendant in WithRefinements(refinement))
                {
                    yield return descendant;
                }
            }
        }
    }

    private static void RecordPropertyWrites(Expression target, HashSet<(MemberType Definition, Property Property)> written)
    {
        switch(target)
        {
            case MemberAccessExpression when BaseMembers.Of(target) is
            { Member: Property { Setter: not null } property, Closing.Definition: MemberType definition } reach && BaseMembers.Owner(reach) is null:
                _ = written.Add((definition, property));
                break;
            case TupleLiteralExpression tuple:
                foreach(var element in tuple.Elements)
                {
                    RecordPropertyWrites(element, written);
                }

                break;
        }
    }

    private static bool FollowMemberTypes(List<(Reach Reach, IMistType? Type, bool MethodGroup)> reaches, HashSet<MemberType> asked)
    {
        var before = asked.Count;

        while(reaches.Any(each => asked.Contains(each.Reach.Closing.Definition)
            && Asked(each.Type) is { Definition: MemberType next }
            && !next.TypeParametersList.Exists(SlotRoutes.IsValueRouted)
            && asked.Add(next)))
        {
        }

        return asked.Count > before;
    }

    private static IReadOnlyDictionary<MemberType, IReadOnlyList<Aggregate>> DiscoverAggregates(ProgramModelClass model, HashSet<MemberType> asked)
    {
        var aggregates = new Dictionary<MemberType, IReadOnlyList<Aggregate>>(ReferenceEqualityComparer.Instance);

        foreach(var type in model.TypesByFQN.Values.OfType<MemberType>())
        {
            var found = AnsweredTwice(type, asked, model.TypeInterner).ToList();

            if(found.Count > 0)
            {
                aggregates[type] = found;
            }
        }

        foreach(var unanswerable in aggregates.Values.SelectMany(found => found).Where(each => !each.Closings.All(Answerable)).Select(each => each.Abstract).ToList())
        {
            _ = asked.Remove(unanswerable);

            foreach(var type in aggregates.Keys.ToList())
            {
                aggregates[type] = [.. aggregates[type].Where(each => !ReferenceEquals(each.Abstract, unanswerable))];
            }
        }

        return aggregates.Where(entry => entry.Value.Count > 0).ToDictionary(entry => entry.Key, entry => entry.Value, (IEqualityComparer<MemberType>)ReferenceEqualityComparer.Instance);
    }
}