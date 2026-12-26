using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class SlotBases
{
    public static Discovered Discover(ProgramModelClass model)
    {
        using var timer = EmissionProfile.Time("SlotBases.Discover");
        EmissionProfile.Current?.Program("SlotBases.Discover", model.TypeInterner);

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

        foreach(var root in EmittedSources.Bodies(model))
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
        using var timer = EmissionProfile.Time("SlotBases.Erased");
        EmissionProfile.Current?.Program("SlotBases.Erased", model.TypeInterner);

        return model.TypeInterner.ConstructedTypes.ToList().Select(Asked).OfType<ConstructedType>()
            .Select(closing => (MemberType)closing.Definition).Where(definition => Erases(definition) && !IsRouted(definition));
    }

    public static IEnumerable<MemberType> Relayed(ProgramModelClass model)
    {
        foreach(var root in EmittedSources.Bodies(model))
        {
            foreach(var node in WithRefinements(root.Root))
            {
                foreach(var read in node is IndexExpression index && BaseMembers.CountRead(index, index.Receiver) is { } count ? [node, count] : new[] { node })
                {
                    if(BaseMembers.Of(read) is { Closing.Definition: MemberType reached } reach && Erases(reached) && !IsPlain(reach.Member, read))
                    {
                        yield return reached;
                    }
                }

                if(node is PropertyPattern property)
                {
                    foreach(var subpattern in property.Subpatterns)
                    {
                        if(BaseMembers.PatternRead(property.NarrowedType, subpattern) is { Closing.Definition: MemberType matched } reach && Erases(matched) && !IsPlain(reach.Member, node))
                        {
                            yield return matched;
                        }
                    }
                }

                foreach(var (handed, taken, owner) in Handed(node))
                {
                    if(ConversionRelation.Unrefined(taken) is not TypeParameter
                        && (TypeParameterOccurrences.In(taken).Any(parameter => owner?.TypeParametersList.Exists(declared => ReferenceEquals(declared, parameter)) != true)
                            || SlotSensitivity.Constructed(taken).Any(over => over.Definition is MemberType named && Erases(named) && TypeParameterOccurrences.In(over).Count > 0)))
                    {
                        foreach(var view in ViewsIn(handed))
                        {
                            yield return view;
                        }
                    }
                }
            }
        }
    }

    public static IReadOnlyCollection<MemberType> Closed(ProgramModelClass model, IEnumerable<MemberType> withheld)
    {
        var closed = new HashSet<MemberType>(withheld, ReferenceEqualityComparer.Instance);

        while(true)
        {
            List<MemberType> met;

            using(Withholding(closed))
            using(Enter(Erased(model), []))
            {
                met = [.. EmittedSources.Bodies(model).SelectMany(root => WithRefinements(root.Root)).SelectMany(Bound).Where(view => !closed.Contains(view))];
            }

            if(met.Count == 0)
            {
                return closed;
            }

            closed.UnionWith(met);
        }
    }

    /// <summary>
    /// Every declaration that keeps its views <c>dynamic</c>, so that no view with a base meets the runtime binder or a member
    /// its forwarders cannot stand in for. A declaration is withheld where it is emitted once per closing; where a view of it
    /// reaches a member that takes a location, a collection, a tuple or a function over a type parameter, awaits, answers a
    /// location or is reached through a relay; where a view of it is handed to a type over the callee's own type parameters,
    /// which only the object closes; and where a value of it is read through, handed to or stored through a receiver C#
    /// types <c>dynamic</c>. The last two are asked again with the bases the answer leaves, and so is the plan of copies,
    /// because a base changes what each reads as bound at run time.
    /// </summary>
    public static IReadOnlyCollection<MemberType> Withheld(ProgramModelClass model)
    {
        using var timer = EmissionProfile.Time("SlotBases.Withheld");
        EmissionProfile.Current?.Program("SlotBases.Withheld", model.TypeInterner);

        if(!Erased(model).Any())
        {
            return [];
        }

        var withheld = Closed(model, [.. UnionSpecialization.Copied(model), .. Relayed(model)]);

        while(true)
        {
            IReadOnlyList<MemberType> copied;

            using(Withholding(withheld))
            using(Enter(Erased(model), []))
            {
                copied = UnionSpecialization.Copied(model);
            }

            if(copied.All(withheld.Contains))
            {
                return withheld;
            }

            withheld = Closed(model, [.. withheld, .. copied]);
        }
    }

    private static IEnumerable<MemberType> Bound(object node)
    {
        var (receiver, operands) = node switch
        {
            InvocationExpression call => (call.Receiver is MemberAccessExpression callee ? callee.Receiver : call.Receiver, call.Arguments.Select(argument => argument.Type).Append(call.Type)),
            NewExpression creation => (null, creation.Arguments.Select(argument => argument.Type)),
            MemberAccessExpression access => (access.Receiver, [access.Type]),
            IndexExpression index => (index.Receiver, [index.Type, index.Index.Type]),
            ExtensionPropertyAccessExpression access => (access.Receiver, [access.Type]),
            FunctionReferenceExpression reference => (reference.Receiver, []),
            AssignmentExpression { Target: MemberAccessExpression or IndexExpression } assignment => (assignment.Target, [assignment.Value.Type]),
            ForEachStatement walk => (walk.Collection, [walk.Variable.Type]),
            Expression operation when Operated(node) is { Operands: { } taken, Declared: not null } => (null, taken.Select(operand => operand.Type).Append(operation.Type)),
            _ => (null, []),
        };
        var binds = (receiver is not null and not TypeReferenceExpression && DynamicOperands.Is(receiver))
            || (node is InvocationExpression dispatched && dispatched.Arguments.Any(DynamicOperands.Is))
            || (node is NewExpression created && created.Arguments.Any(DynamicOperands.Is))
            || (Operated(node) is { Declared: not null } operated && operated.Operands.Any(DynamicOperands.Is));

        return binds
            ? operands.SelectMany(SlotSensitivity.Constructed).Select(Answered).OfType<ConstructedType>().Select(closing => (MemberType)closing.Definition).Where(Erases)
            : [];
    }

    private static IEnumerable<(Expression Handed, IMistType Taken, MemberType? Owner)> Handed(object node)
    {
        var (arguments, parameters, receiver, block, owner) = node switch
        {
            InvocationExpression call => (call.Arguments, call.Parameters, (call.Receiver as MemberAccessExpression)?.Receiver, call.Method?.DeclaringBlock, call.Method?.DeclaringType),
            NewExpression creation => (creation.Arguments, creation.Constructor?.ParametersList, null, null, creation.Constructor?.DeclaringType),
            IndexExpression { Indexer: { } indexer } index => ([index.Index], indexer.ParametersList, null, null, indexer.DeclaringType),
            FunctionReferenceExpression reference => ([], null, reference.Receiver, reference.Method.DeclaringBlock, null),
            ExtensionPropertyAccessExpression access => ([], null, access.Receiver, access.Block, null),
            _ when Operated(node) is { Operands: { } operands, Declared: { } declared } => (operands, declared.ParametersList, null, null, null),
            _ => ([], null, null, null, null),
        };

        if(receiver is not null && block?.ResolvedReceiverType is { } extended)
        {
            yield return (receiver, extended, null);
        }

        for(var i = 0; parameters is { Count: > 0 } && i < arguments.Count; i++)
        {
            yield return (arguments[i], parameters[Math.Min(i, parameters.Count - 1)].Type, owner);
        }
    }

    private static (IReadOnlyList<Expression> Operands, Method? Declared) Operated(object node)
    {
        return node switch
        {
            BinaryExpression binary => ([binary.Left, binary.Right], binary.Operator),
            UnaryExpression unary => ([unary.Operand], unary.Operator),
            CompoundAssignmentExpression compound => ([compound.TargetRead, compound.Value], compound.Operator),
            CastExpression cast => ([cast.Operand], cast.Operator),
            ImplicitConversionExpression converted => ([converted.Operand], converted.Operator),
            _ => ([], null),
        };
    }

    private static IEnumerable<MemberType> ViewsIn(Expression handed)
    {
        var held = handed is ImplicitConversionExpression converted ? new[] { handed.Type, converted.Operand.Type } : [handed.Type];
        return held.SelectMany(SlotSensitivity.Constructed).Select(Asked).OfType<ConstructedType>()
            .Select(closing => (MemberType)closing.Definition).Where(Erases);
    }

    internal static bool IsPlain(object member, object? node)
    {
        return member switch
        {
            Property property => !property.Modifiers.IsRef && !AsyncPromotion.IsPromoted(property.Getter) && !AsyncPromotion.IsPromoted(property.Setter),
            Indexer indexer => !indexer.Modifiers.IsRef && !AsyncPromotion.IsPromoted(indexer.Getter) && !AsyncPromotion.IsPromoted(indexer.Setter)
                && indexer.ParametersList.TrueForAll(IsPlain),
            Method method => !method.Modifiers.IsRef && !AsyncPromotion.EmitsAsync(method) && !GenericReadonlyLoan.ReturnsLoan(method)
                && method.ParametersList.TrueForAll(IsPlain) && node is not InvocationExpression { DefaultClosing: not null }
                && node is not FunctionReferenceExpression { DefaultClosing: not null }
                && (node is not FunctionReferenceExpression || method.TypeParametersList.Count == 0)
                && (node is not Expression reached || (!UnknownLocationRelays.Engages(reached) && !UnknownAccessorRelays.Engages(reached))),
            _ => true,
        };
    }

    private static bool IsPlain(Parameter parameter)
    {
        return TypeParameterOccurrences.In(parameter.Type).Count == 0
            || (ConversionRelation.Unrefined(parameter.Type) is TypeParameter && parameter is { IsFlattened: false, Modifier.IsRef: false } && !LendingConvention.ByLocation(parameter));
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