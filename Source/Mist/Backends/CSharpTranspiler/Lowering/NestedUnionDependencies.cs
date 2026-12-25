using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class NestedUnionDependencies
{
    private readonly Dictionary<(IMistType Definition, string Name), NestedUnionPlacement> placements = [];
    private readonly HashSet<(IMistType Definition, string Name)> granted = [];
    private readonly HashSet<(IMistType Definition, string Name)> moving;

    public NestedUnionDependencies(ProgramModelClass model, IReadOnlyCollection<ConstructedType> instances, IReadOnlyCollection<Method> methods,
        IReadOnlyCollection<ConstructedType> moving)
    {
        this.moving = [.. moving.Select(Key)];
        var bodies = new Lazy<ILookup<MistType?, SourceRoot>>(() => EmittedSources.Bodies(model).ToLookup(root => root.Owner));
        PlaceInherited(model, instances, methods, bodies);
        var relocated = Relocate(instances, bodies);
        var widened = new Queue<IMistType>(moving.Count == 0 ? [] : instances.Where(instance => !MovesFurther(instance) && CanMoveFurther(instance)));
        foreach(var (instance, placement, written) in relocated)
        {
            foreach(var type in written.SelectMany(Named).Where(type => !IsNameable(type, instance, placement)))
            {
                Grant(type, widened);
            }
        }

        foreach(var type in BeyondReach(instances, methods, bodies).Concat(RespelledExposures(model)).Concat(FactoryExposures(model)).Concat(RestatedExposures(model)).Concat(QualifiedExposures(model)).Concat(RestatedBodies(model, methods, bodies))
            .Concat(AbsorbedNames(model, bodies)).Concat(CrossedExposures()).Concat(ReachedApart(model)).ToList())
        {
            Grant(type, widened);
        }

        Widen(widened);
        foreach(var type in UnreachedParts(model, bodies).ToList())
        {
            Grant(type, widened);
        }

        Widen(widened);
    }

    private void Widen(Queue<IMistType> widened)
    {
        while(widened.TryDequeue(out var type))
        {
            foreach(var exposed in Exposed(type).SelectMany(Named).Where(exposed => !IsWithin(exposed, Definition(type))))
            {
                Grant(exposed, widened);
            }
        }
    }

    private IEnumerable<(ConstructedType Instance, NestedUnionPlacement Placement, List<IMistType> Written)> Relocate(
        IEnumerable<ConstructedType> instances, Lazy<ILookup<MistType?, SourceRoot>> bodies)
    {
        var nested = instances.Where(instance => ((MemberType)instance.Definition).DeclaringType is not null).ToList();
        var pending = new Queue<(ConstructedType Instance, NestedUnionPlacement Placement)>();
        foreach(var instance in nested)
        {
            if(ForPayload(instance) is { } placement)
            {
                pending.Enqueue((instance, placement));
            }
        }

        if(pending.Count == 0)
        {
            return [];
        }

        var known = nested.Where(instance => ((MemberType)instance.Definition).Modifiers.Accessibility == Accessibility.Private).ToDictionary(Key);
        var relocated = new Dictionary<(IMistType Definition, string Name), (ConstructedType Instance, NestedUnionPlacement Placement, List<IMistType> Written)>();
        // A private copy can be shared by several relocated bodies, so its scope can only move outward.
        while(pending.TryDequeue(out var work))
        {
            var placement = Placement(work.Instance) ?? work.Placement;
            var definition = (MemberType)work.Instance.Definition;
            var written = nested.Where(instance => IsEmittedWithin(instance, work.Instance)).SelectMany(instance => Written(instance, bodies.Value, new(instance)))
                .Concat(Written(work.Instance, bodies.Value, copy: null)).ToList();
            relocated[Key(work.Instance)] = (work.Instance, placement, written);
            foreach(var use in written.SelectMany(SlotSensitivity.Constructed).Select(Key).Distinct())
            {
                if(known.TryGetValue(use, out var dependency)
                    && SkipsOwner(((MemberType)dependency.Definition).DeclaringType, definition, placement)
                    && NestedUnionPlacement.ForDependency(dependency, placement) is { } destination
                    && (Placement(dependency) is not { } previous || !Reaches(destination, previous)))
                {
                    placements[use] = destination;
                    pending.Enqueue((dependency, destination));
                }
            }
        }

        return relocated.Values;
    }

    public NestedUnionPlacement? Placement(ConstructedType instance)
    {
        return placements.Count == 0 ? null : placements.GetValueOrDefault(Key(instance));
    }

    public bool GrantsAssemblyAccess(IMistType type)
    {
        return granted.Count != 0 && granted.Contains(Key(type));
    }

    private void Grant(IMistType type, Queue<IMistType> widened)
    {
        if(EmittedSite(type) is { Access: Accessibility.Private or Accessibility.Protected } && granted.Add(Key(type)))
        {
            widened.Enqueue(type);
        }
    }

    private bool IsEmittedWithin(ConstructedType instance, ConstructedType copy)
    {
        if(instance.Enclosing is null)
        {
            return false;
        }

        var placement = Placement(instance) ?? ForPayload(instance);
        var container = placement is null ? instance.Enclosing : placement.Construction;
        while(container is not null && Specialized(container) is null)
        {
            container = container.Enclosing;
        }

        return container is not null && (Key(container) == Key(copy) || IsEmittedWithin(container, copy));
    }

    private bool IsNameable(IMistType type, ConstructedType caller, NestedUnionPlacement placement)
    {
        if(EmittedSite(type) is not { Access: Accessibility.Private or Accessibility.Protected } site)
        {
            return true;
        }

        var definition = (MemberType)caller.Definition;
        if(site.Access == Accessibility.Private)
        {
            return !SkipsOwner(site.Owner, definition, placement);
        }

        var source = new CarrierVisibility.Site((MemberType)definition.DeclaringType!, caller.Enclosing, definition.Modifiers.Accessibility);
        var destination = new CarrierVisibility.Site(placement.Owner, placement.Construction, placement.Access);
        return !source.CanName(site, Accessibility.Protected) || site.IsInheritedBy(caller) || destination.CanName(site, Accessibility.Protected);
    }

    private CarrierVisibility.Site? EmittedSite(IMistType type)
    {
        var specialized = Specialized(type);
        if(specialized is not null && (Placement(specialized) ?? ForPayload(specialized)) is { } placement)
        {
            return new(placement.Owner, placement.Construction, placement.Access);
        }

        return Definition(type) is DeclaredType { DeclaringType: MemberType owner } definition && Declarations.ModifiersOf(definition) is { } modifiers
            ? new(owner, (type as ConstructedType)?.Enclosing, CarrierVisibility.RestrictInPlace(modifiers.Accessibility, specialized))
            : null;
    }

    private static IEnumerable<IMistType> Named(IMistType type)
    {
        type = BodyEmitter.Unaliased(type);
        var construction = type as ConstructedType;
        var definition = Definition(type);
        if(definition is DeclaredType)
        {
            yield return type;
            if(((IMistType?)construction?.Enclosing ?? definition.DeclaringType) is { } owner)
            {
                foreach(var named in Named(owner))
                {
                    yield return named;
                }
            }
        }

        foreach(var named in CarrierVisibility.Parts(type).SelectMany(Named))
        {
            yield return named;
        }
    }

    private static IEnumerable<IMistType> Exposed(IMistType type)
    {
        var definition = Definition(type);
        var source = (definition as Newtype)?.SourceType;
        var signatures = (source is null ? definition : Definition(source)) is MemberType member
            ? NestedUnionPlacement.SignatureTypes(member, exposedOnly: true) : [];
        var substitution = TypeSubstitution.ForReceiver((source ?? type) as ConstructedType);
        return signatures.Select(signature => substitution.Apply(signature, interner: null)).Concat(source is null ? [] : [source]);
    }

    private static bool IsWithin(IMistType type, IMistType owner)
    {
        for(var current = Definition(type) as MistType; current is not null; current = current.DeclaringType)
        {
            if(ReferenceEquals(current, owner))
            {
                return true;
            }
        }

        return false;
    }

    private static ConstructedType? Specialized(IMistType type)
    {
        return type is ConstructedType constructed && UnionSpecialization.Specializes(constructed.Definition) ? constructed : null;
    }

    private static IMistType Definition(IMistType type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }

    private static IEnumerable<MemberType> InPlaceDefinitions(MemberType definition)
    {
        yield return definition;
        foreach(var nested in definition.NestedTypes.OfType<MemberType>().Where(type => !UnionSpecialization.Specializes(type)).SelectMany(InPlaceDefinitions))
        {
            yield return nested;
        }
    }

    private static bool SkipsOwner(MistType? owner, MemberType caller, NestedUnionPlacement placement)
    {
        for(var skipped = caller.DeclaringType; skipped is not null && skipped != placement.Owner; skipped = skipped.DeclaringType)
        {
            if(ReferenceEquals(skipped, owner))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Reaches(NestedUnionPlacement from, NestedUnionPlacement target)
    {
        var source = new CarrierVisibility.Site(from.Owner, from.Construction, from.Access);
        var destination = new CarrierVisibility.Site(target.Owner, target.Construction, target.Access);
        return source.CanName(destination, target.Access);
    }

    private static IEnumerable<IMistType> Written(ConstructedType instance, ILookup<MistType?, SourceRoot> bodies, NestedUnionPlacement.EmittedCopy? copy)
    {
        var definition = (MemberType)instance.Definition;
        var substitution = TypeSubstitution.ForReceiver(instance);
        var signatures = NestedUnionPlacement.SignatureTypes(definition, exposedOnly: false, copy)
            .Select(type => substitution.Apply(type, interner: null));
        return signatures.Concat(InPlaceDefinitions(definition).SelectMany(owner => bodies[owner])
            .Where(root => copy is null || root.Member is not Method method || NestedUnionPlacement.IsEmitted(method, substitution))
            .SelectMany(root => BodyTypes(root, substitution)));
    }

    private static IEnumerable<IMistType> BodyTypes(SourceRoot root, TypeSubstitution receiver)
    {
        return Closed(BodyWalker.DescendantsAndSelf(root.Root).SelectMany(NamedTypes).ToList(), root.Member as Method, receiver);
    }

    private static IEnumerable<IMistType> Closed(IReadOnlyCollection<IMistType> types, Method? method, TypeSubstitution receiver)
    {
        if(method is not null && UnionSpecialization.Specializes(method))
        {
            return UnionSpecialization.InstancesOf(method).SelectMany(arguments =>
            {
                var closed = receiver.Extend(UnionSpecialization.Closing(method, arguments));
                return types.Select(type => closed.Apply(type, interner: null));
            });
        }

        return types.Select(type => receiver.Apply(type, interner: null));
    }

    internal static IEnumerable<IMistType> NamedTypes(object node)
    {
        return node switch
        {
            LocalDeclarationStatement local => [local.Local.Type],
            ForEachStatement each => [each.Variable.Type],
            LocalFunctionStatement local => MethodEmitter.SignatureTypes(local.Function),
            TypeLiteralExpression literal => [literal.ReferencedType],
            MemberAccessExpression access => [access.Type, .. access.TypeArguments],
            MethodReferenceExpression method => [method.Type, .. method.TypeArguments],
            FunctionReferenceExpression function => [function.Type, .. function.TypeArguments],
            Expression expression => [expression.Type],
            Pattern pattern => [pattern.NarrowedType],
            _ => [],
        };
    }

    private static (IMistType Definition, string Name) Key(IMistType type)
    {
        return (Definition(type), Specialized(type) is { } instance ? UnionSpecialization.InstanceKey(instance) : "");
    }
}