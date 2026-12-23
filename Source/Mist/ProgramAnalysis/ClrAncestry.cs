using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The bases and interfaces the C# compiler finds on a type, which are more than Mist converts it to: an <c>int</c> is an
/// <c>IComparable</c> only there. Where some of them are not known, <see cref="MayBe"/> answers true.
/// </summary>
internal sealed class ClrAncestry
{
    private const int ClosingsOfOneDefinition = 4;

    private readonly List<IMistType> reached = [];
    private readonly TypeInterner interner;
    private readonly IReadOnlyDictionary<string, IMistType> declared;
    private bool isComplete = true;

    public ClrAncestry(IMistType type, TypeInterner interner, IReadOnlyDictionary<string, IMistType> declared)
    {
        this.interner = interner;
        this.declared = declared;
        var pending = new Stack<IMistType>([type]);

        while(pending.TryPop(out var next))
        {
            var current = EmittedType.Stored(next, interner);
            if(reached.Exists(earlier => EmittedType.IsSame(earlier, current, interner)))
            {
                continue;
            }

            if(reached.Count(earlier => SharesDefinition(earlier, current)) > ClosingsOfOneDefinition)
            {
                isComplete = false;
                continue;
            }

            reached.Add(current);
            foreach(var above in Above(current))
            {
                pending.Push(above);
            }
        }
    }

    public bool MayBe(IMistType required)
    {
        required = EmittedType.Stored(required, interner);
        return !isComplete || EmittedType.IsRoot(required) || reached.Exists(type => EmittedType.IsSame(type, required, interner)
            || (SharesDefinition(type, required) && ArgumentsMayAgree(type, required)));
    }

    public bool MayClose(IMistType open)
    {
        return MayBe(open) || reached.Exists(type => SharesDefinition(type, open));
    }

    private static bool SharesDefinition(IMistType left, IMistType right)
    {
        return ReferenceEquals(EmittedType.Definition(left), EmittedType.Definition(right));
    }

    private static bool ArgumentsMayAgree(IMistType type, IMistType required)
    {
        return type is not ConstructedType || required is not ConstructedType { Definition: MemberType { Assembly.Kind: MistAssemblyKind.Ambient } definition }
            || definition.TypeParametersList.Exists(parameter => parameter.ClrDeclaresOut || parameter.ClrDeclaresIn);
    }

    private IReadOnlyList<IMistType> Above(IMistType type)
    {
        switch(type)
        {
            case UnknownType:
            case UnionType union when OptionalUnion.IsOptional(union):
                return [];

            case EnumType { Assembly.Kind: MistAssemblyKind.Ambient }:
                return Declared("System.Enum");

            // Emitted as a record, whose one interface is the equality of the type with itself.
            case EnumType:
                return [.. Declared("System.IEquatable<>").Select(equality => new ConstructedType(equality, [type]))];

            case ITupleType { ElementTypes: { Count: > 1 and < 8 } elements }:
                return Known(Declared($"System.ValueTuple<{new string(',', elements.Count - 1)}>").SelectMany(tuple => ConversionRelation.Bases(new ConstructedType(tuple, elements))));

            case IFunctionType:
                return Declared("System.MulticastDelegate");

            case TypeParameter { HasInvalidConstraints: false } parameter and not (AssociatedType or PackElementType):
                return Known(parameter.ConstraintsList.OfType<TypeConstraint>().Select(constraint => constraint.ConstraintType));

            case MemberType or ConstructedType { Definition: MemberType }:
                return AboveMember(type, (MemberType)EmittedType.Definition(type)!);

            default:
                isComplete = false;
                return [];
        }
    }

    private List<IMistType> AboveMember(IMistType type, MemberType definition)
    {
        isComplete &= definition.ClrBases is not null || definition.Assembly.Kind != MistAssemblyKind.Standard
            || definition is AbstractType { ClrMetadataName: null };
        isComplete &= definition is not (ConcreteType { BaseUnresolved: true } or ConcreteType { CloneSource: not null });
        return Known(ConversionRelation.Bases(type).Concat(definition.ClrBases?.Value ?? []));
    }

    private IReadOnlyList<IMistType> Declared(string name)
    {
        isComplete &= declared.ContainsKey(name);
        return declared.TryGetValue(name, out var type) ? [type] : [];
    }

    private List<IMistType> Known(IEnumerable<IMistType> bases)
    {
        var known = bases.ToList();
        isComplete &= known.RemoveAll(type => type is ErrorType or NotProjectedType) == 0;
        return known;
    }
}