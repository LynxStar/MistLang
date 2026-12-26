using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using CompilationUnit = Mist.ProgramModel.Model.CompilationUnit;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Which generic declarations are emitted once per instantiation instead of once as a C# generic, and
/// at which instantiations.
/// <para>
/// A UNION OVER A TYPE PARAMETER HAS NO C# SPELLING THAT HOLDS ACROSS INSTANTIATIONS. Mist sorts a
/// union's constituents and merges duplicates after substitution -- <c>T | R</c> is <c>int | string</c>
/// whether T or R is the int, and <c>int</c> when both are -- while C# fills a generic's parameters into
/// one declaration by position, so no carrier written once in terms of T and R agrees with every
/// instantiation. A conversion cannot bridge them where the union sits inside another type, since
/// converting that type would mean copying an object. A declaration whose own types write such a union
/// is therefore emitted per instantiation, where every union is closed and spelled exactly as closed
/// code spells it. An optional over a parameter constrained by the <c>struct</c> or <c>class</c> keyword
/// is left alone: Nullable of K, or the bare reference, already coincides with every closed spelling.
/// </para>
/// <para>
/// THE SET IS READ OFF THE PROGRAM, as the variadic widths are (see <see cref="MonomorphSet"/>): a Mist
/// program is compiled whole and nothing outside it instantiates its generics, so every instantiation
/// the emitted code names is either interned already or reached by substituting one that is. A
/// declaration naming a specialized one over its own parameters is specialized too, having no C# name
/// for that construction otherwise; each instance's closed unions are INTERNED rather than only spelled,
/// the carrier file being written from the interner; and names are built from the arguments' qualified
/// names, so same-named types from two namespaces cannot share a specialization. A TYPE's
/// parameters are specialized, and so are a generic METHOD's, from the type arguments each call was bound
/// with; a method is emitted once per instance of its declaring type where that type is specialized too.
/// An element of a pack is its pack's, so a variadic declaration writing such a union is emitted per
/// instantiation rather than per arity, every pack closed along with every other parameter.
/// </para>
/// <para>
/// A VALUE-ROUTED SLOT IS NO PART OF A SPECIALIZATION (see <see cref="SlotRoutes"/>): it leaves the C#
/// type parameter list, so every closing of it spells the same C# type, and a union over it alone holds
/// across instantiations as written. A declaration specialized for another parameter keeps the slot
/// open in each copy -- the instance holds the parameter itself there, in its key, its name and its
/// substitution -- so the copy still reads the hidden field or parameter that carries the value, and a
/// use site names the copy by its carried arguments alone.
/// </para>
/// <para>
/// OVERLOADS AN INSTANCE MAKES IDENTICAL are emitted under distinct names: `Take(K?)` beside `Take(int?)`
/// is one C# signature twice once K is int, and Mist has already chosen which one each call means,
/// so the call is named for its choice rather than left for C# to resolve between two equals. The one
/// that answers a slot of an abstract the type conforms to keeps its name, C# finding an implementation
/// by name alone; a call through a derived receiver is named at the base construction it reaches.
/// </para>
/// </summary>
internal sealed partial class UnionSpecialization
{
    [ThreadStatic]
    private static UnionSpecialization? active;

    [ThreadStatic]
    private static ConstructedType? current;

    [ThreadStatic]
    private static MethodInstance? currentMethod;

    private readonly Dictionary<MemberType, List<ConstructedType>> types;

    private readonly Dictionary<Method, List<IReadOnlyList<IMistType>>> methods;

    private readonly Dictionary<TypeParameter, Method> methodsByLastParameter;

    private readonly BlockMethods blocks;

    private readonly Dictionary<IReadOnlyList<TypeParameter>, Method> methodsByBlockParameters;

    private readonly DispatchedMethods dispatched;

    private readonly Dictionary<Method, bool> coinciding = new(ReferenceEqualityComparer.Instance);
    private readonly TypeInterner interner;
    private readonly bool unbounded;
    private NestedUnionDependencies? dependencies;
    private SharedBases? shared;
    private ILookup<MemberType, (NestedUnionPlacement Placement, ConstructedType Instance)>? relocated;

    private UnionSpecialization(
        Dictionary<MemberType, List<ConstructedType>> types,
        Dictionary<Method, List<IReadOnlyList<IMistType>>> methods,
        BlockMethods blocks,
        DispatchedMethods dispatched,
        TypeInterner interner,
        IReadOnlyDictionary<(IMistType Definition, string Name), ConstructedType> unnamedCopies,
        bool unbounded)
    {
        this.unnamedCopies = unnamedCopies;
        this.dispatched = dispatched;
        this.types = types;
        this.methods = methods;
        this.interner = interner;
        this.unbounded = unbounded;
        this.blocks = blocks;
        methodsByLastParameter = methods.Keys.Where(method => blocks.CopiedParameters(method) is null).ToDictionary(method => method.TypeParametersList[^1]);
        methodsByBlockParameters = blocks.Copied.ToDictionary(
            entry => entry.Value, entry => entry.Key, (IEqualityComparer<IReadOnlyList<TypeParameter>>)ReferenceEqualityComparer.Instance);
    }

    public static IDisposable Enter(ProgramModelClass model, DiagnosticBag diagnostics)
    {
        using var timer = EmissionProfile.Time("UnionSpecialization.Enter");
        EmissionProfile.Current?.Program("UnionSpecialization.Enter", model.TypeInterner);

        var enclosing = active;
        var shared = new SharedBases();
        try
        {
            var (plan, reported) = Converted(model, diagnostics, enclosing, shared);
            active = plan;
            plan.takingViews.UnionWith(plan.TakingViews());
            reported.Commit();
            plan.dependencies!.ReportConfinedStructs(diagnostics);
        }
        catch
        {
            shared.Dispose();
            active = enclosing;
            throw;
        }

        return new Scope(() =>
        {
            shared.Dispose();
            active = enclosing;
        });
    }

    /// <summary>
    /// The declarations emitted once per closing where every view is <c>dynamic</c>, and the abstracts they reach. Such a
    /// declaration keeps that route: a nominal base (<see cref="SlotBases"/>) would have to stand for a class that has no
    /// one C# generic, and the copy made for the view itself would list the abstract's base without answering it. A copy
    /// made for <c>unknown</c> writes every closing over its type parameter as a view no body was read for, and a class
    /// that derives from a closing with <c>unknown</c> makes each such closing a C# class over <c>object</c> that no view
    /// converts to, so the declarations those closings name are listed with it.
    /// </summary>
    public static IReadOnlyList<MemberType> Copied(ProgramModelClass model)
    {
        using var plan = Enter(model, new DiagnosticBag());
        var copied = model.TypesByFQN.Values.OfType<MemberType>().Where(Specializes).ToList();
        var closings = model.TypeInterner.ConstructedTypes.ToList();
        var opened = closings.Where(closing => Specializes(closing.Definition))
            .SelectMany(closing => ((MemberType)closing.Definition).TypeParametersList.Where((_, ordinal) => ordinal < closing.TypeArguments.Count && closing.TypeArguments[ordinal] is UnknownType))
            .Concat(EmittedSources.Bodies(model).SelectMany(root => BodyWalker.DescendantsAndSelf(root.Root)).OfType<ProgramModel.Model.Expressions.InvocationExpression>()
                .Where(call => call.Method is { } method && Specializes(method))
                .SelectMany(call => call.Method!.TypeParametersList.Where((_, ordinal) => TypeArguments(call) is { } stated && ordinal < stated.Count && stated[ordinal] is UnknownType)))
            .ToHashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
        var named = model.TypesByFQN.Values.OfType<MemberType>()
            .SelectMany(type => type.BaseAbstractTypes.Append((type as ConcreteType)?.BaseType)).OfType<IMistType>().Select(BodyEmitter.Unaliased).OfType<ConstructedType>()
            .Where(closing => closing.Definition is MemberType).ToList();

        while(named.Sum(closing => ((MemberType)closing.Definition).TypeParametersList
            .Where((_, ordinal) => ordinal < closing.TypeArguments.Count
                && (closing.TypeArguments[ordinal] is UnknownType || (closing.TypeArguments[ordinal] is TypeParameter carried && opened.Contains(TypeParameterReach.Declared(carried)))))
            .Count(opened.Add)) > 0)
        {
        }

        var viewed = closings.Where(closing => closing.Definition is MemberType definition
                && closing.TypeArguments.Any(argument => argument is TypeParameter parameter && opened.Contains(TypeParameterReach.Declared(parameter))
                    && !ReferenceEquals(TypeParameterReach.Declared(parameter).DeclaringType, definition)))
            .Select(closing => (MemberType)closing.Definition);
        return [.. copied, .. copied.SelectMany(type => ProgramAnalysis.Rules.ConformanceAnalyzer.ReachedTypes(SlotLift.Reached(type), model.TypeInterner, type)).Select(reached => reached.Abstract), .. viewed];
    }

    private static IReadOnlyList<IMistType>? TypeArguments(ProgramModel.Model.Expressions.InvocationExpression call)
    {
        return call.Receiver switch
        {
            ProgramModel.Model.Expressions.MemberAccessExpression access => access.TypeArguments,
            ProgramModel.Model.Expressions.MethodReferenceExpression reference => reference.TypeArguments,
            _ => null,
        };
    }

    public static bool Specializes(IMistType definition)
    {
        return definition is MemberType member && active?.types.ContainsKey(member) == true;
    }

    public static bool CopiesTypes()
    {
        return active is { types.Count: > 0 };
    }

    public static bool IsSharedBase(MistType? type)
    {
        return active?.shared?.Declares(type) == true;
    }

    public static bool Closes(AssociatedType slot)
    {
        return slot.Receiver is { DeclaringMethod: null, DeclaringType: { } owner } && Specializes(owner);
    }

    public static bool IsOverCopied(IMistType written)
    {
        return active is { types.Count: > 0 } && TypeParameterReach.Carried(written).Any(parameter =>
            TypeParameterReach.Source(parameter) is { DeclaringMethod: null, DeclaringType: AbstractType owner } && Specializes(owner));
    }

    public static bool Specializes(Method method)
    {
        return active?.methods.ContainsKey(method) == true;
    }

    public static IEnumerable<(TypeParameter Parameter, IMistType Argument)> Fills()
    {
        return active is not { } plan ? []
            : plan.types.Values.SelectMany(instances => instances).SelectMany(instance => instance.Definition is IHasTypeParameters generic
                    ? generic.TypeParametersList.Zip(instance.TypeArguments) : [])
                .Concat(plan.methods.SelectMany(entry => entry.Value.SelectMany(arguments => ParametersOf(entry.Key).Zip(arguments))));
    }

    public static IReadOnlyList<ConstructedType> InstancesOf(MemberType definition)
    {
        return active?.types.GetValueOrDefault(definition) ?? [];
    }

    public static bool IsPlanned(ConstructedType closing)
    {
        for(var link = closing; link is not null; link = link.Enclosing)
        {
            if(link.Definition is MemberType definition && Specializes(definition)
                && !InstancesOf(definition).Any(instance => InstanceKey(instance) == InstanceKey(link)))
            {
                return false;
            }
        }

        return true;
    }

    public static IEnumerable<ConstructedType> InstancesInScope(MemberType definition)
    {
        if(definition.DeclaringType is null)
        {
            return InstancesOf(definition).Where(instance => DependencyPlacement(instance) is null);
        }

        var scope = SpecializationPath(current);
        var enclosing = TypeSubstitution.ForReceiver(current).EnclosingInstantiation(definition.DeclaringType, interner: null);

        return InstancesOf(definition)
            .Where(instance => SpecializationPath(instance.Enclosing) == scope)
            .Where(instance => DependencyPlacement(instance) is null)
            .DistinctBy(Name, StringComparer.Ordinal)
            .Select(instance => new ConstructedType(definition, instance.TypeArguments, enclosing))
            .Where(instance => NestedUnionPlacement.For(instance) is null);
    }

    internal static NestedUnionPlacement? DependencyPlacement(ConstructedType instance)
    {
        return active?.dependencies?.Placement(instance);
    }

    internal static IReadOnlyList<IMistType> OpenedIn(IMistType? type)
    {
        return type is ConstructedType instance && active?.dependencies?.IsOpened(instance) == true ? ConfinedParts.Of(instance) : [];
    }

    internal static bool MovesFurther(ConstructedType instance)
    {
        return active?.dependencies?.MovesFurther(instance) ?? true;
    }

    private NestedUnionDependencies Place(ProgramModelClass model)
    {
        List<ConstructedType> instances = [.. types.Values.SelectMany(instances => instances)];
        dependencies = new NestedUnionDependencies(model, instances, methods.Keys, moving: []);
        var moving = dependencies.NeededMoves(model, instances);
        if(moving.Count > 0)
        {
            dependencies = null;
            dependencies = new NestedUnionDependencies(model, instances, methods.Keys, moving);
        }

        dependencies.CoverExposures(model, instances);
        return dependencies;
    }

    internal static bool IsAssemblyOnly(IMistType type)
    {
        return active?.dependencies?.IsAssemblyOnly(type) == true;
    }

    internal static bool GrantsAssemblyAccess(IMistType type)
    {
        return UnknownViewAccess.Grants(type) || active?.dependencies?.GrantsAssemblyAccess(type) == true;
    }

    public static Accessibility CopyAccessibility(Method method, MemberType? owner, Accessibility declared)
    {
        var place = current is { } instance && ReferenceEquals(instance.Definition, owner) ? instance : (IMistType?)owner;
        return active?.dependencies?.CopyAccessibility(method, place, declared) ?? declared;
    }

    public static bool Admits(IMistType signature, Accessibility access, MemberType owner)
    {
        return active?.dependencies?.Admits(TypeNameEmitter.Closed(signature), access, Place(owner)) != false;
    }

    public static IMistType Place(MemberType owner)
    {
        return current is { } instance && ReferenceEquals(instance.Definition, owner) ? instance
            : TypeSubstitution.ForReceiver(current).Apply(owner, interner: null);
    }

    public static (Accessibility Access, bool IsAssemblyOnly) InheritedAccess(IMistType signature, IMistType owner)
    {
        return active?.dependencies?.InheritedAccess(signature, owner) ?? (Accessibility.Protected, false);
    }

    public static bool CanName(IMistType type, MistType owner)
    {
        return active?.dependencies?.CanName(TypeNameEmitter.Closed(type), owner, current) != false;
    }

    public static IEnumerable<ConstructedType> RelocatedInScope(MemberType owner)
    {
        if(active is not { } plan)
        {
            return [];
        }

        plan.relocated ??= plan.types.Values.SelectMany(instances => instances)
            .Select(instance => (Placement: NestedUnionPlacement.For(instance), Instance: instance))
            .Where(entry => entry.Placement is not null)
            .ToLookup(entry => entry.Placement!.Owner, entry => (entry.Placement!, entry.Instance));

        var scope = SpecializationPath(current);
        return plan.relocated[owner]
            .Where(entry => SpecializationPath(entry.Placement.Construction) == scope)
            .DistinctBy(entry => entry.Placement.Name, StringComparer.Ordinal)
            .Select(entry => entry.Instance);
    }

    public static IReadOnlySet<MistType> InheritedInto(CompilationUnit unit)
    {
        return active?.dependencies?.InheritedInto(unit) ?? new HashSet<MistType>();
    }

    internal static string SpecializationPath(ConstructedType? instance)
    {
        if(instance is null)
        {
            return "";
        }

        var outer = SpecializationPath(instance.Enclosing);
        return Specializes(instance.Definition) ? $"{outer}.{Name(instance)}" : outer;
    }

    public static IReadOnlyList<IReadOnlyList<IMistType>> InstancesOf(Method method)
    {
        return active?.methods.GetValueOrDefault(method) ?? [];
    }

    public static Method? MethodDeclaring(IReadOnlyList<TypeParameter>? parameters)
    {
        // Extension carriers prepend the block parameters, which several methods can share.
        return parameters is [.., var last]
            ? active?.methodsByBlockParameters.GetValueOrDefault(parameters) ?? active?.methodsByLastParameter.GetValueOrDefault(last)
            : null;
    }

    public static IDisposable For(ConstructedType instance)
    {
        var enclosing = current;
        current = instance;
        return new Scope(() => current = enclosing);
    }

    public static IDisposable For(Method method, IReadOnlyList<IMistType> arguments, Method? answer = null)
    {
        var enclosing = currentMethod;
        currentMethod = new MethodInstance(method, arguments, answer);
        return new Scope(() => currentMethod = enclosing);
    }

    public static ConstructedType? Current()
    {
        return current;
    }

    public static MethodInstance? CurrentMethod()
    {
        return currentMethod;
    }

    public static IReadOnlyList<IMistType>? CopyOf(Method method)
    {
        return currentMethod is { } copy && (ReferenceEquals(copy.Method, method) || ReferenceEquals(copy.Answer, method)) ? copy.Arguments : null;
    }

    public static string? NameOf(ConstructedType constructed)
    {
        return Specializes(constructed.Definition) && IsClosedInstance(constructed, TypeParameterReach.Carried)
            ? Name(constructed)
            : null
            ;
    }

    public static string Name(ConstructedType instance)
    {
        return SpelledName(Shared(instance));
    }

    private static string SpelledName(ConstructedType instance)
    {
        return Name(MistType.StripArity(instance.Definition.Name), Normalized((instance.Definition as IHasTypeParameters)?.TypeParametersList, instance.TypeArguments));
    }

    public static string Name(Method method, IReadOnlyList<IMistType> arguments)
    {
        return Marked(method, Name(OverloadNames.Copied(method), Normalized(ParametersOf(method), arguments)), arguments);
    }

    private static string Marked(Method method, string name, IReadOnlyList<IMistType> arguments)
    {
        var declared = method.SourceDeclaration ?? method;
        return (active?.blocks.IndexAmongAlike(declared, arguments) is { } index ? $"o{index}" : active?.MarkAmongAlike(declared, arguments)) is { } mark ? $"{name}__{mark}" : name;
    }

    // Every use has to spell one name. A call names no closing of the type that declares the method, so an overload that
    // coincides at one of them is named apart at all; an abstract writes its slots once, over its own parameters.
    private string? MarkAmongAlike(Method method, IReadOnlyList<IMistType> arguments)
    {
        return dispatched.NamedSlots(method) switch
        {
            [] => IndexAmongAlike(method, arguments, (left, right) => isOpen(left) || isOpen(right) || isSame(left, right)) is { } index ? $"o{index}" : null,
            [var slot] when dispatched.NamesAlone(slot) => IndexAmongAlike(slot, arguments, isSame) is { } shared ? $"s{shared}" : null,
            _ => null,
        };

        static bool isOpen(IMistType type)
        {
            return TypeParameterReach.Collect(type).Count > 0;
        }

        static bool isSame(IMistType left, IMistType right)
        {
            return EmittedType.IsSame(left, right, interner: null);
        }
    }

    private int? IndexAmongAlike(Method method, IReadOnlyList<IMistType> arguments, Func<IMistType, IMistType, bool> coincides)
    {
        if(method is not { DeclaringBlock: null, DeclaringType: MemberType type } || !methods.ContainsKey(method))
        {
            return null;
        }

        var taken = closedOver(method);
        return type.MethodsList.Exists(other => !ReferenceEquals(other, method) && other.Name == method.Name && methods.ContainsKey(other)
            && other.TypeParametersList.Count == method.TypeParametersList.Count && other.ParametersList.Count == taken.Count
            && closedOver(other).Zip(taken).All(pair => coincides(pair.First, pair.Second)))
            ? type.MethodsList.IndexOf(method) : null;

        List<IMistType> closedOver(Method overload)
        {
            var closing = TypeSubstitution.ForMethod(overload, arguments);
            return overload.ParametersList.ConvertAll(parameter => closing.Apply(parameter.Type, interner: null));
        }
    }

    public static string Name(string declaredName, IReadOnlyList<IMistType> arguments)
    {
        return $"{declaredName}__{string.Join("__", arguments.Select(Part))}";
    }

    private static IReadOnlyList<IMistType> Normalized(IReadOnlyList<TypeParameter>? parameters, IReadOnlyList<IMistType> arguments)
    {
        var normalized = arguments.ToList();

        for(var ordinal = 0; ordinal < normalized.Count; ordinal++)
        {
            if(parameters is not null && ordinal < parameters.Count && SlotRoutes.IsValueRouted(parameters[ordinal]))
            {
                normalized[ordinal] = parameters[ordinal];
            }
        }

        return normalized;
    }

    private static ConstructedType Normalized(ConstructedType candidate, TypeInterner interner)
    {
        var normalized = Normalized((candidate.Definition as IHasTypeParameters)?.TypeParametersList, candidate.TypeArguments);

        return normalized.Zip(candidate.TypeArguments).All(pair => ReferenceEquals(pair.First, pair.Second))
            ? candidate
            : interner.GetOrCreateConstructedType(candidate.Definition, normalized, candidate.Enclosing);
    }

    private static string Part(IMistType argument)
    {
        return argument is LiftedType { Value: TypePackValue pack }
            ? string.Join("__", [$"P{pack.Elements.Length}", .. pack.Elements.Select(element => Identifier(element.FullyQualifiedName))])
            : Identifier(argument.FullyQualifiedName);
    }

    /// <summary>
    /// What the copy declaring <paramref name="type"/> closes at <paramref name="receiver"/>. A type nested in a copied one
    /// is written again in each copy, closed at the copied type's arguments alone: a parameter of its own stays open there, and
    /// so does a value-routed one of the copied type, whose closings share a copy.
    /// </summary>
    public static TypeSubstitution? ClosingOfCopy(MemberType type, IMistType receiver)
    {
        if(CopiedAround(type) is not { } copied)
        {
            return null;
        }

        var instance = DeclaringConstruction(receiver, type)
            ?? (ReferenceEquals(copied, type) ? null : TypeSubstitution.ForReceiver(receiver as ConstructedType).Apply(type, interner: null) as ConstructedType);

        while(instance is not null && !ReferenceEquals(instance.Definition, copied))
        {
            instance = instance.Enclosing;
        }

        return instance is null ? null : TypeSubstitution.ForReceiver(instance.Enclosing)
            .Extend(TypeSubstitution.ForParameters(copied.TypeParametersList, Normalized(copied.TypeParametersList, instance.TypeArguments)));
    }

    public static bool CoincidesInACopy(Method nested, Func<TypeSubstitution, bool> coincides)
    {
        if(active is not { } plan || nested.DeclaringType is not MemberType declaring || CopiedAround(declaring) is not { } copied || ReferenceEquals(copied, declaring))
        {
            return false;
        }

        if(!plan.coinciding.TryGetValue(nested, out var found))
        {
            found = InstancesOf(copied).Any(instance => ClosingOfCopy(declaring, instance) is { } copy && coincides(copy));
            plan.coinciding[nested] = found;
        }

        return found;
    }

    public static MemberType? CopiedAround(MemberType type)
    {
        var enclosing = type;

        while(enclosing is not null && !Specializes(enclosing))
        {
            enclosing = enclosing.DeclaringType as MemberType;
        }

        return enclosing;
    }

    private static ConstructedType? DeclaringConstruction(IMistType receiver, MemberType declaring)
    {
        receiver = BodyEmitter.Unaliased(receiver);
        var pending = new Queue<IMistType>();
        var seen = new HashSet<IMistType>();
        pending.Enqueue(OptionalUnion.InnerType(receiver) ?? receiver);

        while(pending.TryDequeue(out var next))
        {
            var current = BodyEmitter.Unaliased(next);
            if(!seen.Add(current))
            {
                continue;
            }

            if(current is ConstructedType constructed && ReferenceEquals(constructed.Definition, declaring))
            {
                return constructed;
            }

            if(current is TypeParameter parameter)
            {
                foreach(var constraint in parameter.ConstraintsList.OfType<TypeConstraint>())
                {
                    var bound = BodyEmitter.Unaliased(TypeNameEmitter.Closed(constraint.ConstraintType));
                    if(bound is TypeParameter or ClassType or ConstructedType { Definition: ClassType })
                    {
                        pending.Enqueue(bound);
                    }
                }
            }
            else if(BaseOf(current) is { } baseType)
            {
                pending.Enqueue(baseType);
            }
        }

        return null;
    }

    private static IMistType? BaseOf(IMistType type)
    {
        return (type, type is ConstructedType constructed ? constructed.Definition : type) switch
        {
            (ConstructedType construction, ConcreteType { BaseType: { } baseType })
                => TypeSubstitution.ForReceiver(construction).Apply(baseType, interner: null),
            (_, ConcreteType { BaseType: var baseType }) => baseType,
            _ => null,
        };
    }

    internal static bool FillsSlot(Method method, MemberType type)
    {
        var interner = active?.interner ?? new();
        var pending = new Queue<IMistType>(type.BaseAbstractTypes);
        var visited = new HashSet<string>(StringComparer.Ordinal);

        while(pending.Count > 0)
        {
            var reference = pending.Dequeue();
            var definition = reference is ConstructedType constructed ? constructed.Definition : reference;

            if(definition is not AbstractType abstractType || !visited.Add(abstractType.FullyQualifiedName))
            {
                continue;
            }

            var substitution = TypeSubstitution.ForReceiver(reference as ConstructedType);

            if(abstractType.MethodsList.Exists(slot => slot.Body is null
                && !slot.Modifiers.IsStatic
                && slot.Name == method.Name
                && SlotSignatures.Answers(slot, method, substitution, interner)))
            {
                return true;
            }

            foreach(var baseAbstract in abstractType.BaseAbstractTypes)
            {
                pending.Enqueue(substitution.Apply(baseAbstract, interner));
            }
        }

        return false;
    }

    public static bool IsClosed(IReadOnlyList<IMistType> arguments)
    {
        return arguments.All(argument => TypeParameterReach.Carried(argument).Count == 0);
    }

    private static bool IsClosedInstance(ConstructedType instance, Func<IMistType, IReadOnlyList<TypeParameter>> carried)
    {
        // A construction of a nested generic can carry its enclosing arguments before it has any of its own.
        return instance.Definition is IHasTypeParameters generic && instance.TypeArguments.Count == generic.TypeParametersList.Count
            && (instance.TypeArguments.Count > 0 || instance.Enclosing is not null) && carried(instance).Count == 0;
    }

    private static UnionSpecialization Discover(ProgramModelClass model, DiagnosticBag diagnostics, HashSet<MemberType> respelled, HashSet<Method> refused, ConvertedViews views)
    {
        using var timer = EmissionProfile.Time("UnionSpecialization.Discover");
        if(EmissionProfile.Current is { } profile)
        {
            profile.Program("UnionSpecialization.Discover", model.TypeInterner, $"{profile.Unordered(respelled)}/{profile.Unordered(refused)}/{views.ProfileInput(profile)}");
        }

        var interner = model.TypeInterner;
        SlotLift.InternBounds(interner);
        var carried = new CarriedParameters();
        var typeOwners = new Dictionary<TypeParameter, MemberType>();
        var methodOwners = new Dictionary<TypeParameter, Method>();
        var requiredMethods = new HashSet<Method>(refused);

        // A projected type nothing has read declares no method a body calls, so it has none to specialize.
        var read = model.TypesByFQN.Values.OfType<MemberType>().Where(type => !type.OwesDeclarations && !EmittedSources.IsStored(type)).ToList();

        foreach(var type in model.TypesByFQN.Values.OfType<MemberType>().Where(type => !EmittedSources.IsStored(type)))
        {
            foreach(var parameter in type.TypeParametersList)
            {
                _ = typeOwners.TryAdd(parameter, type);
            }
        }

        foreach(var type in read)
        {
            foreach(var method in type.MethodsList.Concat(type.OperatorsList))
            {
                if(method.TypeParametersList.Count > 0 && NeedsAssociatedStorageSpecialization(method))
                {
                    _ = requiredMethods.Add(method);
                }

                foreach(var parameter in method.TypeParametersList)
                {
                    _ = methodOwners.TryAdd(parameter, method);
                }
            }
        }

        foreach(var block in SourceTypes.ExtensionsOf(model))
        {
            foreach(var method in block.MethodsList.Where(method => method.TypeParametersList.Count > 0))
            {
                if(NeedsAssociatedStorageSpecialization(method) || ProducesAbsenceOfItsParameter(method))
                {
                    _ = requiredMethods.Add(method);
                }

                foreach(var parameter in method.TypeParametersList)
                {
                    _ = methodOwners.TryAdd(parameter, method);
                }
            }
        }

        var dispatched = new DispatchedMethods(model, methodOwners);
        dispatched.RequireSeeded(requiredMethods);
        var blocks = new BlockMethods(model, carried, refused, views);
        var calls = Calls(model, requiredMethods);
        var uses = calls.ToLookup(call => call.Method.SourceDeclaration ?? call.Method, call => call.Arguments);
        var requiredTypes = new HashSet<MemberType>(respelled);
        requiredTypes.UnionWith(PackedDeclarations(read));
        foreach(var op in read.SelectMany(type => type.OperatorsList)
            .Where(op => op.TypeParametersList.Count > 0))
        {
            _ = requiredMethods.Add(op);
        }

        var erased = model.TypesByFQN.Values.OfType<TypeAlias>().SelectMany(alias => alias.TypeParametersList).ToHashSet();

        var overPackElements = new SortedDictionary<string, (IMistType Type, PackElementType Element)>(StringComparer.Ordinal);

        void require(IMistType type, bool fromCall = false, bool unspelled = false)
        {
            foreach(var parameter in carried.Of(type))
            {
                var declared = TypeParameterReach.Declared(parameter);
                var source = TypeParameterReach.Source(parameter);
                if(typeOwners.TryGetValue(source, out var owner))
                {
                    _ = requiredTypes.Add(owner);
                }
                else if(methodOwners.TryGetValue(fromCall || unspelled ? source : SlotOptionals.Closing(declared), out var method)
                    && (fromCall || (unspelled && parameter is not PackElementType) || method.DeclaringBlock is null || requiredMethods.Contains(method)))
                {
                    _ = requiredMethods.Add(method);
                }
                else if(parameter is PackElementType element && !erased.Contains(element.Pack))
                {
                    _ = overPackElements.TryAdd(TypeDisplay.Mist(type), (type, element));
                }
            }
        }

        void requireEnclosing(IReadOnlyList<TypeParameter> copied)
        {
            foreach(var parameter in copied)
            {
                if(typeOwners.TryGetValue(TypeParameterReach.Declared(parameter), out var owner))
                {
                    _ = requiredTypes.Add(owner);
                }
            }
        }

        var stored = new StoredUnions(model);
        foreach(var union in interner.UnionTypes.ToList())
        {
            if(NeedsSpecialization(union) && !stored.Holds(union))
            {
                require(union, unspelled: OptionalUnion.InnerType(union) is null);
            }
        }

        foreach(var parameter in typeOwners.Keys.Concat(methodOwners.Keys).Where(parameter => OwnedTypes.CanBeLinear(parameter) || parameter.ProjectedOwnership == OwnershipKind.Unrestricted || parameter.DeclaringType is ClassType { DisciplineSlot: not null }))
        {
            require(parameter);
        }

        requiredTypes.UnionWith(read.Select(type => BaseTakingView(type, TypeSubstitution.ForReceiver(null))).OfType<MemberType>());
        requiredTypes.UnionWith(views.Admitted(read));

        foreach(var type in read.Where(type => type.MethodsList.Exists(method => method.EnclosingConditions.Exists(condition => condition.EnclosingParameter?.ProjectedOwnership is null))))
        {
            _ = requiredTypes.Add(type);
        }

        var fillers = new CyclicSlotFillers(interner, calls.Select(call => (call.Method, call.Arguments)));
        var absent = new AbsentArguments(model, uses, NeedsSpecialization);
        var slotCopies = new SlotCopies(model);
        calls = [.. calls, .. slotCopies.Close(calls)];
        do
        {
            var before = -1;

            while(requiredTypes.Count + requiredMethods.Count + blocks.Count != before)
            {
                before = requiredTypes.Count + requiredMethods.Count + blocks.Count;
                slotCopies.Intern(requiredTypes);
                blocks.Reach(calls, parameter => methodOwners.TryGetValue(parameter, out var owner) && requiredMethods.Contains(owner) && views.AsksFrom(owner));
                blocks.Require(requiredTypes, requiredMethods);

                foreach(var constructed in interner.ConstructedTypes.ToList())
                {
                    if(constructed.Definition is MemberType definition && requiredTypes.Contains(definition))
                    {
                        require(constructed, unspelled: true);
                        requireEnclosing(carried.OfCopy(constructed));

                        if(TypeParameterOccurrences.BearsUnknown(constructed))
                        {
                            var closing = TypeSubstitution.ForReceiver(constructed);
                            requiredTypes.UnionWith(views.Admitted(definition, closing));
                            requiredTypes.UnionWith(BaseTakingView(definition, closing) is { } reached ? [reached] : []);
                        }
                    }
                }

                foreach(var call in calls)
                {
                    if(requiredMethods.Contains(call.Method))
                    {
                        var arguments = blocks.Arguments(call);
                        foreach(var argument in arguments)
                        {
                            require(argument, fromCall: true);
                        }

                        requireEnclosing(TypeParameterReach.Copied(call.Method.DeclaringType, arguments));
                    }
                }
            }
        }
        while(dispatched.Require(requiredMethods, uses) || fillers.Require(requiredTypes) || absent.Require(requiredMethods, requiredTypes));

        calls = Dispatched(calls.ConvertAll(call => call with { Arguments = blocks.Arguments(call) }), dispatched);
        var types = requiredTypes.ToDictionary(type => type, _ => new List<ConstructedType>());
        var methods = requiredMethods.ToDictionary(method => method, _ => new List<IReadOnlyList<IMistType>>());
        var seenByDeclaration = new Dictionary<object, HashSet<string>>();
        var sharing = new SharedCopies(interner);
        var units = new Queue<(TypeSubstitution Substitution, IHasTypeParameters Owner, Method? Method)>();
        var conditions = new MemberConditions();
        var growth = new SpecializationGrowth(model, diagnostics, conditions);
        var unions = new InternedMentions<UnionType>(interner.UnionTypes, carried.Of, _ => false);
        var constructions = new InternedMentions<ConstructedType>(interner.ConstructedTypes, carriedBy,
            constructed => constructed.Enclosing is null && constructed.Definition is MemberType { DeclaringType: not null } nested && types.ContainsKey(nested));

        IEnumerable<TypeParameter> carriedBy(ConstructedType constructed)
        {
            return constructed.Definition is MemberType definition && types.ContainsKey(definition)
                ? carried.Of(constructed).Concat(carried.OfCopy(constructed))
                : carried.Of(constructed);
        }

        IEnumerable<TypeParameter> openIn(Method method, IReadOnlyList<IMistType> arguments)
        {
            return TypeParameterReach.Copied(method.DeclaringType, arguments).Concat(arguments.SelectMany(TypeParameterReach.Spelled)
                .Where(parameter => typeOwners.TryGetValue(TypeParameterReach.Source(parameter), out var owner) && types.ContainsKey(owner)));
        }

        var mentions = new EmittedMentions(model, declaration => declaration switch
        {
            MemberType type when types.TryGetValue(type, out var closings) => closings.Count,
            Method method when methods.TryGetValue(method, out var copies) => copies.Count,
            _ => null,
        }, node => BlockMethods.UseIn(node) is { } use ? use.NameOver(blocks.Arguments(use)) : null);
        var unwritten = new List<(ConstructedType Construction, (TypeSubstitution, IHasTypeParameters, Method?) Unit)>();

        bool isWritten(ConstructedType constructed)
        {
            return carried.OfCopy(constructed).Any(parameter => typeOwners.TryGetValue(TypeParameterReach.Source(parameter), out var owner) && mentions.Writes(owner, constructed));
        }

        HashSet<string> seen(object declaration)
        {
            if(!seenByDeclaration.TryGetValue(declaration, out var names))
            {
                names = new HashSet<string>(StringComparer.Ordinal);
                seenByDeclaration[declaration] = names;
            }

            return names;
        }

        void admitType(ConstructedType closing)
        {
            if(closing.Definition is not MemberType definition
                || !types.TryGetValue(definition, out var list)
                || !IsClosedInstance(closing, carried.Of)
                || carried.OfCopy(closing).Count > 0
                || HoldsUnspelled(closing)
                || !seen(definition).Add(InstanceKey(closing)))
            {
                return;
            }

            var candidate = Normalized(closing, interner);
            list.Add(candidate);

            var substitution = TypeSubstitution.ForReceiver(candidate);
            units.Enqueue((substitution, definition, null));

            foreach(var method in definition.MethodsList)
            {
                foreach(var arguments in methods.GetValueOrDefault(method) ?? [])
                {
                    units.Enqueue((
                        substitution.Extend(TypeSubstitution.ForMethod(method, arguments)),
                        definition, method));
                }
            }

            foreach(var unnamed in sharing.Admitted(candidate, list))
            {
                admitType(unnamed);
            }
        }

        void admitMethod(Method method, IReadOnlyList<IMistType> closing)
        {
            if(!methods.TryGetValue(method, out var list)
                || openIn(method, closing).Any()
                || !seen(method).Add(Name(method.Name, Normalized(blocks.ParametersOf(method), closing))))
            {
                return;
            }

            var parameters = blocks.ParametersOf(method);
            var arguments = Normalized(parameters, closing);
            list.Add(arguments);

            var own = TypeSubstitution.ForParameters(parameters, arguments);

            if(method.DeclaringType is MemberType declaring && types.TryGetValue(declaring, out var instances))
            {
                foreach(var instance in instances)
                {
                    units.Enqueue((
                        TypeSubstitution.ForReceiver(instance).Extend(own),
                        declaring, method));
                }
            }
            else
            {
                units.Enqueue((own, method, null));
            }
        }

        // A closing found later can emit the member that writes a construction no emitted member wrote before it.
        bool resumes()
        {
            foreach(var entry in unwritten.Where(entry => isWritten(entry.Construction)).ToList())
            {
                _ = unwritten.Remove(entry);
                units.Enqueue(entry.Unit);
            }

            return units.Count > 0;
        }

        foreach(var constructed in interner.ConstructedTypes.ToList())
        {
            admitType(constructed);
        }

        foreach(var call in calls.Where(call => call.Admits(call.Arguments)))
        {
            admitMethod(call.Method, call.Arguments);
        }

        var reaching = calls.Where(call => methods.ContainsKey(call.Method))
            .Select(call => (Call: call, Parameters: openIn(call.Method, call.Arguments).Select(TypeParameterReach.Source).ToHashSet()))
            .Where(entry => entry.Parameters.Count > 0)
            .ToList();

        while(!growth.Unbounded && (units.Count > 0 || resumes()))
        {
            var unit = units.Dequeue();
            var (substitution, owner, methodOwner) = unit;
            var ownerParameters = blocks.ParametersOf(owner);
            var ownerState = growth.State(owner, ownerParameters, substitution);
            var sourceStates = ownerParameters.ToDictionary(parameter => parameter, _ => ownerState);
            if(methodOwner is not null)
            {
                var methodState = growth.State(methodOwner, methodOwner.TypeParametersList, substitution);
                foreach(var parameter in methodOwner.TypeParametersList)
                {
                    sourceStates.Add(parameter, methodState);
                }
            }

            var writer = owner as MemberType;
            var excluded = conditions.Excluded(writer, substitution);
            bool isExcluded(object name)
            {
                return excluded.Count > 0 && mentions.IsWrittenOnlyBy(writer!, name, excluded);
            }

            foreach(var union in unions.Of(sourceStates.Keys).Where(union => conditions.Admit(union, substitution) && !isExcluded(union.FullyQualifiedName)))
            {
                _ = substitution.Apply(union, interner);
            }

            foreach(var constructed in constructions.Of(sourceStates.Keys).Where(constructed => !blocks.IsOnlyInAnother(owner, constructed) && conditions.Admit(constructed, substitution)
                && !isExcluded(constructed.FullyQualifiedName)))
            {
                var isOpen = carried.Of(constructed).Any(parameter => sourceStates.ContainsKey(TypeParameterReach.Source(parameter)));
                if(!isOpen && carriedBy(constructed).Any(parameter => sourceStates.ContainsKey(TypeParameterReach.Source(parameter))))
                {
                    isOpen = isWritten(constructed);
                    if(!isOpen)
                    {
                        unwritten.Add((constructed, unit));
                    }
                }

                var gainsEnclosing = constructed.Enclosing is null
                    && constructed.Definition is MemberType { DeclaringType: { } declaring } nested
                    && types.ContainsKey(nested)
                    && substitution.EnclosingInstantiation(declaring, interner: null) is not null;
                if((isOpen || gainsEnclosing) && substitution.Apply(constructed, interner) is ConstructedType closed)
                {
                    if(isOpen && closed.Definition is MemberType definition && types.ContainsKey(definition)
                        && IsClosedInstance(closed, carried.Of))
                    {
                        var parameters = definition.TypeParametersList;
                        var closing = TypeSubstitution.ForReceiver(closed.Enclosing).Extend(TypeSubstitution.ForParameters(parameters, Normalized(parameters, closed.TypeArguments)));
                        if(growth.Reaches(definition, constructed.TypeArguments, closing, substitution, sourceStates))
                        {
                            break;
                        }
                    }

                    admitType(closed);
                }
            }

            if(growth.Unbounded)
            {
                break;
            }

            foreach(var (call, parameters) in reaching)
            {
                var (method, arguments, _) = call;
                if(parameters.Overlaps(sourceStates.Keys) && !blocks.IsOnlyInAnother(owner, call) && arguments.All(argument => conditions.Admit(argument, substitution)) && !isExcluded(call.NameOver(arguments)))
                {
                    var closed = arguments.Select(argument => substitution.Apply(argument, interner)).ToList();

                    if(!call.Admits(closed))
                    {
                        continue;
                    }

                    var parametersOfMethod = blocks.ParametersOf(method);
                    if(IsClosed(closed) && growth.Reaches(method, arguments, TypeSubstitution.ForParameters(parametersOfMethod, closed), substitution, sourceStates, parametersOfMethod))
                    {
                        break;
                    }

                    admitMethod(method, closed);
                }
            }
        }

        var extensionNodes = SourceTypes.ExtensionsOf(model)
            .SelectMany(block => block.TypeParametersList.Select(parameter => (parameter, node: (SyntaxNode?)block.DeclarationNode))
                .Concat(block.MethodsList.SelectMany(method => method.TypeParametersList
                    .Select(parameter => (parameter, node: method.DeclarationNode ?? block.DeclarationNode)))))
            .Where(entry => entry.node is not null)
            .ToDictionary(entry => entry.parameter, entry => entry.node!);

        foreach(var (written, (type, element)) in overPackElements)
        {
            if(((element.Pack.DeclaringType as MemberType)?.DeclarationNode ?? extensionNodes.GetValueOrDefault(element.Pack)) is { } node)
            {
                diagnostics.ReportAtNodeTyped(BackendDiagnostics.UnionOverPackElement, node, null, DiagnosticSnapshot.Type(type, written), new NameValue(element.Name), new NameValue(element.Pack.Name));
            }
            else
            {
                diagnostics.ReportTyped(
                    BackendDiagnostics.UnionOverPackElement, new ExternalLocation(type.Assembly.Name, type.FullyQualifiedName),
                    DiagnosticSnapshot.Type(type, written), new NameValue(element.Name), new NameValue(element.Pack.Name));
            }
        }

        foreach(var (definition, closings) in types)
        {
            _ = closings.RemoveAll(closing => sharing.Copies.ContainsKey((definition, SpelledName(closing))));
        }

        return new UnionSpecialization(types, methods, blocks, dispatched, interner, sharing.Copies, growth.Unbounded);
    }

    // A creation naming such a closing routes its declaration by value, so on the carrier route no object is an instance of it.
    private static bool HoldsUnspelled(ConstructedType closing)
    {
        return SlotSensitivity.Constructed(closing).Any(each => SlotBases.Asked(each) is { Definition: MemberType definition }
            && (!SlotBases.Erases(definition) || (ReferenceEquals(each, closing) && SlotBases.Has(definition)))
            && !definition.TypeParametersList.Exists(SlotRoutes.IsValueRouted));
    }

    internal static string InstanceKey(ConstructedType instance)
    {
        return instance.Enclosing is { } enclosing ? $"{InstanceKey(enclosing)}.{Name(instance)}" : Name(instance);
    }

    private static string Identifier(string name)
    {
        return new string([.. name.Select(character => char.IsLetterOrDigit(character) ? character : '_')]);
    }

    internal sealed record MethodInstance(Method Method, IReadOnlyList<IMistType> Arguments, Method? Answer = null);

    private sealed class Scope(Action restore) : IDisposable
    {
        public void Dispose()
        {
            restore();
        }
    }
}