using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using CompilationUnit = Mist.ProgramModel.Model.CompilationUnit;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// A top-level copy closed by a protected type of a .NET class. Nothing can widen that type, so only a Mist class that derives
/// from the .NET class can hold the copy. It is placed only where one such class reaches every use of it: two classes would each
/// declare a C# type, with statics of its own and no identity with the other's objects.
/// </summary>
internal sealed partial class NestedUnionDependencies
{
    private void PlaceInherited(
        ProgramModelClass model, IEnumerable<ConstructedType> instances, IReadOnlyCollection<Method> methods, Lazy<ILookup<MistType?, SourceRoot>> bodies)
    {
        var confined = instances.Where(instance => ((MemberType)instance.Definition).DeclaringType is null && AmbientSites(instance).Any()
                && Written(instance, bodies.Value, copy: null).Any(type => AmbientSites(type).Any()))
            .DistinctBy(Key).ToDictionary(Key);
        if(confined.Count == 0)
        {
            return;
        }

        var holders = confined.Keys.ToDictionary(key => key, _ => new HashSet<ClassType?>(ReferenceEqualityComparer.Instance));
        var uses = confined.Keys.ToDictionary(key => key, _ => new HashSet<(IMistType Definition, string Name)>());
        foreach(var type in SourceTypes.Of(model).OfType<MemberType>())
        {
            var bodyTypes = bodies.Value[type].Select(root => (root.Member as Method, Types: BodyWalker.DescendantsAndSelf(root.Root).SelectMany(NamedTypes).ToList()));
            var written = DeclaredHere(type).Concat(bodyTypes).ToList();
            foreach(var (places, receiver) in Sites(type))
            {
                var user = Key(places[^1]);
                foreach(var use in written.SelectMany(each => Closed(each.Types, each.Item1, receiver)).SelectMany(Named).Select(Key).Where(confined.ContainsKey).Distinct())
                {
                    _ = confined.ContainsKey(user) ? uses[user].Add(use) : holders[use].Add(Entry(places, confined[use]));
                }
            }
        }

        foreach(var method in methods.Where(method => method.DeclaringType is null))
        {
            var types = bodies.Value[null].Where(root => ReferenceEquals(root.Member, UnionSpecialization.SourceMember(method)))
                .SelectMany(root => BodyWalker.DescendantsAndSelf(root.Root)).SelectMany(NamedTypes).Concat(Written(method)).ToList();
            foreach(var use in Closed(types, method, TypeSubstitution.Empty).SelectMany(Named).Select(Key).Where(confined.ContainsKey))
            {
                _ = holders[use].Add(null);
            }
        }

        var pending = new Queue<(IMistType Definition, string Name)>(confined.Keys);
        while(pending.TryDequeue(out var user))
        {
            foreach(var use in uses[user])
            {
                var known = holders[use].Count;
                holders[use].UnionWith(holders[user]);
                if(holders[use].Count > known)
                {
                    pending.Enqueue(use);
                }
            }
        }

        foreach(var (key, instance) in confined)
        {
            if(holders[key] is { Count: 1 } only && only.Single() is { } holder)
            {
                placements[key] = new(holder, Construction: null, NestedUnionPlacement.InheritedName(instance), Accessibility.Protected);
                if(Named(instance).Any(type => Key(type) != key && EmittedAccess(type) == Accessibility.Internal)
                    || ((MemberType)instance.Definition).Modifiers.Accessibility == Accessibility.Internal)
                {
                    _ = assemblyOnly.Add(key);
                }
            }
        }
    }

    public IReadOnlySet<MistType> InheritedInto(CompilationUnit unit)
    {
        return placements.Where(entry => entry.Key.Definition is MemberType { DeclaringType: null } && unit.Types.Contains(Outermost(entry.Value.Owner)))
            .Select(entry => (MistType)entry.Key.Definition).ToHashSet();
    }

    private static MistType Outermost(MistType type)
    {
        return type.DeclaringType is { } declaring ? Outermost(declaring) : type;
    }

    private static IEnumerable<CarrierVisibility.Site> AmbientSites(IMistType type)
    {
        return CarrierVisibility.Restrictions(type).Where(site => site is { Access: Accessibility.Protected, Owner.Assembly.Kind: MistAssemblyKind.Ambient });
    }

    private static IEnumerable<(Method? Method, List<IMistType> Types)> DeclaredHere(MemberType type)
    {
        var concrete = type as ConcreteType;
        IEnumerable<object> storage = [.. type.PropertiesList, .. type.IndexersList, .. concrete?.FieldsList ?? []];
        var constraints = type.TypeParametersList.SelectMany(parameter => parameter.ConstraintsList).OfType<TypeConstraint>().Select(constraint => constraint.ConstraintType);
        var bases = type.BaseAbstractTypes.Concat(concrete?.BaseType is { } basis ? [basis] : []);
        return type.EnumerateDelegates().Select(method => ((Method?)method, Written(method).ToList()))
            .Append((null, storage.SelectMany(Written).Concat(constraints).Concat(bases).ToList()));
    }

    private static ClassType? Entry(List<IMistType> places, ConstructedType copy)
    {
        var sites = AmbientSites(copy).ToList();
        var holder = places.FindLast(place => sites.TrueForAll(site => site.IsInheritedBy(place)));
        var entry = holder as ClassType;
        while(entry?.BaseType is { } parent && Definition(parent) is not DeclaredType { Assembly.Kind: MistAssemblyKind.Ambient })
        {
            entry = parent as ClassType;
        }

        for(MistType? place = entry; place is not null; place = place.DeclaringType)
        {
            if(place is MemberType { TypeParametersList.Count: > 0 })
            {
                return null;
            }
        }

        return entry;
    }
}