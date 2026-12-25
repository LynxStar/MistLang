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
/// A top-level copy closed by a protected type of a .NET class, or an extension block's method copied for one. Nothing can
/// widen that type, so only a Mist class that derives from the .NET class can hold the copy. It is placed only where one such
/// class reaches every use of it: two classes would each declare a C# type, with statics of its own and no identity with the
/// other's objects. <see cref="Divided"/> names the classes that need one between them (<see cref="SharedBases"/>). A copy
/// that still has no such class stays at the top level and takes the protected types as parameters (<see cref="ConfinedParts"/>).
/// </summary>
internal sealed partial class NestedUnionDependencies
{
    private readonly Dictionary<(object Definition, string Name), ClassType> heldCopies = [];
    private readonly HashSet<(object Definition, string Name)> opened = [];

    public List<IReadOnlySet<ClassType>> Divided { get; } = [];

    public bool IsOpened(ConstructedType instance)
    {
        return opened.Count != 0 && opened.Contains(Key(instance));
    }

    public bool IsOpened(Method method, string name)
    {
        return opened.Contains((method, name));
    }

    public ClassType? HolderOf(Method method, string name)
    {
        return heldCopies.Count == 0 ? null : heldCopies.GetValueOrDefault((method, name));
    }

    public IReadOnlySet<ExtensionBlock> BlocksHeld(Func<ClassType, bool> isHolder)
    {
        return heldCopies.Where(entry => isHolder(entry.Value)).Select(entry => ((Method)entry.Key.Definition).DeclaringBlock!).ToHashSet();
    }

    private void PlaceInherited(
        ProgramModelClass model, IEnumerable<ConstructedType> instances, IReadOnlyCollection<Method> methods, Lazy<ILookup<MistType?, SourceRoot>> bodies)
    {
        var confined = instances.Where(instance => ((MemberType)instance.Definition).DeclaringType is null && AmbientSites(instance).Any()
                && Written(instance, bodies.Value, copy: null).Any(type => AmbientSites(type).Any()))
            .DistinctBy(Key).ToDictionary(Key);
        var extensions = methods.Where(method => method.DeclaringType is null).ToList();
        var closedBy = confined.ToDictionary(entry => (Definition: (object)entry.Key.Definition, entry.Key.Name), entry => (IReadOnlyList<IMistType>)[entry.Value]);
        foreach(var method in extensions)
        {
            foreach(var arguments in UnionSpecialization.InstancesOf(method).Where(arguments => arguments.Any(argument => AmbientSites(argument).Any())))
            {
                var closing = UnionSpecialization.Closing(method, arguments);
                if(WrittenBy(method, bodies.Value).Types.Any(type => AmbientSites(closing.Apply(type, interner: null)).Any()))
                {
                    closedBy[(method, UnionSpecialization.Name(method, arguments))] = arguments;
                }
            }
        }

        if(closedBy.Count == 0)
        {
            return;
        }

        var holders = closedBy.Keys.ToDictionary(key => key, _ => new HashSet<ClassType?>(ReferenceEqualityComparer.Instance));
        var uses = closedBy.Keys.ToDictionary(key => key, _ => new HashSet<(object Definition, string Name)>());
        foreach(var type in EmittedSources.Types(model).OfType<MemberType>())
        {
            var written = DeclaredHere(type).Select(each => (each.Method, new WrittenParts(each.Types, [])))
                .Concat(bodies.Value[type].Select(root => (root.Member as Method, WrittenIn([root])))).ToList();
            foreach(var (places, receiver) in Sites(type))
            {
                var user = Key(places[^1]);
                foreach(var use in written.SelectMany(each => Closings(each.Item1, receiver).SelectMany(each.Item2.Closed)).Where(closedBy.ContainsKey).Distinct())
                {
                    _ = closedBy.ContainsKey(user) ? uses[user].Add(use) : holders[use].Add(Entry(places, closedBy[use]));
                }
            }
        }

        foreach(var method in extensions)
        {
            var written = WrittenBy(method, bodies.Value);
            foreach(var arguments in UnionSpecialization.InstancesOf(method))
            {
                (object, string) user = (method, UnionSpecialization.Name(method, arguments));
                foreach(var use in written.Closed(UnionSpecialization.Closing(method, arguments)).Where(closedBy.ContainsKey))
                {
                    _ = closedBy.ContainsKey(user) ? uses[user].Add(use) : holders[use].Add(null);
                }
            }
        }

        var pending = new Queue<(object Definition, string Name)>(closedBy.Keys);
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

        foreach(var (key, held) in holders)
        {
            if(key.Definition is Method && held is { Count: 1 } only && only.Single() is { } holder)
            {
                heldCopies[key] = holder;
            }
            else if(held.Count != 1 || held.Contains(null))
            {
                _ = opened.Add(key);
            }

            if(held.Count > 1 && !held.Contains(null))
            {
                Divided.Add(held.OfType<ClassType>().ToHashSet());
            }
        }
    }

    private static WrittenParts WrittenBy(Method method, ILookup<MistType?, SourceRoot> bodies)
    {
        var body = WrittenIn(bodies[null].Where(root => ReferenceEquals(root.Member, UnionSpecialization.SourceMember(method))));
        var receiver = method is { Modifiers.IsStatic: false, DeclaringBlock.ResolvedReceiverType: { } extended } ? [extended] : (IEnumerable<IMistType>)[];
        return body with { Types = [.. body.Types, .. Written(method), .. receiver] };
    }

    private static WrittenParts WrittenIn(IEnumerable<SourceRoot> roots)
    {
        var nodes = roots.SelectMany(root => BodyWalker.DescendantsAndSelf(root.Root)).ToList();
        return new([.. nodes.SelectMany(NamedTypes)], [.. nodes.Select(UnionSpecialization.ExtensionCopy).OfType<(Method, IReadOnlyList<IMistType>)>()]);
    }

    private static IEnumerable<TypeSubstitution> Closings(Method? method, TypeSubstitution receiver)
    {
        return method is not null && UnionSpecialization.Specializes(method)
            ? UnionSpecialization.InstancesOf(method).Select(arguments => receiver.Extend(UnionSpecialization.Closing(method, arguments)))
            : [receiver];
    }

    public IReadOnlySet<MistType> InheritedInto(CompilationUnit unit)
    {
        return placements.Where(entry => entry.Key.Definition is MemberType { DeclaringType: null } && unit.Types.Contains(Outermost(entry.Value.Owner)))
            .Select(entry => (MistType)entry.Key.Definition).ToHashSet();
    }

    internal static MistType Outermost(MistType type)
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

    private static ClassType? Entry(List<IMistType> places, IReadOnlyList<IMistType> closedBy)
    {
        var sites = closedBy.SelectMany(AmbientSites).ToList();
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

    private sealed record WrittenParts(List<IMistType> Types, List<(Method Method, IReadOnlyList<IMistType> Arguments)> Calls)
    {
        public IEnumerable<(object Definition, string Name)> Closed(TypeSubstitution closing)
        {
            return Types.Select(type => closing.Apply(type, interner: null)).SelectMany(Named).Select(type => ((object)Key(type).Definition, Key(type).Name))
                .Concat(Calls.Select(call => ((object)call.Method, UnionSpecialization.Name(call.Method, [.. call.Arguments.Select(argument => closing.Apply(argument, interner: null))]))));
        }
    }
}