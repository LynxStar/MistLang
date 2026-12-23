using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The signatures the backend adds to a declared type. Their types come from the type's private members or from a
/// closing, so Mist has judged none of them against the visibility the added member needs.
/// </summary>
internal sealed partial class NestedUnionDependencies
{
    /// <summary>
    /// The types an <c>internal</c> ancestor factory takes for the struct's own state (<see cref="StructAncestorFactory"/>).
    /// </summary>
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

    public bool Admits(IMistType signature, Accessibility access, IMistType owner)
    {
        var places = Places(owner).ToList();
        return Named(signature).All(type => Admits(type, access, places));
    }

    private IEnumerable<IMistType> Widenable(IEnumerable<IMistType> signature, Accessibility access, List<IMistType> places)
    {
        return signature.SelectMany(Named).Where(type => IsRestricted(type) && !IsRespelled(type) && !Admits(type, access, places) && CanWiden(type));
    }

    private bool Admits(IMistType type, Accessibility access, List<IMistType> places)
    {
        var levels = places.Select((place, i) => (Access: SpelledAccess(place), Places: places.Skip(i + 1))).Prepend((Access: access, Places: places)).ToList();
        var spelled = SpelledAccess(type);

        return spelled == Accessibility.Public
            || (spelled == Accessibility.Internal && levels.Exists(level => level.Access is Accessibility.Internal or Accessibility.Private))
            || (spelled == Accessibility.Private && levels.Exists(level => level.Access == Accessibility.Private && Reaches(level.Places, type)))
            || (UngrantedAccess(type) == Accessibility.Protected && !IsRespelled(type) && levels.Exists(level =>
                (level.Access == Accessibility.Private && Reaches(level.Places, type))
                || (level.Access == Accessibility.Protected && Reaches(level.Places.Take(1), type))));
    }

    private Accessibility SpelledAccess(IMistType type)
    {
        return IsRespelled(type) ? StructAccessibility.Of(Accessibility.Protected, ((DeclaredType)Definition(type)).DeclaringType, type) : EmittedAccess(type);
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
}