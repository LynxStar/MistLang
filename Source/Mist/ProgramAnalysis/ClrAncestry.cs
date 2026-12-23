using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The bases and interfaces the C# compiler finds on a type, which are more than Mist converts it to: an <c>int</c> is an
/// <c>IComparable</c> only there. Where some of them are not known, as those of an open type parameter are not, since
/// its closing may have more, <see cref="MayBe"/> answers true.
/// </summary>
internal sealed class ClrAncestry
{
    private const int ClosingsOfOneDefinition = 4;
    private const int TupleSlots = 8;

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

            if(EmittedType.IsValue(current) && declared.TryGetValue("System.ValueType", out var boxed))
            {
                pending.Push(boxed);
            }
        }
    }

    public bool MayBe(IMistType required)
    {
        required = EmittedType.Stored(required, interner);
        return !isComplete || required is TypeParameter || EmittedType.IsRoot(required) || reached.Exists(type => EmittedType.IsSame(type, required, interner)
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

    private bool ArgumentsMayAgree(IMistType type, IMistType required)
    {
        if(ContextKeys.IsOpen(type) || ContextKeys.IsOpen(required) || type is not ConstructedType given
            || required is not ConstructedType { Definition: MemberType definition } taken)
        {
            return true;
        }

        var count = Math.Min(given.TypeArguments.Count, taken.TypeArguments.Count);
        return definition.TypeParametersList.Where(parameter => !parameter.IsDependent && parameter.Ordinal < count)
            .All(parameter => MayAgree(given.TypeArguments[parameter.Ordinal], taken.TypeArguments[parameter.Ordinal], parameter, definition));
    }

    private bool MayAgree(IMistType given, IMistType taken, TypeParameter parameter, MemberType definition)
    {
        return given is ErrorType or NotProjectedType || taken is ErrorType or NotProjectedType || EmittedType.IsSame(given, taken, interner)
            || ((definition.Assembly.Kind != MistAssemblyKind.Ambient || parameter.ClrDeclaresOut || parameter.ClrDeclaresIn)
                && !EmittedType.IsValue(given) && !EmittedType.IsValue(taken));
    }

    private IReadOnlyList<IMistType> Above(IMistType type)
    {
        switch(type)
        {
            case UnknownType:
            case UnionType union when OptionalUnion.IsOptional(union) || !ContextKeys.IsOpen(union):
                return [];

            case EnumType { Assembly.Kind: MistAssemblyKind.Ambient }:
                return Declared("System.Enum");

            // Emitted as a record, whose one interface is the equality of the type with itself.
            case EnumType:
                return [.. Declared("System.IEquatable<>").Select(equality => new ConstructedType(equality, [type]))];

            case ITupleType { ElementTypes: { Count: > 1 } elements }:
                return Known(Tuple(elements).SelectMany(ConversionRelation.Bases));

            case IFunctionType:
                return Declared("System.MulticastDelegate");

            case MemberType or ConstructedType { Definition: MemberType }:
                return AboveMember(type, (MemberType)EmittedType.Definition(type)!);

            default:
                isComplete = false;
                return [];
        }
    }

    private List<IMistType> AboveMember(IMistType type, MemberType definition)
    {
        isComplete &= definition.ClrBases is not null || definition is not ConcreteType { IsIntrinsic: true, Assembly.Kind: MistAssemblyKind.Standard };
        isComplete &= definition is not ConcreteType { BaseUnresolved: true };
        var closing = TypeSubstitution.ForReceiver(type as ConstructedType);
        return Known(ConversionRelation.Bases(type).Concat((definition.ClrBases?.Value ?? []).Select(above => closing.Apply(above, interner))));
    }

    private IEnumerable<IMistType> Tuple(IReadOnlyList<IMistType> elements)
    {
        if(elements.Count < TupleSlots)
        {
            return Declared($"System.ValueTuple<{new string(',', elements.Count - 1)}>").Select(tuple => new ConstructedType(tuple, elements));
        }

        return Tuple([.. elements.Skip(TupleSlots - 1)]).SelectMany(rest => Declared($"System.ValueTuple<{new string(',', TupleSlots - 1)}>")
            .Select(tuple => new ConstructedType(tuple, [.. elements.Take(TupleSlots - 1), rest])));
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