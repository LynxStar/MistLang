using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The signatures the backend adds to a declared type. Their types come from the type's private members or from a
/// closing, so Mist has judged none of them against the visibility the added member needs. A protected type granted
/// assembly access is written <c>protected internal</c>, which <see cref="Spelling"/> records as widened.
/// </summary>
internal sealed partial class NestedUnionDependencies
{
    private IEnumerable<IMistType> FactoryExposures(ProgramModelClass model)
    {
        foreach(var type in SourceTypes.Of(model).OfType<StructType>())
        {
            var state = ConformanceAnalyzer.ReceiverChain(type).SelectMany(link => StructAncestorFactory.OwnState(link.Type)
                .Select(held => link.Substitution.Apply(held, interner: null))).Where(NamesRestricted).ToList();
            foreach(var (places, receiver) in state.Count == 0 ? [] : Sites(type))
            {
                foreach(var named in Widenable(state.Select(held => receiver.Apply(held, interner: null)), Accessibility.Internal, places))
                {
                    yield return named;
                }
            }
        }
    }

    private IEnumerable<IMistType> RestatedExposures(ProgramModelClass model)
    {
        foreach(var type in SourceTypes.Of(model).OfType<ConcreteType>().Where(type => type.BaseAbstractTypes.Count > 0))
        {
            var signatures = AbstractInheritance.Reached(AbsorbedAbstracts.WithWithheld(type), interner: null)
                .SelectMany(reached => reached.Definition.MethodsList.Where(method => method is { Body: not null, Modifiers.IsStatic: false })
                    .SelectMany(MethodEmitter.SignatureTypes).Select(named => reached.Substitution.Extend(TypeSlots.Closing(type, [reached.Definition])).Apply(named, interner: null)))
                .Where(NamesRestricted).ToList();
            foreach(var (places, receiver) in signatures.Count == 0 ? [] : Sites(type))
            {
                foreach(var named in Widenable(signatures.Select(signature => receiver.Apply(signature, interner: null)), Accessibility.Internal, places))
                {
                    yield return named;
                }
            }
        }
    }

    private IEnumerable<IMistType> CrossedExposures()
    {
        return CopyReach.Members().SelectMany(member => Sites(CopyReach.Declaring(member))
            .SelectMany(site => Widenable(Written(member).Select(type => site.Receiver.Apply(type, interner: null)), Accessibility.Internal, site.Places)));
    }

    private IEnumerable<IMistType> QualifiedExposures(ProgramModelClass model)
    {
        foreach(var type in SourceTypes.Of(model).OfType<ConcreteType>())
        {
            var signatures = type.MethodsList.Where(method => method.ImplementedClosing is not null).Concat<object>(type.PropertiesList.Where(property => property.ImplementedClosing is not null))
                .SelectMany(Written).Where(NamesRestricted).ToList();
            foreach(var (places, receiver) in signatures.Count == 0 ? [] : Sites(type))
            {
                foreach(var named in Widenable(signatures.Select(signature => receiver.Apply(signature, interner: null)), Accessibility.Internal, places))
                {
                    yield return named;
                }
            }
        }
    }

    public bool Admits(IMistType signature, Accessibility access, IMistType owner)
    {
        var places = Places(owner).ToList();
        return Named(signature).All(type => Admits(type, access, places));
    }

    public (Accessibility Access, bool IsAssemblyOnly) InheritedAccess(IMistType signature, IMistType owner)
    {
        var places = Places(owner).ToList();
        var refused = Named(signature).Where(type => !Admits(type, Accessibility.Protected, places)).Select(Spell).ToList();
        return refused.TrueForAll(type => type.Access == Accessibility.Internal || type.IsWidened)
            ? (Accessibility.Protected, refused.Count > 0)
            : (Accessibility.Private, false);
    }

    private IEnumerable<IMistType> Widenable(IEnumerable<IMistType> signature, Accessibility access, List<IMistType> places)
    {
        return signature.SelectMany(Named).Where(type => IsRestricted(type) && !IsRespelled(type) && !Admits(type, access, places) && CanWiden(type));
    }

    private bool Admits(IMistType type, Accessibility access, List<IMistType> places)
    {
        var spelled = Spell(type);
        return spelled.Access == Accessibility.Public
            || places.Select((place, i) => (Level: Spell(place), Places: places.Skip(i + 1))).Prepend((Level: new Spelling(access), Places: places))
                .Any(level => Admits(spelled, level.Level, type, level.Places));
    }

    private bool Admits(Spelling type, Spelling level, IMistType named, IEnumerable<IMistType> places)
    {
        var confinesToAssembly = level is { Access: Accessibility.Internal or Accessibility.Private };

        return type.Access switch
        {
            Accessibility.Internal => confinesToAssembly,
            Accessibility.Private => level.Access == Accessibility.Private && Reaches(places, named),
            _ => (type.IsWidened && confinesToAssembly)
                || (level.Access == Accessibility.Private && Reaches(places, named))
                || (level.Access == Accessibility.Protected && (type.IsWidened || !level.IsWidened) && Reaches(places.Take(1), named)),
        };
    }

    private Spelling Spell(IMistType type)
    {
        if(IsRespelled(type))
        {
            return new(StructAccessibility.Of(Accessibility.Protected, ((DeclaredType)Definition(type)).DeclaringType, type));
        }

        var declared = UngrantedAccess(type);
        if(IsAssemblyOnly(type) && (declared == Accessibility.Public || GrantsAssemblyAccess(type)))
        {
            return new(Accessibility.Internal);
        }

        return declared == Accessibility.Protected ? new(declared, GrantsAssemblyAccess(type)) : new(EmittedAccess(type));
    }

    private static bool CanWiden(IMistType type)
    {
        var pending = new Queue<IMistType>([type]);
        var seen = new HashSet<(IMistType Definition, string Name)>();
        while(pending.TryDequeue(out var named))
        {
            if(!IsRestricted(named) || !seen.Add(Key(named)))
            {
                continue;
            }

            var definition = (DeclaredType)Definition(named);
            if(definition.Assembly.Kind == MistAssemblyKind.Ambient)
            {
                return false;
            }

            foreach(var exposed in Exposed(named).SelectMany(Named).Where(exposed => !IsWithin(exposed, definition)))
            {
                pending.Enqueue(exposed);
            }
        }

        return true;
    }

    private IEnumerable<(List<IMistType> Places, TypeSubstitution Receiver)> Sites(MemberType type)
    {
        var within = new List<IMistType>();
        for(MistType? current = type; current is not null; current = current.DeclaringType)
        {
            if(current is MemberType member && UnionSpecialization.Specializes(member))
            {
                return UnionSpecialization.InstancesOf(member)
                    .Select(instance => (within.Concat(Places(instance)).ToList(), TypeSubstitution.ForReceiver(instance)));
            }

            within.Add(current);
        }

        return [(within, TypeSubstitution.Empty)];
    }

    private readonly record struct Spelling(Accessibility Access, bool IsWidened = false);
}