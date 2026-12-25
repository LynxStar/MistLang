using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Which type parameters some program fills with two closings that differ only in an array or span length
/// (<see cref="LengthErasure"/>), so that C# makes one type, and one static storage, of the two
/// (runtime-dependent-values Requirement 10.1). Two fills are compared position by position, a type parameter standing
/// for everything the program fills it with, and a length known only when the program runs for any value. A program
/// that keeps every C# type at one length splits nothing and is emitted without lengths. <see cref="Unheld"/> finds the
/// parameters whose lengths cannot reach the storage: a struct's, where a closing of it fills a CLR generic or a
/// stampable parameter or is stack allocated, because C# makes such a value from its zero or requires it unmanaged, and
/// every parameter one of those passes a length to. A <c>Standard.List</c> hands back only what it was given, unless the
/// program names its enumerator, whose <c>Current</c> is a zero before the first element, and a delegate only passes on
/// what its caller holds, so neither counts as such a generic. A closing <see cref="ClrConstruction"/> says CLR code may construct,
/// itself or as what a member of such a type holds, is the same, because the CLR has no length to give the object. The
/// constructor of a type derived from such a closing gives it one, so the base is the same only where CLR code may skip it.
/// An absence is not held either where such a struct builds or defaults the closing, since its zero has no delegate to ask.
/// Static storage that starts from the zero of a struct its type parameter names has none either.
/// </summary>
internal sealed class LengthClosings
{
    private readonly Dictionary<TypeParameter, HashSet<IMistType>> fills = new(ReferenceEqualityComparer.Instance);

    private readonly HashSet<TypeParameter> zeroing = new(ReferenceEqualityComparer.Instance);

    private readonly HashSet<TypeParameter> constructing = new(ReferenceEqualityComparer.Instance);

    private readonly HashSet<TypeParameter> skipping = new(ReferenceEqualityComparer.Instance);

    private bool holdsAbsences;

    public LengthClosings(
        IEnumerable<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> closings, IEnumerable<(Method Slot, Method Answer)> answers)
    {
        foreach(var (definition, arguments) in closings)
        {
            for(var i = 0; i < arguments.Count && i < definition.TypeParametersList.Count; i++)
            {
                Fill(definition.TypeParametersList[i], arguments[i]);

                if((SlotSensitivity.IsClrGeneric(definition) && !KeepsWhatItIsGiven(definition)) || StampRepresentation.Represented(definition.TypeParametersList[i]))
                {
                    _ = zeroing.Add(definition.TypeParametersList[i]);
                }

                if(definition.TypeParametersList[i].ClrConstructs)
                {
                    _ = constructing.Add(definition.TypeParametersList[i]);
                }

                if(definition.TypeParametersList[i].ClrMaySkipConstructor)
                {
                    _ = skipping.Add(definition.TypeParametersList[i]);
                }
            }
        }

        foreach(var (slot, answer) in answers)
        {
            for(var i = 0; i < slot.TypeParametersList.Count && i < answer.TypeParametersList.Count; i++)
            {
                Fill(answer.TypeParametersList[i], slot.TypeParametersList[i]);
            }
        }
    }

    private void Fill(TypeParameter parameter, IMistType argument)
    {
        if(!fills.TryGetValue(parameter, out var found))
        {
            found = new HashSet<IMistType>(ReferenceEqualityComparer.Instance);
            fills[parameter] = found;
        }

        if(!ReferenceEquals(argument, parameter))
        {
            _ = found.Add(BodyEmitter.Unaliased(argument));
        }
    }

    private static bool KeepsWhatItIsGiven(IHasTypeParameters definition)
    {
        return definition is ClassType type && (IsList(type) || DelegateShape.InvokeOf(type) is not null);
    }

    private static bool IsList(IMistType definition)
    {
        return definition is ClassType { IsSupplied: true } list && ClassType.Unprojected(list)?.FullyQualifiedName == "Standard.List<>";
    }

    public static IEnumerable<IMistType> Enumerated(IEnumerable<object> nodes)
    {
        return nodes.OfType<Expression>().Select(node => BodyEmitter.Unaliased(node.Type)).OfType<ConstructedType>().SelectMany(type => type switch
        {
            { Enclosing: { } list } when IsList(list.Definition) => list.TypeArguments,
            _ when type.Definition.FullyQualifiedName == WellKnownTypes.IEnumerator.FullyQualifiedName => type.TypeArguments,
            _ => [],
        });
    }

    public HashSet<TypeParameter> Unheld(IReadOnlyCollection<IMistType> zeroedByName, IEnumerable<ClrConstructed> constructedByClr, IReadOnlyCollection<IMistType>? statics = null)
    {
        zeroing.UnionWith(zeroedByName.SelectMany(SlotSensitivity.Parameters));
        var named = constructedByClr.ToList();

        if(named.Exists(constructed => constructed.Type is UnknownType))
        {
            return new HashSet<TypeParameter>(fills.Keys, ReferenceEqualityComparer.Instance);
        }

        var skipped = named.Where(constructed => constructed.MaySkipConstructor).Select(constructed => constructed.Type).ToList();
        constructing.UnionWith(named.SelectMany(constructed => SlotSensitivity.Parameters(constructed.Type)));
        skipping.UnionWith(skipped.SelectMany(SlotSensitivity.Parameters));
        Reach(constructing, (parameter, argument) => constructing.Contains(parameter) ? SlotSensitivity.Parameters(argument) : []);
        Reach(skipping, (parameter, argument) => skipping.Contains(parameter) ? SlotSensitivity.Parameters(argument) : []);
        Reach(zeroing, (parameter, argument) => zeroing.Contains(parameter) ? SlotSensitivity.Parameters(argument) : []);

        var unheld = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
        var zeroed = zeroing.SelectMany(Fills).Concat(zeroedByName).ToList();
        var building = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
        _ = zeroed.Exists(type => StampRepresentation.Holds(type, held =>
        {
            leave(held);
            return false;
        }));

        var built = Built(constructing.SelectMany(Fills).Concat(named.Select(constructed => constructed.Type))).OfType<ConstructedType>();
        var bases = Built(skipping.SelectMany(Fills).Concat(skipped)).SelectMany(Bases);

        foreach(var closing in built.Concat(bases).Where(closing => !SlotSensitivity.IsContainer(closing) && Mentions(closing)))
        {
            leave(closing);
        }

        if(holdsAbsences)
        {
            var starting = new HashSet<TypeParameter>((statics ?? []).SelectMany(SlotSensitivity.Parameters), ReferenceEqualityComparer.Instance);
            Reach(starting, (parameter, argument) => starting.Contains(parameter) ? SlotSensitivity.Parameters(argument) : []);
            _ = starting.SelectMany(Fills).ToList().Exists(type => StampRepresentation.Holds(type, held => builds(held)));
            _ = (statics ?? []).ToList().Exists(type => StampRepresentation.Holds(type, held => TakesParameter(held) && builds(held)));
        }

        foreach(var product in holdsAbsences ? BuiltThrough([.. building]) : [])
        {
            leave(product);
        }

        Reach(unheld, (parameter, argument) => SlotSensitivity.Parameters(argument).Any(passed => unheld.Contains(passed) && Mentions(passed)) ? [parameter] : []);
        return unheld;

        void leave(IMistType held)
        {
            for(MemberType? owner = Defaultability.DeclarationOf(held); owner is not null; owner = owner.DeclaringType as MemberType)
            {
                unheld.UnionWith(owner.TypeParametersList);
            }

            _ = builds(held);
        }

        bool builds(IMistType held)
        {
            for(MemberType? owner = Defaultability.DeclarationOf(held); owner is not null; owner = owner.DeclaringType as MemberType)
            {
                building.UnionWith(owner.TypeParametersList.Where(StoresDelegate));
            }

            return false;
        }
    }

    private static bool TakesParameter(IMistType type)
    {
        return BodyEmitter.Unaliased(type) is TypeParameter || Delegated(type).Any(TakesParameter);
    }

    private static IEnumerable<IMistType> Delegated(IMistType type)
    {
        return BodyEmitter.Unaliased(type) is ConstructedType { Definition: IHasTypeParameters generic } constructed
            ? constructed.TypeArguments.Where((_, i) => i < generic.TypeParametersList.Count && StoresDelegate(generic.TypeParametersList[i])) : [];
    }

    private static IEnumerable<ConstructedType> Bases(IMistType type)
    {
        var level = type;

        while(Defaultability.DeclarationOf(level) is { Assembly.Kind: not MistAssemblyKind.Ambient, BaseType: { } parent })
        {
            level = TypeSubstitution.ForReceiver(level as ConstructedType).Apply(parent, interner: null);

            if(level is ConstructedType closing)
            {
                yield return closing;
            }
        }
    }

    private static IEnumerable<IMistType> Built(IEnumerable<IMistType> types)
    {
        var seen = new HashSet<IMistType>(ReferenceEqualityComparer.Instance);
        var declared = new HashSet<IMistType>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<IMistType>(types);

        while(pending.TryPop(out var next))
        {
            if(!seen.Add(next))
            {
                continue;
            }

            yield return next;

            var held = new List<IMistType>(next switch
            {
                TypeAlias { AliasedType: { } aliased } => [aliased],
                RefinedType refined => [refined.BaseType],
                UnionType union => union.Constituents,
                ITupleType tuple => tuple.ElementTypes,
                ConstructedType constructed => constructed.TypeArguments,
                _ => [],
            });

            for(var declaration = Defaultability.DeclarationOf(next);
                declaration is { IsSupplied: false, Assembly.Kind: not MistAssemblyKind.Ambient } && declared.Add(declaration);
                declaration = declaration.BaseType is { } parent ? Defaultability.DeclarationOf(parent) : null)
            {
                held.AddRange(declaration.FieldsList.Where(field => !field.Modifiers.IsStatic).Select(field => field.Type));
                held.AddRange(declaration.PropertiesList.Where(property => !property.Modifiers.IsStatic).Select(property => property.Type));
            }

            foreach(var type in held)
            {
                pending.Push(type);
            }
        }
    }

    private void Reach(HashSet<TypeParameter> found, Func<TypeParameter, IMistType, IEnumerable<TypeParameter>> step)
    {
        var changed = true;

        while(changed)
        {
            changed = false;

            foreach(var (parameter, arguments) in fills)
            {
                foreach(var argument in arguments)
                {
                    foreach(var reached in step(parameter, argument).ToList())
                    {
                        changed |= found.Add(reached);
                    }
                }
            }
        }
    }

    public bool Splits(TypeParameter parameter)
    {
        var found = Fills(parameter).Where(Mentions).ToList();
        return found.Where((fill, i) => found.Skip(i).Any(other => new Comparison(this).Of(fill, other) == true)).Any();
    }

    public bool Mentions(IMistType type)
    {
        return Mentions(type, HoldsLength) || (holdsAbsences && MentionsAbsence(type));
    }

    public bool MentionsAbsence(IMistType type)
    {
        return Mentions(type, AbsentClosings.Holds);
    }

    public void HoldAbsences()
    {
        holdsAbsences = true;
    }

    private static bool StoresDelegate(TypeParameter parameter)
    {
        return DefaultConstraintWitness.Constrains(parameter) || parameter.ConstraintsList.OfType<ConstructorConstraint>().Any();
    }

    private IEnumerable<ConstructedType> BuiltThrough(IReadOnlyList<TypeParameter> building)
    {
        var seen = new HashSet<IMistType>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<IMistType>(building);

        while(pending.TryPop(out var next))
        {
            if(!seen.Add(next))
            {
                continue;
            }

            if(next is ConstructedType product)
            {
                yield return product;
            }

            foreach(var passed in next switch
            {
                TypeParameter parameter => Fills(parameter),
                ITupleType tuple => tuple.ElementTypes,
                UnionType union => OptionalUnion.InnerType(union) is { } inner ? [inner] : [],
                _ => Delegated(next),
            })
            {
                pending.Push(BodyEmitter.Unaliased(passed));
            }
        }
    }

    private bool Mentions(IMistType type, Func<IMistType, bool> holds)
    {
        var seen = new HashSet<IMistType>(ReferenceEqualityComparer.Instance);
        return mentions(type);

        bool mentions(IMistType mentioned)
        {
            return holds(mentioned) || SlotSensitivity.Parameters(mentioned).Any(parameter => seen.Add(parameter) && Fills(parameter).Any(mentions));
        }
    }

    private static bool HoldsLength(IMistType type)
    {
        return SlotSensitivity.Constructed(type).Any(LengthErasure.IsLengthIndexed);
    }

    private IReadOnlyCollection<IMistType> Fills(TypeParameter parameter)
    {
        return fills.GetValueOrDefault(parameter) ?? [];
    }

    private sealed class Comparison(LengthClosings closings)
    {
        private readonly Dictionary<(IMistType, IMistType), bool?> known = [];

        public bool? Of(IMistType left, IMistType right)
        {
            var first = BodyEmitter.Unaliased(left);
            var second = BodyEmitter.Unaliased(right);

            if(first is not TypeParameter && second is not TypeParameter)
            {
                return Shapes(first, second);
            }

            if(known.TryGetValue((first, second), out var answered))
            {
                return answered;
            }

            known[(first, second)] = false;
            bool? answer = ReferenceEquals(first, second) ? false : null;

            foreach(var one in Standing(first))
            {
                foreach(var other in Standing(second))
                {
                    answer = Of(one, other) is { } differs ? differs || answer == true : answer;
                }
            }

            known[(first, second)] = answer;
            return answer;
        }

        private IReadOnlyCollection<IMistType> Standing(IMistType type)
        {
            return type is TypeParameter parameter ? closings.Fills(parameter) : [type];
        }

        private bool? Shapes(IMistType first, IMistType second)
        {
            return (first, second) switch
            {
                (ConstructedType one, ConstructedType other) => ReferenceEquals(one.Definition, other.Definition) ? Closings(one, other) : null,
                (ITupleType one, ITupleType other) => Each(one.ElementTypes, other.ElementTypes),
                (UnionType one, UnionType other) => Each(one.Constituents, other.Constituents),
                (FunctionType one, FunctionType other) => Each([.. one.ParameterTypes, one.ReturnType], [.. other.ParameterTypes, other.ReturnType]),
                _ => ReferenceEquals(first, second) || first.FullyQualifiedName == second.FullyQualifiedName ? false : null,
            };
        }

        private bool? Closings(ConstructedType one, ConstructedType other)
        {
            var generic = one.Definition as IHasTypeParameters;
            var differs = false;

            for(var i = 0; i < one.TypeArguments.Count && i < other.TypeArguments.Count; i++)
            {
                if(generic is not null && i < generic.TypeParametersList.Count && generic.TypeParametersList[i].IsDependent)
                {
                    differs |= LengthErasure.IsLengthIndexed(one) && Lengths(one.TypeArguments[i], other.TypeArguments[i]);
                    continue;
                }

                if(Of(one.TypeArguments[i], other.TypeArguments[i]) is not { } differing)
                {
                    return null;
                }

                differs |= differing;
            }

            if(one.Enclosing is { } enclosing && other.Enclosing is { } around)
            {
                return Of(enclosing, around) is { } differing ? differs || differing : null;
            }

            return differs;
        }

        private bool Lengths(IMistType one, IMistType other)
        {
            if(one is TypeParameter || other is TypeParameter)
            {
                return known.TryAdd((one, other), false) && Standing(one).Any(first => Standing(other).Any(second => Lengths(first, second)));
            }

            return one is CapturedValue || other is CapturedValue || one.FullyQualifiedName != other.FullyQualifiedName;
        }

        private bool? Each(IReadOnlyList<IMistType> one, IReadOnlyList<IMistType> other)
        {
            if(one.Count != other.Count)
            {
                return null;
            }

            var differs = false;

            for(var i = 0; i < one.Count; i++)
            {
                if(Of(one[i], other[i]) is not { } differing)
                {
                    return null;
                }

                differs |= differing;
            }

            return differs;
        }
    }
}