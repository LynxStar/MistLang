using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Content;

internal static class ReleaseCalls
{
    internal static IEnumerable<(InstanceStorage Slot, IMistType Held)> DropStorage(ConcreteType owner, IMistType? receiver = null, StructType? declaredOn = null)
    {
        var layout = InstanceStorage.Layout(owner);
        if(declaredOn is not null)
        {
            layout = layout.SkipWhile(layer => !ReferenceEquals(layer, declaredOn)).Skip(1);
        }

        foreach(var layer in layout)
        {
            var closing = Ancestry.SubstitutionTo(receiver ?? owner, layer, interner: null);
            foreach(var slot in InstanceStorage.Of(layer))
            {
                yield return (slot, closing?.Apply(slot.Type, interner: null) ?? slot.Type);
            }
        }
    }

    internal static IEnumerable<(string Name, Method Drop)> InheritedDropReleases(FlowGraphs flowGraphs, InvocationExpression call)
    {
        if(call.Method is not { DeclaringType: StructType declaring } method || !OwnedTypes.IsDrop(method)
            || Operands.ReceiverOf(call) is not { } receiver)
        {
            yield break;
        }

        var type = OptionalUnion.InnerType(receiver.Type) ?? receiver.Type;
        if(PurityJudge.DefinitionOf(type) is not StructType owner || ReferenceEquals(owner, declaring))
        {
            yield break;
        }

        foreach(var (slot, held) in DropStorage(owner, type, declaring))
        {
            foreach(var (drop, _) in FieldDrops(flowGraphs.Clones, held, owner, closing: null, [], opensUnions: true, flowGraphs.UnknownDrop))
            {
                yield return (slot.Name, drop);
            }
        }
    }

    internal static bool DropsAtScopeExit(IMistType type)
    {
        return UnionMembers.Of(type) is { } members
            ? members.Any(DropsAtScopeExit)
            : OwnedTypes.CanCarryLinear(type) || OwnedTypes.DisciplineOf(type) == SubstructuralDiscipline.Relevant;
    }

    internal static IEnumerable<(Method Drop, bool IsAwait)> Ending(FlowGraphs graphs, IMistType type, bool awaitable, bool results = false)
    {
        return Ending(graphs.Clones, type, awaitable, results, graphs.UnknownDrop);
    }

    private static IEnumerable<(Method Drop, bool IsAwait)> Ending(CloneDerivation clones, IMistType type, bool awaitable, bool results, Method? unknownDrop)
    {
        return LocalLifetimes.Members(type) is { } members
            ? members.Where(DropsAtScopeExit).SelectMany(member => Ending(clones, member, awaitable, results, unknownDrop))
            : Drops(clones, type, awaitable, [], results, opensUnions: true, unknownDrop: unknownDrop);
    }

    public static IEnumerable<(Method Drop, bool IsAwait)> Drops(CloneDerivation clones, IMistType type, bool awaitable)
    {
        return Drops(clones, type, awaitable, []);
    }

    private static IEnumerable<(Method Drop, bool IsAwait)> Drops(CloneDerivation clones,
        IMistType type, bool awaitable, HashSet<ConcreteType> visited, bool results = false, bool inherited = false, bool opensUnions = false, Method? unknownDrop = null)
    {
        if(OwnedTypes.DroppableArrayElement(type, clones) is { } element)
        {
            foreach(var member in UnionMembers.Of(element) ?? [element])
            {
                foreach(var drop in Drops(clones, member, awaitable: true, visited, opensUnions: opensUnions, unknownDrop: unknownDrop))
                {
                    yield return drop;
                }
            }

            yield break;
        }

        if(type is TypeParameter parameter && (OwnedTypes.CanBeLinear(parameter) || ClassType.IsSharedRelevant(parameter)))
        {
            yield return (unknownDrop ?? NewUnknownDrop(), false);
            yield break;
        }

        if(PurityJudge.DefinitionOf(type) is not ConcreteType concrete || !visited.Add(concrete))
        {
            yield break;
        }

        if(concrete.IsDisposableDrop)
        {
            if(Parameterless(concrete, "Dispose") is { } dispose)
            {
                yield return (dispose, false);
            }

            yield break;
        }

        var declared = OwnedTypes.DeclaredDrop(concrete);

        if(concrete.IsIntrinsic)
        {
            if(awaitable && declared is not null && TaskResult.IsTask(type))
            {
                yield return (declared, true);

                if((results || TaskResult.IsValueTask(type)) && TaskResult.Of(type) is { } result && DropsAtScopeExit(result))
                {
                    foreach(var drop in Ending(clones, result, awaitable: results, results, unknownDrop))
                    {
                        yield return drop;
                    }
                }
            }

            yield break;
        }

        if(declared is not null)
        {
            yield return (declared, false);

            var returned = declared.ReturnType;
            while(TaskResult.Of(returned) is { } result)
            {
                returned = result;
            }

            foreach(var drop in Drops(clones, Closed(returned, concrete, type as ConstructedType), awaitable: false, visited, opensUnions: opensUnions, unknownDrop: unknownDrop))
            {
                yield return drop;
            }

            yield break;
        }

        if(!inherited && !DropsAtScopeExit(concrete))
        {
            yield break;
        }

        foreach(var slot in InstanceStorage.Of(concrete))
        {
            foreach(var drop in FieldDrops(clones, slot.Type, concrete, type as ConstructedType, visited, opensUnions, unknownDrop))
            {
                yield return drop;
            }
        }

        if((inherited || concrete.Discipline is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Relevant) && concrete.BaseType is { } parent)
        {
            foreach(var drop in Drops(clones, TypeSubstitution.ForReceiver(type as ConstructedType).Apply(parent, interner: null), awaitable: false, visited, inherited: true, opensUnions: opensUnions, unknownDrop: unknownDrop))
            {
                yield return drop;
            }
        }
    }

    internal static IEnumerable<(Method Drop, bool IsAwait)> FieldDrops(CloneDerivation clones,
        IMistType written, ConcreteType holder, ConstructedType? closing, HashSet<ConcreteType> visited, bool opensUnions, Method? unknownDrop)
    {
        if(opensUnions && LocalLifetimes.Members(written) is { } members)
        {
            return DropSynthesis.Droppable(clones, written)
                ? members.Where(type => DropSynthesis.Droppable(clones, type)).SelectMany(member => FieldDrops(clones, member, holder, closing, visited, opensUnions, unknownDrop))
                : [];
        }

        var held = written is TypeParameter parameter && IsDroppable(parameter) ? Closed(parameter, holder, closing) : written;

        if(DropSynthesis.InheritsDisposal(held))
        {
            return [];
        }

        return held is TypeParameter && written is TypeParameter declared && IsDroppable(declared)
            ? [(unknownDrop ?? NewUnknownDrop(), false)]
            : Drops(clones, held, awaitable: false, visited, opensUnions: opensUnions, unknownDrop: unknownDrop);
    }

    internal static Method NewUnknownDrop()
    {
        return new Method("Drop", UnknownType.Instance, [], default);
    }

    private static bool IsDroppable(TypeParameter parameter)
    {
        return parameter.ConstraintsList.Exists(constraint => constraint is KeywordConstraint
        {
            Kind: TypeParameterConstraintKind.Linear or TypeParameterConstraintKind.Affine or TypeParameterConstraintKind.Relevant,
        });
    }

    private static IMistType Closed(IMistType declared, MemberType definition, ConstructedType? closing)
    {
        var index = declared is TypeParameter parameter ? definition.TypeParametersList.IndexOf(parameter) : -1;

        return closing is not null && index >= 0 && index < closing.TypeArguments.Count ? closing.TypeArguments[index] : declared;
    }

    private static Method? Parameterless(MemberType type, string name)
    {
        return type.MethodsList.Find(method => method.Name == name && method.ParametersList.Count == 0 && !method.Modifiers.IsStatic);
    }

    // A null entry is a drop that runs and that the model names no member for. A constrained parameter requires
    // release even if its candidates name no drops. A declared Drop() still owes its slots and its base's drop, and
    // the value it hands back is dropped in turn. A value typed as a class may be any subclass of it, and one typed by
    // an abstract type that declares Drop() may be any type of the program that conforms to it. A type is expanded
    // once per call and told by its structure, because closing a field's type builds a new type each time. Only a
    // definition met inside its own expansion is cut: the same closing adds nothing, and another answers by its
    // arguments, or a field that closes its own type over an ever larger argument would never repeat a type. That
    // names every drop its fields could hold and may name one none holds. A closing met beside the first is expanded
    // afresh, so two closings held side by side answer the same in either order.
    internal static List<Method?> Potential(IMistType type, CloneDerivation clones, CloneDerivation program, out bool constrained)
    {
        var within = new List<IMistType>();
        var expanded = new List<IMistType>();
        var requiresRelease = false;
        var drops = collect(type);
        constrained = requiresRelease;
        return drops;

        List<Method?> collect(IMistType part)
        {
            var value = OwnedTypes.Unwrapped(OptionalUnion.InnerType(part) ?? part);

            if(PurityJudge.DefinitionOf(value) is MemberType met && within.Exists(outer => ReferenceEquals(PurityJudge.DefinitionOf(outer), met)))
            {
                return within.Exists(outer => ContextKeys.Same(outer, value)) ? [] : each(Closing(value));
            }

            if(expanded.Exists(known => ContextKeys.Same(known, value)))
            {
                return [];
            }

            expanded.Add(value);

            if(value is TypeParameter parameter)
            {
                if(!DropCandidates.RequiresDrop(parameter))
                {
                    return [];
                }

                requiresRelease = true;
                return each(clones.DropCandidates.For(parameter));
            }

            within.Add(value);

            try
            {
                return value switch
                {
                    UnionType union => each(union.Constituents),
                    ITupleType tuple => each(tuple.ElementTypes),
                    _ => Expanded(value, clones, program, collect),
                };
            }
            finally
            {
                within.RemoveAt(within.Count - 1);
            }
        }

        List<Method?> each(IEnumerable<IMistType> parts)
        {
            return [.. parts.SelectMany(collect)];
        }
    }

    private static List<Method?> Expanded(IMistType value, CloneDerivation clones, CloneDerivation program, Func<IMistType, List<Method?>> collect)
    {
        var drops = new List<Method?>();
        var asked = walk(PurityJudge.DefinitionOf(value) as MemberType, TypeSubstitution.ForReceiver(value as ConstructedType), []);

        foreach(var subclass in asked is [ConcreteType held, ..] ? clones.SubclassesOf(held) : [])
        {
            _ = walk(subclass, TypeSubstitution.Empty, asked);
        }

        foreach(var conformer in asked is [AbstractType declared, ..] && declared.MethodsList.Exists(OwnedTypes.IsDrop) ? clones.ConformersOf(declared) : [])
        {
            drops.AddRange(collect(conformer));
            drops.AddRange(conformer.ConformancesList.SelectMany(conformance => conformance.Mappings).OfType<MethodMapping>().Where(mapping => OwnedTypes.IsDrop(mapping.Target)).Select(mapping => mapping.Source));
        }

        return drops;

        List<MemberType> walk(MemberType? declared, TypeSubstitution closing, List<MemberType> above)
        {
            var walked = new List<MemberType>();

            while(declared is not null && !walked.Contains(declared) && !above.Contains(declared))
            {
                var concrete = declared as ConcreteType;
                walked.Add(declared);

                if((declared.MethodsList.Find(OwnedTypes.IsDrop) ?? concrete?.SynthesizedDrop) is { } written)
                {
                    drops.Add(written);
                    drops.AddRange(collect(closing.Apply(written.ReturnType, interner: null)));
                }

                if(concrete is { HasDrop: true })
                {
                    drops.Add(Drops(program, concrete, awaitable: false).Select(drop => drop.Drop).FirstOrDefault());
                }

                drops.AddRange((concrete is null ? [] : InstanceStorage.Of(concrete)).SelectMany(slot => collect(closing.Apply(slot.Type, interner: null))));

                var inherited = concrete?.BaseType is { } named ? closing.Apply(named, interner: null) : null;
                closing = TypeSubstitution.ForReceiver(inherited as ConstructedType);
                declared = inherited is null ? null : PurityJudge.DefinitionOf(inherited) as MemberType;
            }

            return walked;
        }
    }

    private static IEnumerable<IMistType> Closing(IMistType? type)
    {
        return type switch
        {
            ConstructedType closed => [.. closed.TypeArguments, .. Closing(closed.Enclosing)],
            MemberType open => [.. open.TypeParametersList, .. Closing(open.DeclaringType)],
            _ => [],
        };
    }

    public static IEnumerable<Method> ForScope(FlowGraphs flowGraphs, WithBlockStatement scope)
    {
        return flowGraphs.Tiers.IsView(flowGraphs, scope) ? []
            : Drops(flowGraphs.Clones, scope.Value.Type, awaitable: false).Select(ending => ending.Drop)
                .Union(PurityJudge.DefinitionOf(scope.Value.Type) is ConcreteType { IsIntrinsic: false, IsDisposableDrop: false } type && Inherited(type) is { } drop ? [drop] : []);
    }

    public static Method? Inherited(ConcreteType type)
    {
        return OwnedTypes.DeclaredDrop(type) ?? (type.BaseType is { } parent && PurityJudge.DefinitionOf(parent) is ConcreteType { IsIntrinsic: false, IsDisposableDrop: false } inherited ? Inherited(inherited) : null);
    }
}