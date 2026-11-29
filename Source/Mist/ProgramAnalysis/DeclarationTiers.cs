using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis;

internal enum SiteKind
{
    Local,
    Parameter,
    OperatorParameter,
    Return,
    CastResult,
    OperatorResult,
    ConstructorResult,
    Field,
    StaticField,
    This,
    Property,
    Indexer,
    IndexerParameter,
    LocalFunctionResult,
    LambdaParameter,
}

internal enum TierFault
{
    NoTierPosition,
    LeaseField,
    TierOnOrdinaryType,
    ParameterNeedsTier,
    RefReturnOfOwnedValue,
    ResultNotOwned,
}

internal sealed record DeclarationSite(
    SiteKind Kind, string Name, IMistType Type, WrittenTier Tier, SyntaxNode? At, bool IsAsync = false, bool StorageRefused = false, string? Member = null);

/// <summary>
/// The one decision over what a declaration wrote (ownership-v3 Requirements 1.4, 1.7, 1.8, 1.11 and 3.1): the
/// first fault that applies wins, so one site gets one complaint. A tier this refuses is honoured by no other rule
/// (<see cref="Honoured"/>, <see cref="Refuses(Parameter, Method?, CloneDerivation)"/>), and a refused result is read
/// as the <c>owned</c> one its fix writes (<see cref="GivesOwned"/>), so no caller is refused for trusting it: one
/// mistake, one diagnostic. A promoted Result local wrote no tier, so it keeps the one the binder gave it.
/// </summary>
internal static class DeclarationTiers
{
    public static TierFault? Judge(DeclarationSite site, CloneDerivation clones)
    {
        if(OwnedTypes.Unwrapped(site.Type) is ErrorType || site.Tier.Tier == Tier.Malformed || site.StorageRefused)
        {
            return null;
        }

        if(site is { Kind: SiteKind.LocalFunctionResult or SiteKind.OperatorResult, Tier.Tier: Tier.Owned })
        {
            return null;
        }

        if(site.Kind is SiteKind.Property or SiteKind.Indexer or SiteKind.IndexerParameter or SiteKind.LocalFunctionResult
                or SiteKind.LambdaParameter or SiteKind.OperatorResult
            && OwnedTypes.IsOwnedValue(site.Type, clones) && !AsyncResults.Refuses(site, clones))
        {
            return TierFault.NoTierPosition;
        }

        if(site is { Kind: SiteKind.Field or SiteKind.StaticField, Tier.Tier: Tier.Borrowed or Tier.Frozen })
        {
            return TierFault.LeaseField;
        }

        if(site.Tier.WritesKeyword && !OwnedTypes.IsOwnedType(site.Type, clones))
        {
            return TierFault.TierOnOrdinaryType;
        }

        if(site is { Kind: SiteKind.Parameter or SiteKind.OperatorParameter, Tier.Tier: Tier.None or Tier.Ref or Tier.RefWithSpecifier }
            && OwnedTypes.IsOwnedValue(site.Type, clones))
        {
            return TierFault.ParameterNeedsTier;
        }

        if(site is { Kind: SiteKind.Return, Tier.Tier: Tier.Ref or Tier.ReadonlyRef } && OwnedTypes.IsOwnedValue(site.Type, clones))
        {
            return TierFault.RefReturnOfOwnedValue;
        }

        if(site is { Kind: SiteKind.Return or SiteKind.CastResult, IsAsync: false, Tier.Tier: Tier.None or Tier.Borrowed or Tier.Frozen }
            && OwnedTypes.IsOwnedValue(site.Type, clones))
        {
            return TierFault.ResultNotOwned;
        }

        return null;
    }

    public static bool Refuses(Parameter parameter, Method? owner, CloneDerivation clones)
    {
        return parameter.DeclarationNode is not null
            && (WrittenTiers.Of(parameter, owner).Tier == Tier.Malformed
                || Judge(DeclarationSites.Site(parameter, owner, parameter.OfIndexer ? SiteKind.IndexerParameter : null), clones) is not null);
    }

    public static bool Refuses(Method method, CloneDerivation clones)
    {
        return method.DeclarationNode is not null && Judge(DeclarationSites.Result(method), clones) is not null;
    }

    public static bool Refuses(Property property, CloneDerivation clones)
    {
        return property.DeclarationNode is not null && Judge(DeclarationSites.Site(property, storageRefused: false), clones) is not null;
    }

    public static bool Refuses(Indexer indexer, CloneDerivation clones)
    {
        return indexer.DeclarationNode is not null && Judge(DeclarationSites.Site(indexer), clones) is not null;
    }

    public static bool RefusesParameter(LocalVariable local, CloneDerivation clones)
    {
        return local.Parameter is { } parameter && Refuses(parameter, owner: null, clones);
    }

    public static bool GivesOwned(Method method)
    {
        return method.Modifiers.IsOwned || method.ReturnOwnership == OwnershipKind.Owned || (Refuses(method, OwnedSlots.Clones) && !RefusesRefReturn(method));
    }

    public static bool RefusesRefReturn(Method method)
    {
        var declared = method.SourceDeclaration ?? method;
        return declared.DeclarationNode is not null && Judge(DeclarationSites.Result(declared), OwnedSlots.Clones) == TierFault.RefReturnOfOwnedValue;
    }

    public static OwnershipKind Honoured(LocalVariable local, CloneDerivation clones)
    {
        if(local.Ownership == OwnershipKind.Unrestricted)
        {
            return OwnershipKind.Unrestricted;
        }

        if(local.Parameter is { } parameter)
        {
            return WrittenTiers.Of(parameter, owner: null).Tier is Tier.RefWithSpecifier or Tier.Malformed || !OwnedTypes.IsOwnedType(local.Type, clones)
                ? OwnershipKind.Unrestricted
                : local.Ownership;
        }

        return local.WrittenOwnership != OwnershipKind.Unrestricted && !OwnedTypes.IsOwnedType(local.Type, clones)
            ? OwnershipKind.Unrestricted
            : local.Ownership;
    }

    public static IMistType? OrdinaryBase(ConcreteType type, CloneDerivation clones)
    {
        return type.BaseType is { } baseType && OwnedTypes.IsOwnedType(type, clones) && !OwnedTypes.IsOwnedType(baseType, clones)
            ? baseType
            : null;
    }

    public static bool Declarable(IMistType? type)
    {
        return DeclarableAlone(type) && UndeclarableBase(type) is null;
    }

    public static bool DeclarableAlone(IMistType? type)
    {
        return Definition(type) is ConcreteType
        {
            IsIntrinsic: false, DeclarationNode: not null, CloneSource: null, Modifiers.IsClrProjected: false, Discipline: not SubstructuralDiscipline.Relevant,
        };
    }

    public static IMistType? UndeclarableBase(IMistType? type)
    {
        return Bases(type).FirstOrDefault(ancestor => !DeclarableAlone(ancestor));
    }

    public static IReadOnlyList<IMistType> Bases(IMistType? type)
    {
        var bases = new List<IMistType>();
        var visited = new HashSet<IMistType>(ReferenceEqualityComparer.Instance);

        for(var current = (Definition(type) as ConcreteType)?.BaseType; current is not null && visited.Add(current); current = (Definition(current) as ConcreteType)?.BaseType)
        {
            if(string.Equals(Definition(current)!.FullyQualifiedName, "System.Object", StringComparison.Ordinal))
            {
                break;
            }

            bases.Add(current);
        }

        return bases;
    }

    public static string OrdinaryBaseRemedy(IMistType ordinary, CloneDerivation? clones = null)
    {
        var name = TypeDisplay.Mist(ordinary);

        if(!DeclarableAlone(ordinary))
        {
            return $"'{name}' cannot be declared owned, so do not derive from it.";
        }

        return UndeclarableBase(ordinary) is { } blocker
            ? $"'{name}' derives from '{TypeDisplay.Mist(blocker)}', which cannot be declared owned, so do not derive from '{name}'."
            : $"{Capitalised(Declaration(ordinary, clones))}, or do not derive from it.";
    }

    /// <summary>
    /// The declaration that makes the type owned and that the program then accepts. A linear class derives only from
    /// linear classes and has only linear subclasses (MIST0573), so a linear field anywhere in its hierarchy, or a linear
    /// subclass, makes every class of it linear; an affine field asks 'affine' only of the class that holds it (MIST0240).
    /// A generic type is judged over every closing the program names, and none is advised where no one constraint
    /// admits them all (MIST0178).
    /// </summary>
    public static string Declaration(IMistType type, CloneDerivation? clones)
    {
        return Declaration(type, clones, [type]) ?? "";
    }

    public static string? Declaration(IMistType type, CloneDerivation? clones, IReadOnlyList<IMistType> closings)
    {
        var named = Definition(type) as ConcreteType;
        var bases = Bases(type).Select(Definition).OfType<ConcreteType>().ToList();
        var family = new HashSet<ConcreteType>(bases, ReferenceEqualityComparer.Instance);
        if(named is not null)
        {
            _ = family.Add(named);
        }

        var subclasses = clones?.Concretes.Where(candidate => !family.Contains(candidate) && Bases(candidate).Select(Definition).OfType<ConcreteType>().Any(family.Contains)).ToList() ?? [];
        if(named is not null && InstanceStorage.Of(named).Any(slot => Joined(slot.Type, closings) is null))
        {
            return null;
        }

        SubstructuralDiscipline held(ConcreteType holder)
        {
            return Holds(holder, ReferenceEquals(holder, named) ? closings : []);
        }

        var linear = family.Concat(subclasses).Any(holder => held(holder) == SubstructuralDiscipline.Linear)
            || subclasses.Any(subclass => subclass.Discipline == SubstructuralDiscipline.Linear);
        string word(ConcreteType holder)
        {
            return linear ? "linear" : held(holder) == SubstructuralDiscipline.Affine ? "affine" : "owned";
        }

        var own = named is null ? "owned" : word(named);
        var declared = new List<(string Name, string Word)> { ($"'{DeclaredName(type)}'", own) };
        declared.AddRange(bases.All(ancestor => word(ancestor) == own) ? bases.Count == 0 ? [] : [("its base classes", own)]
            : bases.Select(ancestor => ($"'{DeclaredName(ancestor)}'", word(ancestor))));
        declared.AddRange(subclasses.Where(subclass => linear ? subclass.Discipline != SubstructuralDiscipline.Linear
                : held(subclass) == SubstructuralDiscipline.Affine && subclass.Discipline is not (SubstructuralDiscipline.Affine or SubstructuralDiscipline.Linear))
            .Select(subclass => ($"'{DeclaredName(subclass)}'", word(subclass))));
        var groups = declared.GroupBy(entry => entry.Word).Select(group => $"{Listed(group.Select(entry => entry.Name).ToList())} '{group.Key}'");
        return $"declare {string.Join(" and ", groups)}{AlsoNeeded(type, clones, closings)}";
    }

    private static string Listed(IReadOnlyList<string> names)
    {
        return names.Count == 1 ? names[0] : $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}";
    }

    public static string Capitalised(string text)
    {
        return text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
    }

    private static SubstructuralDiscipline Holds(ConcreteType holder, IReadOnlyList<IMistType> closings)
    {
        return UnionMembers.Strictest(InstanceStorage.Of(holder).Select(slot => Joined(slot.Type, closings) ?? SubstructuralDiscipline.None)
            .Where(discipline => discipline is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine));
    }

    private static SubstructuralDiscipline? Joined(IMistType slot, IReadOnlyList<IMistType> closings)
    {
        var found = (closings.Count == 0 ? [OwnedTypes.DisciplineOf(slot)] : closings.Select(closing => OwnedTypes.DisciplineOf(Closed(slot, closing))))
            .Select(discipline => discipline is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine ? discipline : SubstructuralDiscipline.None)
            .Distinct().ToList();
        return found.Count == 1 ? found[0] : found.Contains(SubstructuralDiscipline.None) ? null : SubstructuralDiscipline.Affine;
    }

    private static IMistType Closed(IMistType type, IMistType? closing)
    {
        return closing is ConstructedType constructed ? TypeSubstitution.ForReceiver(constructed).Apply(type, interner: null) : type;
    }

    public static string DeclaredName(IMistType type)
    {
        return TypeDisplay.Mist(Definition(type)!);
    }

    /// <summary>
    /// What else declaring the type and its bases owned asks for: each field an owned type cannot hold (MIST0237) is named,
    /// in those types and in every subclass that becomes owned with them (Requirement 1.2), so the advice, followed, is not
    /// refused at the next field. A type parameter is constrained by the discipline of the argument the type is named with.
    /// </summary>
    public static string AlsoNeeded(IMistType type, CloneDerivation? clones, IReadOnlyList<IMistType> closings)
    {
        if(clones is null)
        {
            return "";
        }

        var named = Definition(type) as ConcreteType;
        var family = new HashSet<ConcreteType>(new[] { Definition(type) }.Concat(Bases(type).Select(Definition)).OfType<ConcreteType>(), ReferenceEqualityComparer.Instance);
        var owned = family.Concat(clones.Concretes.Where(candidate => !family.Contains(candidate)
            && Bases(candidate).Select(Definition).OfType<ConcreteType>().Any(family.Contains)));
        var needed = owned.SelectMany(holder => InstanceStorage.Of(holder).Select(slot => (Holder: holder, Slot: slot)))
            .Where(held => OwnedFieldTypes.WhyRefused(held.Slot.Type, clones) is not null)
            .Select(held => OwnedTypes.Unwrapped(held.Slot.Type) is TypeParameter parameter
                ? $"constrain '{parameter.Name}' '{Word(Joined(held.Slot.Type, ReferenceEquals(held.Holder, named) ? closings : []))}'"
                : $"change the type of {(held.Slot.Property is null ? "field" : "property")} '{held.Slot.Name}'{(ReferenceEquals(held.Holder, named) ? "" : $" of '{TypeDisplay.Mist(held.Holder)}'")}")
            .Distinct(StringComparer.Ordinal).ToList();
        return needed.Count == 0 ? "" : $" and {string.Join(" and ", needed)}";
    }

    public static string Constraint(IMistType argument)
    {
        return Word(OwnedTypes.DisciplineOf(argument));
    }

    private static string Word(SubstructuralDiscipline? discipline)
    {
        return discipline switch
        {
            SubstructuralDiscipline.Linear => "linear",
            SubstructuralDiscipline.Affine => "affine",
            _ => "owned",
        };
    }

    public static bool InheritsThroughRefusedBase(IMistType receiver, object member, CloneDerivation clones)
    {
        var declaring = member switch
        {
            Method method => method.DeclaringType,
            Property property => property.DeclaringType,
            Indexer indexer => indexer.DeclaringType,
            _ => null,
        };

        if(declaring is null || string.Equals(declaring.FullyQualifiedName, "System.Object", StringComparison.Ordinal))
        {
            return false;
        }

        var refused = false;
        var visited = new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance);

        for(var current = Definition(OwnedTypes.Unwrapped(receiver)) as ConcreteType; current is not null && visited.Add(current); current = Definition(current.BaseType) as ConcreteType)
        {
            if(refused && ReferenceEquals(current, Definition(declaring)))
            {
                return true;
            }

            refused = refused || OrdinaryBase(current, clones) is not null;
        }

        return false;
    }

    private static IMistType? Definition(IMistType? type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }

    public static string ValidTiers(SiteKind kind)
    {
        return kind == SiteKind.OperatorParameter
            ? "'owned', 'borrowed' or 'frozen'"
            : "'owned', 'borrowed', 'borrowed ref', 'frozen' or 'readonly ref'";
    }
}