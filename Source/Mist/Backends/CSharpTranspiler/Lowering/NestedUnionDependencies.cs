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

internal sealed class NestedUnionDependencies
{
    private readonly Dictionary<(IMistType Definition, string Name), NestedUnionPlacement> placements = [];
    private readonly HashSet<(IMistType Definition, string Name)> protectedDependencies = [];

    public NestedUnionDependencies(ProgramModelClass model, IEnumerable<ConstructedType> instances)
    {
        var nested = instances.Where(instance => ((MemberType)instance.Definition).DeclaringType is not null).ToList();
        var pending = new Queue<(ConstructedType Instance, NestedUnionPlacement Placement)>();
        foreach(var instance in nested)
        {
            if(NestedUnionPlacement.ForPayload(instance) is { } placement)
            {
                pending.Enqueue((instance, placement));
            }
        }

        if(pending.Count == 0)
        {
            return;
        }

        var known = nested.Where(instance => ((MemberType)instance.Definition).Modifiers.Accessibility
            is Accessibility.Private or Accessibility.Protected).ToDictionary(Key);
        var bodies = SourceBodies.Of(model).ToLookup(root => root.Owner);
        // A private copy can be shared by several relocated bodies, so its scope can only move outward.
        while(pending.TryDequeue(out var work))
        {
            var placement = Placement(work.Instance) ?? work.Placement;
            var definition = (MemberType)work.Instance.Definition;
            var sourceSite = new CarrierVisibility.Site((MemberType)definition.DeclaringType!, work.Instance.Enclosing, definition.Modifiers.Accessibility);
            var destinationSite = new CarrierVisibility.Site(placement.Owner, placement.Construction, placement.Access);
            var substitution = TypeSubstitution.ForReceiver(work.Instance);
            var signatures = NestedUnionPlacement.SignatureTypes(definition, exposedOnly: false)
                .Select(type => substitution.Apply(type, interner: null));
            var bodyTypes = InPlaceDefinitions(definition).SelectMany(owner => bodies[owner]).SelectMany(root => BodyTypes(root, substitution));
            var written = signatures.Concat(bodyTypes);
            foreach(var use in written.SelectMany(SlotSensitivity.Constructed).Select(Key).Distinct())
            {
                if(!known.TryGetValue(use, out var dependency))
                {
                    continue;
                }

                var member = (MemberType)dependency.Definition;
                if(member.Modifiers.Accessibility == Accessibility.Protected)
                {
                    var original = new CarrierVisibility.Site((MemberType)member.DeclaringType!, dependency.Enclosing, Accessibility.Protected);
                    if(sourceSite.CanName(original, Accessibility.Protected)
                        && !original.IsInheritedBy(work.Instance) && !destinationSite.CanName(original, Accessibility.Protected)
                        && CarrierVisibility.Restrict(Accessibility.Protected, dependency) == Accessibility.Protected)
                    {
                        _ = protectedDependencies.Add(use);
                    }
                }
                else if(SkipsOwner(dependency, definition, placement)
                    && NestedUnionPlacement.ForDependency(dependency, placement) is { } destination
                    && (Placement(dependency) is not { } previous || !Reaches(destination, previous)))
                {
                    placements[use] = destination;
                    pending.Enqueue((dependency, destination));
                }
            }
        }
    }

    public NestedUnionPlacement? Placement(ConstructedType instance)
    {
        return placements.Count == 0 ? null : placements.GetValueOrDefault(Key(instance));
    }

    public bool GrantsAssemblyAccess(ConstructedType instance)
    {
        return protectedDependencies.Count != 0 && protectedDependencies.Contains(Key(instance));
    }

    private static IEnumerable<MemberType> InPlaceDefinitions(MemberType definition)
    {
        yield return definition;
        foreach(var nested in definition.NestedTypes.OfType<MemberType>().Where(type => !UnionSpecialization.Specializes(type)).SelectMany(InPlaceDefinitions))
        {
            yield return nested;
        }
    }

    private static bool SkipsOwner(ConstructedType dependency, MemberType caller, NestedUnionPlacement placement)
    {
        var owner = ((MemberType)dependency.Definition).DeclaringType;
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

    private static IEnumerable<IMistType> BodyTypes(SourceRoot root, TypeSubstitution receiver)
    {
        var types = BodyWalker.DescendantsAndSelf(root.Root).SelectMany(NamedTypes).ToList();
        if(root.Member is Method method && UnionSpecialization.Specializes(method))
        {
            return UnionSpecialization.InstancesOf(method).SelectMany(arguments =>
            {
                var closed = receiver.Extend(TypeSubstitution.ForMethod(method, arguments));
                return types.Select(type => closed.Apply(type, interner: null));
            });
        }

        return types.Select(type => receiver.Apply(type, interner: null));
    }

    private static IEnumerable<IMistType> NamedTypes(object node)
    {
        return node switch
        {
            LocalDeclarationStatement local => [local.Local.Type],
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

    private static (IMistType Definition, string Name) Key(ConstructedType instance)
    {
        return (instance.Definition, UnionSpecialization.InstanceKey(instance));
    }
}