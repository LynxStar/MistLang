using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

// A copy names its type arguments wherever its declaration stands. A type Mist emits can be granted assembly access for that
// (see NestedUnionDependencies), but one from a compiled assembly keeps the access it has.
internal static class CopyVisibility
{
    public static bool Admits(MemberType declaring, Method method, IReadOnlyList<IMistType> arguments)
    {
        var closing = TypeSubstitution.ForMethod(method, arguments);

        return arguments.All(argument => Sites(argument).All(site => IsEmitted(site) || Names(declaring, site.Access, site.Owner)))
            && method.ParametersList.Select(parameter => parameter.Type).Append(method.ReturnType)
                .All(type => Admits(declaring, closing.Apply(type, interner: null)));
    }

    public static bool Admits(MemberType declaring, IMistType type)
    {
        return Sites(type).All(site => IsEmitted(site) || Exposes(declaring, site));
    }

    public static bool AdmitsInAssembly(MemberType declaring, Method method, IReadOnlyList<IMistType> arguments)
    {
        return arguments.SelectMany(Sites).All(site => site.Access is Accessibility.Public or Accessibility.Internal
            || site.Type is not DeclaredType { Assembly.Kind: MistAssemblyKind.Ambient }) || Admits(declaring, method, arguments);
    }

    public static bool Exposes(MemberType declaring, IMistType type)
    {
        return Sites(type).All(site => Exposes(declaring, site));
    }

    public static bool ExposesInAssembly(MemberType declaring, IMistType type)
    {
        return Sites(type).All(site => site.Access is Accessibility.Public or Accessibility.Internal
            || UnionSpecialization.GrantsAssemblyAccess(site.Type) || Exposes(declaring, site));
    }

    private static bool Exposes(MemberType declaring, Site site)
    {
        return site.Access switch
        {
            Accessibility.Public => true,
            Accessibility.Internal => Levels(declaring).Any(level => level.Access is Accessibility.Internal or Accessibility.Private),
            Accessibility.Private => Levels(declaring).Any(level => level.Access == Accessibility.Private
                && level.Owner is { } owner && Levels(owner).Any(outer => ReferenceEquals(outer.Type, site.Owner))),
            _ => Levels(declaring).Any(level => level.Access is Accessibility.Private or Accessibility.Protected
                && level.Owner is { } owner && Inherits(owner, site.Owner)),
        };
    }

    public static bool Names(MemberType declaring, IMistType type)
    {
        return Sites(type).All(site => Names(declaring, site.Access, site.Owner));
    }

    public static bool Names(MemberType declaring, Accessibility access, IMistType? owner)
    {
        return access switch
        {
            Accessibility.Private => Levels(declaring).Any(level => ReferenceEquals(level.Type, owner)),
            Accessibility.Protected => Inherits(declaring, owner),
            _ => true,
        };
    }

    private static bool IsEmitted(Site site)
    {
        return site.Type is DeclaredType { Assembly.HasMistSource: true };
    }

    private static bool Inherits(IMistType declaring, IMistType? owner)
    {
        return Levels(declaring).Any(level => ReferenceEquals(level.Type, owner)
            || Bases(level.Type).Any(type => ReferenceEquals(type, owner)));
    }

    private static IEnumerable<IMistType> Bases(IMistType type)
    {
        var visited = new HashSet<IMistType>(ReferenceEqualityComparer.Instance);
        for(var current = type; current is ConcreteType { BaseType: { } baseType };)
        {
            current = baseType is ConstructedType constructed ? constructed.Definition : baseType;
            if(!visited.Add(current))
            {
                yield break;
            }

            yield return current;
        }
    }

    private static IEnumerable<Site> Sites(IMistType type)
    {
        type = BodyEmitter.Unaliased(type);
        var construction = type as ConstructedType;
        var enclosing = construction?.Enclosing is { } outer ? Sites(outer) : [];

        return Levels(construction?.Definition ?? type).Concat(enclosing).Concat(CarrierVisibility.Parts(type).SelectMany(Sites));
    }

    private static IEnumerable<Site> Levels(IMistType type)
    {
        for(var current = type as DeclaredType; current is not null; current = current.DeclaringType as DeclaredType)
        {
            yield return new Site(current, current.DeclaringType, Declarations.ModifiersOf(current)?.Accessibility ?? Accessibility.Public);
        }
    }

    private sealed record Site(IMistType Type, IMistType? Owner, Accessibility Access);
}