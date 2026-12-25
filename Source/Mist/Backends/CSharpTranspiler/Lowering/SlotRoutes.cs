using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Which dependent parameters leave the C# type parameter list and carry their value in the instance or
/// the call, decided once over the whole program (runtime-dependent-values design, <em>Two routes</em>). A
/// parameter is value-routed when its domain is a readonly stampable type, which no literal names and no
/// C# type argument carries, or when, to a fixed point, some closing fills it with a capture, a value-routed
/// parameter is forwarded into it, its slot is read through <c>unknown</c> where <see cref="SlotBases"/>
/// cannot answer the read, or another dependent
/// parameter of its declaration is value-routed. Whole-program rather than per declaration because a
/// declaration's route is fixed by its uses, and a closing written in one file carries a value a type
/// declared in another must hold. An abstract's method and each method answering it take one route,
/// because C# matches an implementation to its interface member by signature and a hidden parameter
/// on one side only would leave the member unimplemented. An extension block's own parameters are
/// closed on a copy of the method at lookup rather than recorded with the call's type arguments, so
/// each call and each method group is read for them; a group's own slot the target function type leaves
/// <c>unknown</c> is inferred from it, as a call's is from its argument, and either is routed so the value
/// is read back or the inference refused. Array and the spans are left
/// out: <see cref="LengthErasure"/> drops their slot and the CLR object holds the value already.
/// </summary>
internal sealed partial class SlotRoutes : IDisposable
{
    [ThreadStatic]
    private static SlotRoutes? current;

    private readonly HashSet<TypeParameter> valueRouted;

    private readonly HashSet<StructType> unanchored = new(ReferenceEqualityComparer.Instance);

    private SlotRoutes(HashSet<TypeParameter> valueRouted)
    {
        this.valueRouted = valueRouted;
    }

    public static IDisposable Enter(ProgramModelClass model)
    {
        return Enter(model, Discover(model));
    }

    public static bool Widen(ProgramModelClass model, IReadOnlyList<TypeParameter> unspelled)
    {
        var before = current?.valueRouted.Count ?? 0;
        if(unspelled.Count == 0)
        {
            return false;
        }

        _ = Enter(model, Discover(model, unspelled));
        return current!.valueRouted.Count > before;
    }

    public static IDisposable Enter(ProgramModelClass model, IEnumerable<TypeParameter> routed)
    {
        var routes = (SlotRoutes)Enter(routed);

        foreach(var signature in Signatures(model))
        {
            routes.unanchored.UnionWith(Contained(signature, nested: false, routes.valueRouted, routes.valueRouted.Contains));
        }

        foreach(var argument in MistGenericArguments(model))
        {
            routes.unanchored.UnionWith(Composed(argument, held: false));
        }

        foreach(var constituent in model.TypeInterner.UnionTypes.SelectMany(union => union.Constituents))
        {
            if(ConversionRelation.Unrefined(constituent) is ConstructedType { Definition: StructType structure } held
                && LendingConvention.Located(held))
            {
                _ = routes.unanchored.Add(structure);
            }
        }

        routes.KeepApart(model.TypesByFQN.Values.OfType<ClassType>().Where(type => ValueRouted(type).Count > 0));
        return routes;
    }

    public static IDisposable Enter(IEnumerable<TypeParameter> routed)
    {
        current = new SlotRoutes(new HashSet<TypeParameter>(routed, ReferenceEqualityComparer.Instance));
        return current;
    }

    public void Dispose()
    {
        current = null;
    }

    public static bool IsValueRouted(TypeParameter parameter)
    {
        return parameter is SpecializedSlot || current?.valueRouted.Contains(TypeParameterReach.Written(parameter)) == true;
    }

    public static bool RoutesAny => current?.valueRouted.Count > 0;

    public static bool IsAnchored(TypeParameter parameter)
    {
        return parameter is { IsDependent: true, IsPack: false, DeclaringMethod: null, DeclaringType: StructType }
            && IsValueRouted(parameter)
            && !current!.unanchored.Contains((StructType)parameter.DeclaringType)
            && DependentCarrierNames.Witness(parameter.Domain ?? parameter) is not null;
    }

    private static IEnumerable<IMistType> MistGenericArguments(ProgramModelClass model)
    {
        foreach(var constructed in model.TypeInterner.ConstructedTypes)
        {
            if(constructed.Definition is DeclaredType { Assembly.HasMistSource: true })
            {
                foreach(var argument in constructed.TypeArguments)
                {
                    yield return argument;
                }
            }
        }

        foreach(var (method, typeArguments) in model.GenericCalls.All())
        {
            if(method is Method { DeclaringType: DeclaredType { Assembly.HasMistSource: true } })
            {
                foreach(var argument in typeArguments)
                {
                    yield return argument;
                }
            }
        }
    }

    private static IEnumerable<StructType> Composed(IMistType type, bool held)
    {
        return type switch
        {
            TypeAlias { AliasedType: { } aliased } => Composed(aliased, held),
            RefinedType refined => Composed(refined.BaseType, held),
            ITupleType tuple => tuple.ElementTypes.SelectMany(element => Composed(element, held: true)),
            FunctionType function => function.ParameterTypes.Append(function.ReturnType).SelectMany(each => Composed(each, held: true)),
            ConstructedType { Definition: StructType definition } when held => [definition],
            _ => [],
        };
    }

    internal static IEnumerable<IMistType> Signatures(ProgramModelClass model)
    {
        var methods = new List<Method>();

        foreach(var type in model.TypesByFQN.Values.OfType<MemberType>().Where(type => !type.OwesDeclarations))
        {
            methods.AddRange(type.MethodsList);

            foreach(var property in type.PropertiesList)
            {
                yield return property.Type;
            }

            foreach(var indexer in type.IndexersList)
            {
                yield return indexer.Type;

                foreach(var parameter in indexer.ParametersList)
                {
                    yield return parameter.Type;
                }
            }

            if(type is ConcreteType concrete)
            {
                methods.AddRange(concrete.ConstructorsList);

                foreach(var field in concrete.FieldsList)
                {
                    yield return field.Type;
                }
            }
        }

        methods.AddRange(SourceTypes.ExtensionsOf(model).SelectMany(block => block.MethodsList));

        foreach(var method in methods)
        {
            yield return method.ReturnType;

            foreach(var parameter in method.ParametersList)
            {
                yield return parameter.Type;
            }
        }
    }

    public static void Unanchor(IEnumerable<IMistType> signatures, Func<TypeParameter, bool> crossing)
    {
        if(current is null)
        {
            return;
        }

        foreach(var signature in signatures)
        {
            current.unanchored.UnionWith(Contained(signature, nested: false, current.valueRouted, crossing));
        }
    }

    private static IEnumerable<StructType> Contained(IMistType type, bool nested, HashSet<TypeParameter> routed, Func<TypeParameter, bool> crossing)
    {
        switch(type)
        {
            case TypeAlias { AliasedType: { } aliased }:
                return Contained(aliased, nested, routed, crossing);

            case RefinedType refined:
                return Contained(refined.BaseType, nested, routed, crossing);

            case UnionType union:
                return union.Constituents.SelectMany(constituent => Contained(constituent, nested: true, routed, crossing));

            case ITupleType tuple:
                return tuple.ElementTypes.SelectMany(element => Contained(element, nested: true, routed, crossing));

            case FunctionType function:
                return function.ParameterTypes.Append(function.ReturnType).SelectMany(each => Contained(each, nested: true, routed, crossing));

            case ConstructedType constructed:
                var inner = constructed.TypeArguments.SelectMany(argument => Contained(argument, nested: true, routed, crossing));

                return nested && constructed.Definition is StructType definition
                    && definition.TypeParametersList.Where((slot, ordinal) => ordinal < constructed.TypeArguments.Count && routed.Contains(slot)
                        && constructed.TypeArguments[ordinal] is TypeParameter argument && crossing(argument)).Any()
                        ? inner.Append(definition)
                        : inner;

            default:
                return [];
        }
    }

    public static TypeParameter? ValueRoutedSlot(IMistType definition, int ordinal)
    {
        return ValueRoutedSlot(definition as IHasTypeParameters, ordinal);
    }

    public static TypeParameter? ValueRoutedSlot(IHasTypeParameters? definition, int ordinal)
    {
        return definition is not null
            && ordinal < definition.TypeParametersList.Count
            && IsValueRouted(definition.TypeParametersList[ordinal])
                ? definition.TypeParametersList[ordinal]
                : null;
    }

    public static IReadOnlyList<TypeParameter> ValueRouted(IMistType? type)
    {
        var definition = type is ConstructedType constructed ? constructed.Definition : type;

        if(definition is not IHasTypeParameters generic)
        {
            return [];
        }

        var carried = new List<TypeParameter>();

        for(var outer = (definition as MemberType)?.DeclaringType as MemberType; outer is not null; outer = outer.DeclaringType as MemberType)
        {
            carried.InsertRange(0, ValueRouted(outer.TypeParametersList));
        }

        return carried.Count == 0 ? ValueRouted(generic.TypeParametersList) : [.. carried, .. ValueRouted(generic.TypeParametersList)];
    }

    public static ConstructedType? Closing(IMistType? type)
    {
        return type switch
        {
            ConstructedType { Enclosing: null, Definition: MemberType { DeclaringType: MemberType outer } definition } bare when ValueRouted(outer).Count > 0
                => new ConstructedType(definition, bare.TypeArguments, Own(outer)),
            ConstructedType constructed => constructed,
            MemberType { DeclaringType: MemberType outer } nested when ValueRouted(nested).Count > 0 => new ConstructedType(nested, nested.TypeParametersList, Own(outer)),
            _ => null,
        };
    }

    public static ConstructedType? Enclosed(IMistType bare)
    {
        return bare switch
        {
            ConstructedType { Definition: MemberType { DeclaringType: MemberType outer } definition } closing => new ConstructedType(definition, closing.TypeArguments, Own(outer)),
            MemberType { DeclaringType: MemberType outer } nested => new ConstructedType(nested, nested.TypeParametersList, Own(outer)),
            _ => null,
        };
    }

    private static ConstructedType? Own(IMistType? declaring)
    {
        if(declaring is not MemberType member)
        {
            return null;
        }

        var outer = Own(member.DeclaringType);
        return outer is null && member.TypeParametersList.Count == 0 ? null : new ConstructedType(member, member.TypeParametersList, outer);
    }

    public static IMistType? Argument(IMistType? closing, TypeParameter slot)
    {
        for(var level = closing as ConstructedType; level is not null; level = level.Enclosing)
        {
            if(level.Definition is IHasTypeParameters generic && generic.TypeParametersList.Exists(parameter => ReferenceEquals(parameter, slot)))
            {
                return slot.Ordinal < level.TypeArguments.Count ? level.TypeArguments[slot.Ordinal] : null;
            }
        }

        var definition = closing is ConstructedType constructed ? constructed.Definition : closing;

        for(var outer = definition as MemberType; outer is not null; outer = outer.DeclaringType as MemberType)
        {
            if(outer.TypeParametersList.Exists(parameter => ReferenceEquals(parameter, slot)))
            {
                return slot;
            }
        }

        return null;
    }

    public static IReadOnlyList<TypeParameter> ValueRouted(IReadOnlyList<TypeParameter> parameters)
    {
        return current is null ? [] : [.. parameters.Where(IsValueRouted)];
    }

    public static IReadOnlyList<TypeParameter> Carried(IMistType? type)
    {
        return [.. ValueRouted(type), .. ClosingWitnesses.Stored(type)];
    }

    public static IReadOnlyList<TypeParameter> Carried(IReadOnlyList<TypeParameter> parameters)
    {
        return [.. ValueRouted(parameters), .. ClosingWitnesses.Witnessed(parameters)];
    }

    public static string Keyword(TypeParameter parameter)
    {
        if(!parameter.IsDependent)
        {
            return ClosingWitnesses.Type(parameter);
        }

        return parameter.Domain is { } domain ? DependentCarrierNames.Keyword(domain) ?? TypeNameEmitter.Emit(domain) : "int";
    }

    public static IEnumerable<string> HiddenParameters(IEnumerable<TypeParameter> parameters)
    {
        return parameters.Select(parameter => $"{Keyword(parameter)} {Hidden(parameter)}");
    }

    public static IEnumerable<string> HiddenNames(IEnumerable<TypeParameter> parameters)
    {
        return parameters.Select(Hidden);
    }

    public static ConstructedType? ClosingFrom(IMistType? enclosing, MemberType declaring)
    {
        var path = new List<ConstructedType>();

        for(var type = enclosing is ConstructedType constructed ? constructed.Definition : enclosing; type is not null;)
        {
            if(ReferenceEquals(type, declaring))
            {
                return TypeSubstitution.ForPath(receiver: null, path, interner: null)
                    .Apply(new ConstructedType(declaring, declaring.TypeParametersList), interner: null) as ConstructedType;
            }

            if(type is not ConcreteType { BaseType: { } written })
            {
                return null;
            }

            if(written is ConstructedType step)
            {
                path.Add(step);
            }

            type = written is ConstructedType constructedBase ? constructedBase.Definition : written;
        }

        return null;
    }

    public static HashSet<TypeParameter> Discover(ProgramModelClass model, IReadOnlyList<TypeParameter>? unspelledInCopies = null)
    {
        var closings = new List<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)>();

        foreach(var constructed in model.TypeInterner.ConstructedTypes)
        {
            if(constructed.Definition is IHasTypeParameters generic)
            {
                closings.Add((generic, constructed.TypeArguments));
            }
        }

        foreach(var (method, typeArguments) in model.GenericCalls.All())
        {
            closings.Add((method, typeArguments));
        }

        var reads = model.TypesByFQN.Values.OfType<AbstractType>().SelectMany(InheritedUnknown).Concat(unspelledInCopies ?? []).ToList();
        var inferred = new List<(IHasTypeParameters Definition, int Ordinal)>();

        foreach(var root in StaticDefaults.Bodies(model))
        {
            foreach(var node in BodyWalker.DescendantsAndSelf(root.Root))
            {
                reads.AddRange(ReadThroughUnknown(node));
                reads.AddRange(Unspelled(node));
                reads.AddRange(Nested(node));

                if(node is FunctionReferenceExpression reference)
                {
                    inferred.AddRange(InferredByGroup(reference));
                }

                if(node is InvocationExpression invocation)
                {
                    inferred.AddRange(InferredByCall(invocation));
                }

                if(ClosedThroughReceiver(node) is not var (block, arguments))
                {
                    continue;
                }

                closings.Add((block, arguments));

                for(var i = 0; i < arguments.Count; i++)
                {
                    if(arguments[i] is not (UnknownType or UnknownValueType))
                    {
                        continue;
                    }

                    inferred.Add((block, i));

                    if(ReceiverSlot(block, block.TypeParametersList[i]) is var (_, carried))
                    {
                        reads.Add(carried);
                    }
                }
            }
        }

        return Discover(closings, reads, Declarations(model), Answers(model, slot => !slot.Modifiers.IsStatic && slot.TypeParametersList.Exists(parameter => parameter.IsDependent)), inferred);
    }

    public static (ExtensionBlock Block, IReadOnlyList<IMistType> Arguments)? ClosedThroughReceiver(object node)
    {
        return ClosedThroughReceiver(node switch
        {
            InvocationExpression invocation => invocation.Method,
            FunctionReferenceExpression reference => reference.Method,
            ExtensionPropertyAccessExpression access => ExtensionPropertyCalls.Getter(access)?.Method,
            _ => null,
        });
    }

    public static (ExtensionBlock Block, IReadOnlyList<IMistType> Arguments)? ClosedThroughReceiver(Method? method)
    {
        return method is { ClosedBlock: { DeclarationNode: not null } block }
            ? (block, block.TypeParametersList.ConvertAll(parameter => method.BlockClosing.Apply(parameter, interner: null)))
            : null;
    }

    public static IEnumerable<(IHasTypeParameters Definition, int Ordinal)> InferredByGroup(FunctionReferenceExpression reference)
    {
        for(var i = 0; i < reference.TypeArguments.Count && i < reference.Method.TypeParametersList.Count; i++)
        {
            if(reference.TypeArguments[i] is UnknownType or UnknownValueType)
            {
                yield return (reference.Method, i);
            }
        }
    }

    public static IEnumerable<(IHasTypeParameters Definition, int Ordinal)> InferredByCall(InvocationExpression invocation)
    {
        var written = invocation.Receiver switch
        {
            MemberAccessExpression access => access.TypeArguments,
            MethodReferenceExpression reference => reference.TypeArguments,
            _ => [],
        };

        for(var i = 0; invocation.Method is { } method && i < written.Count && i < method.TypeParametersList.Count; i++)
        {
            if(written[i] is UnknownType or UnknownValueType)
            {
                yield return (method, i);
            }
        }
    }

    public static (ConstructedType Receiver, TypeParameter Slot)? ReceiverSlot(ExtensionBlock block, TypeParameter parameter)
    {
        if(block.ResolvedReceiverType is not { } receiverType
            || TypeNameEmitter.Closed(receiverType) is not ConstructedType receiver
            || receiver.Definition is not IHasTypeParameters generic)
        {
            return null;
        }

        for(var i = 0; i < receiver.TypeArguments.Count && i < generic.TypeParametersList.Count; i++)
        {
            if(ReferenceEquals(receiver.TypeArguments[i], parameter))
            {
                return (receiver, generic.TypeParametersList[i]);
            }
        }

        return null;
    }

    public static HashSet<TypeParameter> Discover(
        IEnumerable<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> closings,
        IEnumerable<TypeParameter> readThroughUnknown,
        IEnumerable<IHasTypeParameters> declarations,
        IEnumerable<(Method Slot, Method Answer)>? answers = null,
        IEnumerable<(IHasTypeParameters Definition, int Ordinal)>? inferredFromUnknown = null)
    {
        var routed = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
        var fills = closings.ToList();
        var answered = answers?.ToList() ?? [];
        var siblings = declarations.Concat(fills.Select(fill => fill.Definition)).Distinct(ReferenceEqualityComparer.Instance).Cast<IHasTypeParameters>().ToList();

        bool route(IHasTypeParameters definition, int ordinal)
        {
            return ordinal < definition.TypeParametersList.Count && Routable(definition, definition.TypeParametersList[ordinal]) && routed.Add(definition.TypeParametersList[ordinal]);
        }

        foreach(var (definition, arguments) in fills)
        {
            for(var i = 0; i < arguments.Count; i++)
            {
                if(arguments[i] is CapturedValue or RefinementArgument)
                {
                    _ = route(definition, i);
                }
            }
        }

        foreach(var definition in siblings)
        {
            for(var i = 0; i < definition.TypeParametersList.Count; i++)
            {
                if(definition.TypeParametersList[i].Domain is { } domain
                    && DependentDomains.Primitive(domain) is { } primitive
                    && DependentDomains.KindOf(primitive) == DependentKind.ReadonlyStampable)
                {
                    _ = route(definition, i);
                }
            }
        }

        foreach(var (definition, ordinal) in inferredFromUnknown ?? [])
        {
            _ = route(definition, ordinal);
        }

        foreach(var slot in readThroughUnknown)
        {
            if(Declaring(slot) is { } definition)
            {
                _ = route(definition, slot.Ordinal);
            }
        }

        var changed = true;

        while(changed)
        {
            changed = false;

            foreach(var (definition, arguments) in fills)
            {
                for(var i = 0; i < arguments.Count; i++)
                {
                    if(arguments[i] is TypeParameter forwarded && routed.Contains(forwarded))
                    {
                        changed |= route(definition, i);
                    }
                }
            }

            foreach(var definition in siblings)
            {
                if(definition.TypeParametersList.Exists(routed.Contains))
                {
                    for(var i = 0; i < definition.TypeParametersList.Count; i++)
                    {
                        changed |= route(definition, i);
                    }
                }
            }

            foreach(var (slot, answer) in answered)
            {
                for(var i = 0; i < slot.TypeParametersList.Count && i < answer.TypeParametersList.Count; i++)
                {
                    if(routed.Contains(slot.TypeParametersList[i]))
                    {
                        changed |= route(answer, i);
                    }

                    if(routed.Contains(answer.TypeParametersList[i]))
                    {
                        changed |= route(slot, i);
                    }
                }
            }
        }

        return routed;
    }

    public static IEnumerable<(Method Slot, Method Answer)> Answers(ProgramModelClass model, Func<Method, bool> slots)
    {
        return ClosedAnswers(model, slots).Select(answer => (answer.Slot, answer.Answer.Member));
    }

    public static IEnumerable<(Method Slot, ConformanceAnswers.MethodAnswer Answer, TypeSubstitution Closing)> ClosedAnswers(ProgramModelClass model, Func<Method, bool> slots)
    {
        var interner = model.TypeInterner;

        foreach(var type in model.TypesByFQN.Values)
        {
            if(type is not ConcreteType { DeclarationNode: not null } concrete)
            {
                continue;
            }

            List<ConformanceAnalyzer.Filler>? fillers = null;
            var reached = ConformanceAnalyzer.Reached(concrete.BaseAbstractTypes, interner, concrete)
                .Select(each => (each.Abstract, each.Substitution, Mappings: (ConformanceDeclaration?)null))
                .Concat(concrete.ConformancesList.SelectMany(conformance => ConformanceAnalyzer.Reached([conformance.AbstractType], interner, concrete)
                    .Select(each => (each.Abstract, each.Substitution, Mappings: (ConformanceDeclaration?)conformance))));

            foreach(var (abstractType, substitution, mappings) in reached)
            {
                foreach(var slot in abstractType.MethodsList)
                {
                    if(!slots(slot))
                    {
                        continue;
                    }

                    fillers ??= ConformanceAnalyzer.Fillers(concrete).ToList();

                    if(ConformanceAnswers.Method(slot, substitution, fillers, mappings, interner) is { } answer)
                    {
                        yield return (slot, answer, substitution);
                    }
                }
            }
        }
    }

    private static bool Routable(IHasTypeParameters definition, TypeParameter parameter)
    {
        if(parameter is not { IsDependent: true, IsPack: false })
        {
            return false;
        }

        return definition switch
        {
            MemberType member => !member.Modifiers.IsIntrinsic && !ClrProjection.Projects(member)
                && !LengthErasure.IsLengthIndexed(new ConstructedType(member, member.TypeParametersList)),
            Method method => method.Modifiers is { IsIntrinsic: false, IsClrProjected: false },
            _ => true,
        };
    }

    private static IHasTypeParameters? Declaring(TypeParameter parameter)
    {
        return parameter.DeclaringMethod ?? parameter.DeclaringType as IHasTypeParameters;
    }

    private static IEnumerable<IHasTypeParameters> Declarations(ProgramModelClass model)
    {
        foreach(var type in model.TypesByFQN.Values)
        {
            if(type is IHasTypeParameters generic)
            {
                yield return generic;
            }

            if(type is MemberType { OwesDeclarations: false } member)
            {
                foreach(var method in member.MethodsList)
                {
                    yield return method;
                }
            }
        }

        foreach(var block in SourceTypes.ExtensionsOf(model))
        {
            yield return block;

            foreach(var method in block.MethodsList)
            {
                yield return method;
            }
        }
    }
}