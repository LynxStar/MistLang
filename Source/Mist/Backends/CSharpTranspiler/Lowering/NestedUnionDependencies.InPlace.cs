using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// A copy that stays in its declaration's place is closed by types written elsewhere, so it may name one its own
/// place cannot reach, or a method's signature may expose one less visible than the method. Every generated file is
/// one assembly, so such a type is granted assembly access and the method's copy is no more visible than that
/// (full-accessibility-model spec Requirement 8.6).
/// </summary>
internal sealed partial class NestedUnionDependencies
{
    public Accessibility CopyAccessibility(Method method, IMistType? owner, Accessibility access)
    {
        var places = Places(owner).ToList();

        return access == Accessibility.Private
            || MethodEmitter.SignatureTypes(method).Select(TypeNameEmitter.Closed).SelectMany(Named).All(type => Covers(type, access, places))
            ? access
            : Accessibility.Internal;
    }

    public bool CanName(IMistType type, MistType owner, ConstructedType? copy)
    {
        var places = new List<IMistType>();
        for(var place = owner; place is not null; place = place.DeclaringType)
        {
            if(copy is not null && ReferenceEquals(copy.Definition, place))
            {
                places.AddRange(Places(copy));
                break;
            }

            if(UnionSpecialization.Specializes(place))
            {
                return true;
            }

            places.Add(place);
        }

        return Named(type).All(named => EmittedSite(named) is not { Specialization.Length: > 0 } || GrantsAssemblyAccess(named) || Reaches(places, named));
    }

    private IEnumerable<IMistType> BeyondReach(
        IReadOnlyCollection<ConstructedType> instances, IReadOnlyCollection<Method> methods, Lazy<ILookup<MistType?, SourceRoot>> bodies)
    {
        foreach(var instance in instances.Where(instance => instance.TypeArguments.Any(NamesRestricted)))
        {
            var places = Places(instance).ToList();
            foreach(var type in Written(instance, bodies.Value, copy: null).SelectMany(Named).Where(type => !Reaches(places, type)))
            {
                yield return type;
            }
        }

        foreach(var method in methods)
        {
            foreach(var arguments in UnionSpecialization.InstancesOf(method).Where(arguments => arguments.Any(NamesRestricted)))
            {
                var holder = HolderOf(method, UnionSpecialization.Name(method, arguments));
                foreach(var owner in holder is null ? Owners(method) : [holder])
                {
                    var closing = TypeSubstitution.ForReceiver(owner as ConstructedType).Extend(UnionSpecialization.Closing(method, arguments));
                    var places = Places(owner).ToList();
                    var access = holder is not null ? Accessibility.Protected : method.DeclaringType is null ? Accessibility.Public : method.Modifiers.Accessibility;
                    var signature = MethodEmitter.SignatureTypes(method).Select(type => closing.Apply(type, interner: null)).SelectMany(Named);
                    foreach(var type in signature.Where(type => !Reaches(places, type) || !Covers(type, access, places)))
                    {
                        yield return type;
                    }

                    var body = bodies.Value[method.DeclaringType].Where(root => ReferenceEquals(root.Member, UnionSpecialization.SourceMember(method)))
                        .SelectMany(root => BodyWalker.DescendantsAndSelf(root.Root)).SelectMany(NamedTypes)
                        .Select(type => closing.Apply(type, interner: null)).SelectMany(Named);
                    foreach(var type in body.Where(type => !Reaches(places, type)))
                    {
                        yield return type;
                    }
                }
            }
        }
    }

    /// <summary>
    /// A default is written again in each type that takes it, which can stand outside the place that lets the abstract name the
    /// types in its body, or the type arguments of its copy.
    /// </summary>
    private IEnumerable<IMistType> RestatedBodies(
        ProgramModelClass model, IReadOnlyCollection<Method> methods, Lazy<ILookup<MistType?, SourceRoot>> bodies)
    {
        var defaults = methods.Where(method => method.Body is not null && SlotFillers.IsDispatched(method)
            && UnionSpecialization.InstancesOf(method).Any(arguments => arguments.Any(NamesRestricted))).ToLookup(method => method.DeclaringType);
        foreach(var type in defaults.Count == 0 ? [] : EmittedSources.Types(model).OfType<ConcreteType>())
        {
            var reached = AbstractInheritance.Reached(AbsorbedAbstracts.WithWithheld(type).Concat(AbsorbedAbstracts.Conformed(type)), interner: null);
            var written = reached.SelectMany(entry => defaults[entry.Definition].SelectMany(method => bodies.Value[method.DeclaringType]
                .Where(root => ReferenceEquals(root.Member, method)).SelectMany(root => BodyTypes(root, entry.Substitution)))).ToList();
            foreach(var named in BeyondReach(type, written))
            {
                yield return named;
            }
        }

        var plain = EmittedSources.Types(model).OfType<AbstractType>().Where(type => type.DeclaringType is not null)
            .SelectMany(type => type.MethodsList.Where(method => method is { Body: not null, Modifiers.IsStatic: false } && !UnionSpecialization.Specializes(method)))
            .Select(method => (Method: method, Types: bodies.Value[method.DeclaringType].Where(root => ReferenceEquals(root.Member, method))
                .SelectMany(root => BodyTypes(root, TypeSubstitution.Empty)).Where(NamesRestricted).ToList()))
            .Where(entry => entry.Types.Count > 0).ToDictionary(entry => entry.Method, entry => entry.Types);
        foreach(var type in plain.Count == 0 ? [] : EmittedSources.Types(model).OfType<ConcreteType>().Where(type => type.BaseAbstractTypes.Count > 0 || type is StructType { BaseType: not null }))
        {
            if(!AbstractInheritance.Reached(AbsorbedAbstracts.WithWithheld(type).Concat(AbsorbedAbstracts.Conformed(type)), interner: null)
                .Any(entry => entry.Definition.MethodsList.Exists(plain.ContainsKey)))
            {
                continue;
            }

            foreach(var entry in DefaultMemberDuplication.For(type, DefaultMemberDuplication.Emitted(type)).Where(entry => entry is { Forwarded: false, Unreached: false, NeedsAsyncStorage: false }))
            {
                var closing = DefaultMemberDuplication.Closing(type, entry);
                foreach(var named in BeyondReach(type, plain.GetValueOrDefault(entry.Method, []).ConvertAll(each => closing.Apply(each, interner: null))).Where(CanWiden))
                {
                    yield return named;
                }
            }
        }
    }

    private IEnumerable<IMistType> BeyondReach(ConcreteType type, List<IMistType> written)
    {
        return (written.Count == 0 ? [] : Sites(type)).SelectMany(site => written.Select(each => site.Receiver.Apply(each, interner: null))
            .SelectMany(Named).Where(named => !Reaches(site.Places, named)));
    }

    private static IEnumerable<IMistType?> Owners(Method method)
    {
        return method.DeclaringType is MemberType owner && UnionSpecialization.Specializes(owner)
            ? UnionSpecialization.InstancesOf(owner)
            : [method.DeclaringType];
    }

    private IEnumerable<IMistType> Places(IMistType? innermost)
    {
        for(var place = innermost; place is not null;)
        {
            yield return place;
            var instance = place as ConstructedType;
            place = instance is not null && Specialized(instance) is not null && (Placement(instance) ?? ForPayload(instance)) is { } placement
                ? (IMistType?)placement.Construction ?? placement.Owner
                : (IMistType?)instance?.Enclosing ?? (Definition(place) as MistType)?.DeclaringType;
        }
    }

    private bool NamesRestricted(IMistType type)
    {
        return Named(type).Any(named => EmittedSite(named) is { Access: Accessibility.Private or Accessibility.Protected });
    }

    private bool Reaches(IEnumerable<IMistType> places, IMistType type)
    {
        return EmittedSite(type) is not { Access: Accessibility.Private or Accessibility.Protected } site
            || places.Any(place => site.IsOwnedBy(Definition(place) as MemberType, place as ConstructedType) || site.IsInheritedBy(place));
    }

    private bool Covers(IMistType type, Accessibility access, List<IMistType> places)
    {
        var levels = places.Select((place, i) => (Access: EmittedAccess(place), Places: places.Skip(i + 1))).Prepend((Access: access, Places: places));

        return EmittedAccess(type) switch
        {
            Accessibility.Public => true,
            Accessibility.Internal => levels.Any(level => level.Access is Accessibility.Internal or Accessibility.Private),
            Accessibility.Private => levels.Any(level => level.Access == Accessibility.Private && Reaches(level.Places, type)),
            _ => levels.Any(level => level.Access is Accessibility.Private or Accessibility.Protected && Reaches(level.Places, type)),
        };
    }

    private Accessibility EmittedAccess(IMistType type)
    {
        return GrantsAssemblyAccess(type) ? Accessibility.Internal : UngrantedAccess(type);
    }

    private Accessibility UngrantedAccess(IMistType type)
    {
        return EmittedSite(type)?.Access
            ?? CarrierVisibility.RestrictInPlace(Declarations.ModifiersOf(Definition(type))?.Accessibility ?? Accessibility.Public, Specialized(type));
    }
}