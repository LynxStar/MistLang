using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

// C# refuses a member whose signature is less accessible than the member, or whose body names a type out of its reach.
internal static class CopyVisibility
{
    public static bool Admits(MemberType declaring, Method method, IReadOnlyList<IMistType> arguments)
    {
        var closing = TypeSubstitution.ForMethod(method, arguments);

        return arguments.All(argument => Sites(argument).All(site => Names(declaring, site)))
            && method.ParametersList.Select(parameter => parameter.Type).Append(method.ReturnType)
                .All(type => Exposes(declaring, closing.Apply(type, interner: null)));
    }

    public static bool AdmitsInAssembly(MemberType declaring, Method method, IReadOnlyList<IMistType> arguments)
    {
        return arguments.SelectMany(Sites).All(site => site.Access is Accessibility.Public or Accessibility.Internal
            || site.Type is not DeclaredType { Assembly.Kind: MistAssemblyKind.Ambient }) || Admits(declaring, method, arguments);
    }

    public static bool Exposes(MemberType declaring, IMistType type)
    {
        return Sites(type).All(site => site.Access switch
        {
            Accessibility.Public => true,
            Accessibility.Internal => Levels(declaring).Any(level => level.Access is Accessibility.Internal or Accessibility.Private),
            Accessibility.Private => Levels(declaring).Any(level => level.Access == Accessibility.Private
                && level.Owner is { } owner && Levels(owner).Any(outer => ReferenceEquals(outer.Type, site.Owner))),
            _ => Levels(declaring).Any(level => level.Access is Accessibility.Private or Accessibility.Protected
                && level.Owner is { } owner && Inherits(owner, site.Owner)),
        });
    }

    private static bool Names(MemberType declaring, Site site)
    {
        return site.Access switch
        {
            Accessibility.Private => Levels(declaring).Any(level => ReferenceEquals(level.Type, site.Owner)),
            Accessibility.Protected => Inherits(declaring, site.Owner),
            _ => true,
        };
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