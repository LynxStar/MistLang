using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The bases and interfaces the C# compiler finds on a type, which are more than Mist converts it to: an <c>int</c> is an
/// <c>IComparable</c> only there. Where some of them are not known, as those of an open type parameter are not, since
/// its closing may have more, <see cref="MayBe"/> answers true. A delegate read from metadata is a function type that
/// remembers it and one written in Mist is the delegate itself, so what is asked for is always put by the delegate's name.
/// <see cref="MayPassAs"/> adds the conversions C# makes of an extension's receiver and of no type argument: to a span,
/// and of a tuple by element.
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
        var pending = new Stack<IMistType>([type, Named(type)]);

        while(pending.TryPop(out var next))
        {
            var current = interner.Emitted.Stored(next, interner);
            if(reached.Exists(earlier => interner.Emitted.IsSame(earlier, current, interner)))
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
                pending.Push(Named(above));
            }

            if(interner.Emitted.IsValue(current) && declared.TryGetValue("System.ValueType", out var boxed))
            {
                pending.Push(boxed);
            }
        }
    }

    public bool MayBe(IMistType required)
    {
        required = Named(interner.Emitted.Stored(required, interner));
        return !isComplete || required is TypeParameter || interner.Emitted.IsRoot(required) || reached.Exists(type => interner.Emitted.IsSame(type, required, interner)
            || (SharesDefinition(type, required) && ArgumentsMayAgree(type, required)));
    }

    public bool MayClose(IMistType open)
    {
        open = Named(open);
        return MayBe(open) || reached.Exists(type => SharesDefinition(type, open)
            || (type, open) is (ITupleType, ITupleType) or (IFunctionType, IFunctionType));
    }

    public bool MayConvertTo(IMistType required)
    {
        return MayBe(required) || reached.Exists(type => MayVary(type, Named(interner.Emitted.Stored(required, interner))));
    }

    public bool MayPassAs(IMistType taken)
    {
        taken = Named(interner.Emitted.Stored(taken, interner));
        return MayConvertTo(taken) || reached.Exists(type => MayView(type, taken) || (interner.Emitted.Elements(type) is { } given
            && interner.Emitted.Elements(taken) is { } slots && given.Count == slots.Count && given.Zip(slots).All(pair => ElementMayPassAs(pair.First, pair.Second))));
    }

    private bool ElementMayPassAs(IMistType given, IMistType taken)
    {
        return new ClrAncestry(given, interner, declared).MayPassAs(taken)
            || (interner.Emitted.NullableValue(given) is { } value && !interner.Emitted.IsValue(taken) && ElementMayPassAs(value, taken));
    }

    private bool MayView(IMistType type, IMistType taken)
    {
        if(taken is not ConstructedType { Definition: var view, TypeArguments: [var element, ..] })
        {
            return false;
        }

        var isReadOnly = Is(view, WellKnownTypes.ReadOnlySpan);
        return type switch
        {
            _ when !isReadOnly && !Is(view, WellKnownTypes.Span) => false,
            ConstructedType { ClrNonVectorArrayRank: null, TypeArguments: [var held, ..] } viewed
                when Is(viewed.Definition, WellKnownTypes.Array) || (isReadOnly && WellKnownTypes.HasErasedLength(viewed.Definition))
                => isReadOnly ? MayRefer(held, element) : MayAgree(held, element, isVariant: false),
            _ => isReadOnly && Is(type, WellKnownTypes.String) && Is(element, WellKnownTypes.Char),
        };
    }

    private static bool Is(IMistType type, WellKnownType known)
    {
        return type.FullyQualifiedName == known.FullyQualifiedName;
    }

    private bool MayVary(IMistType type, IMistType required)
    {
        return (type, required) is (IFunctionType given, IFunctionType taken) && given.ParameterTypes.Count == taken.ParameterTypes.Count
            && MayRefer(given.ReturnType, taken.ReturnType) && taken.ParameterTypes.Zip(given.ParameterTypes).All(pair => MayRefer(pair.First, pair.Second));
    }

    private bool MayRefer(IMistType from, IMistType to)
    {
        return MayAgree(from, to, isVariant: false)
            || (!interner.Emitted.IsValue(from) && !interner.Emitted.IsValue(to) && new ClrAncestry(from, interner, declared).MayConvertTo(to));
    }

    private static IMistType Named(IMistType type)
    {
        return type switch
        {
            FunctionType { ClrDelegateType: { } nominal and not (ErrorType or NotProjectedType) } => Named(nominal),
            FunctionType function => new FunctionType(
                AllNamed(function.ParameterTypes), Named(function.ReturnType), function.IsPure, function.ClrDelegateType),
            ConstructedType constructed => new ConstructedType(constructed.Definition, AllNamed(constructed.TypeArguments),
                constructed.Enclosing is { } enclosing ? (ConstructedType)Named(enclosing) : null, constructed.ClrNonVectorArrayRank),
            ITupleType tuple => new TupleType(AllNamed(tuple.ElementTypes)),
            UnionType union => new UnionType(AllNamed(union.Constituents)),
            _ => type,
        };
    }

    private static IReadOnlyList<IMistType> AllNamed(IReadOnlyList<IMistType> types)
    {
        return [.. types.Select(Named)];
    }

    private bool SharesDefinition(IMistType left, IMistType right)
    {
        var (first, second) = (interner.Emitted.Definition(left), interner.Emitted.Definition(right));
        return ReferenceEquals(first, second) || (first is DeclaredType one && second is DeclaredType other && DistinctDeclarations.NamesOneType(one, other));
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
            .All(parameter => MayAgree(given.TypeArguments[parameter.Ordinal], taken.TypeArguments[parameter.Ordinal],
                definition.Assembly.Kind != MistAssemblyKind.Ambient || parameter.ClrDeclaresOut || parameter.ClrDeclaresIn));
    }

    private bool MayAgree(IMistType given, IMistType taken, bool isVariant)
    {
        return given is ErrorType or NotProjectedType || taken is ErrorType or NotProjectedType || ContextKeys.IsOpen(given) || ContextKeys.IsOpen(taken)
            || interner.Emitted.IsSame(given, taken, interner) || (isVariant && !interner.Emitted.IsValue(given) && !interner.Emitted.IsValue(taken));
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
                return AboveMember(type, (MemberType)interner.Emitted.Definition(type)!);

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