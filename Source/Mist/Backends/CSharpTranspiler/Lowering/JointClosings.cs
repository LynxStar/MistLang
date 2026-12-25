using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Whether the program has a closing that involves a type emitted once per closing. C# can name every closing of a
/// generic it declares, so pairing arguments no use joins costs nothing there. A copy exists only for the closings
/// <see cref="UnionSpecialization"/> planned, and a type nested in one is closed there only by what the program
/// closes it with together with that copy (<see cref="DefaultClosings"/>).
/// </summary>
internal sealed class JointClosings(ProgramModelClass model)
{
    private readonly Dictionary<MemberType, HashSet<string>?> nested = new(ReferenceEqualityComparer.Instance);

    public bool Has(IMistType type)
    {
        return SlotSensitivity.Constructed(TypeNameEmitter.Closed(type)).All(HasClosing);
    }

    private bool HasClosing(ConstructedType written)
    {
        if(written.Definition is not MemberType definition || UnionSpecialization.CopiedAround(definition) is not { } copied)
        {
            return true;
        }

        var closing = written.Enclosing is null && definition.DeclaringType is { } declaring
            && TypeSubstitution.ForReceiver(UnionSpecialization.Current()).EnclosingInstantiation(declaring, interner: null) is { } around
                ? new ConstructedType(definition, written.TypeArguments, around) : written;

        if(TypeParameterReach.Spelled(closing).Count > 0)
        {
            return true;
        }

        if(!UnionSpecialization.IsPlanned(closing))
        {
            return false;
        }

        if(ReferenceEquals(copied, definition) || definition.TypeParametersList.Count == 0)
        {
            return true;
        }

        if(!nested.TryGetValue(definition, out var names))
        {
            names = ArrayEnumeration.Unreached(() =>
            {
                using var written = TypeNameEmitter.Unsubstituted();
                return DefaultClosings.Joined(model, definition)?.Select(TypeNameEmitter.Emit).ToHashSet(StringComparer.Ordinal);
            });
            nested[definition] = names;
        }

        return names?.Contains(TypeNameEmitter.Emit(closing)) != false;
    }
}