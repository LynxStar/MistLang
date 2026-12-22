using System.Numerics;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The closing a runtime test cannot establish because an argument of it carries an array length:
/// a list of <c>int[4]</c> tests as a list of <c>int[]</c>, and neither the C# type nor a member of the
/// object says which length the list was closed with. A test passes only for a value inside each slot's refinement
/// (runtime-dependent-values Requirement 9.2), so such a test is refused as <see cref="ErasedShape.UnstatedElements"/>
/// refuses a sequence of sized elements, except where the subject's static type already fixes the argument and the
/// C# test decides all that is left to ask. A union's payload is tested whichever entry it came through, so every
/// constituent that could hold a value the C# test takes has to fix the argument, and an unrelated constituent could
/// hold one only through a declared type that descends from both.
/// </summary>
internal static class ErasedArguments
{
    private static readonly IntegralSet EveryLength = new([new IntegralInterval(BigInteger.Zero, int.MaxValue)]);

    [ThreadStatic]
    private static IReadOnlyList<MistType>? declared;

    public static IDisposable Enter(IEnumerable<MistType> types)
    {
        var scope = new Declared(declared);
        declared = [.. types];
        return scope;
    }

    public static IMistType? Unstated(IMistType type, IMistType? subject)
    {
        var tested = ErasedShape.Unwrapped(type);
        var held = subject is null ? null : Present(ErasedShape.Unwrapped(subject));

        if(held is UnionType entries)
        {
            return entries.Constituents.Where(constituent => CouldPass(ErasedShape.Unwrapped(constituent), tested))
                .Select(constituent => Unstated(tested, constituent))
                .FirstOrDefault(found => found is not null);
        }

        switch(tested)
        {
            case ConstructedType sequence when LengthErasure.IsLengthIndexed(sequence):
                return Unstated(sequence.TypeArguments[0],
                    held is ConstructedType source && LengthErasure.IsLengthIndexed(source) ? source.TypeArguments[0] : null);

            case ConstructedType constructed:
                return Arguments(constructed).Any(CarriesLength) && !(held is not null && Fixes(held, constructed)) ? constructed : null;

            case ITupleType tuple:
                var elements = TypeNameEmitter.Expand(tuple.ElementTypes);
                var sources = held is ITupleType known ? TypeNameEmitter.Expand(known.ElementTypes) : [];

                return elements
                    .Select((element, i) => Unstated(element, sources.Count == elements.Count ? sources[i] : null))
                    .FirstOrDefault(found => found is not null);

            case UnionType union when OptionalUnion.InnerType(union) is { } inner:
                return Unstated(inner, held);

            default:
                return null;
        }
    }

    private static bool Fixes(IMistType subject, ConstructedType tested)
    {
        if(Closings(subject, tested).Any(closing => Fits(closing, tested)))
        {
            return true;
        }

        switch(subject)
        {
            case TypeParameter parameter:
                return parameter.ConstraintsList.OfType<TypeConstraint>().Any(constraint => constraint.ConstraintType is not TypeParameter
                    && Fixes(ErasedShape.Unwrapped(constraint.ConstraintType), tested));

            case ConstructedType known when tested.Definition is MemberType definition && SlotReads.Closing(tested, known.Definition) is { } reached:
                var open = SlotReads.Closing(new ConstructedType(definition, definition.TypeParametersList), known.Definition);
                var carried = open is null ? [] : TypeParameterReach.Collect(open);

                return Fits(known, reached) && tested.Enclosing is null
                    && definition.TypeParametersList.Zip(tested.TypeArguments)
                        .All(slot => !CarriesLength(slot.Second) || carried.Contains(slot.First));

            default:
                return false;
        }
    }

    private static bool CouldPass(IMistType held, IMistType tested)
    {
        return held is UnknownType or TypeParameter || Overlaps(held, tested) || Meets(held, tested) || Meets(tested, held)
            || (declared ?? []).Any(type => Meets(type, held)
                && Closings(type, tested).Any(closing => Overlaps(closing, tested) && !Fits(closing, tested)));
    }

    private static bool Meets(IMistType type, IMistType ancestor)
    {
        return Closings(type, ancestor).Any(closing => Overlaps(closing, ancestor));
    }

    private static IEnumerable<IMistType> Closings(IMistType type, IMistType ancestor)
    {
        var pending = new Stack<IMistType>([ErasedShape.Unwrapped(type)]);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        while(pending.TryPop(out var next))
        {
            if(!seen.Add(next.FullyQualifiedName))
            {
                continue;
            }

            if(ConversionRelation.IsIdentity(Declaration(next), Declaration(ancestor)))
            {
                yield return next;
            }

            foreach(var wider in ConversionRelation.Bases(next))
            {
                pending.Push(ErasedShape.Unwrapped(wider));
            }
        }
    }

    private static IMistType Declaration(IMistType type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }

    private static bool Overlaps(IMistType left, IMistType right)
    {
        return (ErasedShape.Unwrapped(left), ErasedShape.Unwrapped(right)) switch
        {
            (UnknownType or TypeParameter, _) or (_, UnknownType or TypeParameter) => true,
            (ConstructedType held, ConstructedType asked) when LengthErasure.IsLengthIndexed(held) && LengthErasure.IsLengthIndexed(asked)
                => Overlaps(held.TypeArguments[0], asked.TypeArguments[0]),
            (ConstructedType held, ConstructedType asked) => ConversionRelation.IsIdentity(held.Definition, asked.Definition)
                && held.TypeArguments.Zip(asked.TypeArguments).All(argument => Overlaps(argument.First, argument.Second)),
            (ITupleType held, ITupleType asked) => held.ElementTypes.Count == asked.ElementTypes.Count
                && held.ElementTypes.Zip(asked.ElementTypes).All(element => Overlaps(element.First, element.Second)),
            (UnionType held, UnionType asked) => held.Constituents.Count == asked.Constituents.Count,
            var (held, asked) => ConversionRelation.IsIdentity(held, asked) || (held is LiftedType or CapturedValue or UnknownValueType && asked is LiftedType or CapturedValue or UnknownValueType),
        };
    }

    private static bool CarriesLength(IMistType type)
    {
        return ErasedShape.Unwrapped(type) switch
        {
            ConstructedType sequence when LengthErasure.IsLengthIndexed(sequence) => StatesLength(sequence)
                || CarriesLength(sequence.TypeArguments[0]),
            ConstructedType constructed => Arguments(constructed).Any(CarriesLength),
            ITupleType tuple => tuple.ElementTypes.Any(CarriesLength),
            UnionType union when OptionalUnion.InnerType(union) is { } inner => CarriesLength(inner),
            _ => false,
        };
    }

    private static bool Fits(IMistType known, IMistType tested)
    {
        if(ConversionRelation.IsIdentity(known, tested))
        {
            return true;
        }

        return (ErasedShape.Unwrapped(known), ErasedShape.Unwrapped(tested)) switch
        {
            (ConstructedType held, ConstructedType asked) when LengthErasure.IsLengthIndexed(held) && LengthErasure.IsLengthIndexed(asked)
                => ReferenceEquals(held.Definition, asked.Definition) && Fits(held.TypeArguments[0], asked.TypeArguments[0]) && LengthFits(held, asked),
            (ConstructedType held, ConstructedType asked) => ReferenceEquals(held.Definition, asked.Definition)
                && (held.Enclosing ?? asked.Enclosing) is null
                && held.TypeArguments.Zip(asked.TypeArguments).All(argument => Fits(argument.First, argument.Second)),
            (ITupleType held, ITupleType asked) => held.ElementTypes.Count == asked.ElementTypes.Count
                && held.ElementTypes.Zip(asked.ElementTypes).All(element => Fits(element.First, element.Second)),
            (UnionType held, UnionType asked) => OptionalUnion.InnerType(held) is { } present && OptionalUnion.InnerType(asked) is { } sought
                && Fits(present, sought),
            _ => false,
        };
    }

    private static bool LengthFits(ConstructedType known, ConstructedType tested)
    {
        return !StatesLength(tested) || (Lengths(known) is { } held && Lengths(tested) is { } asked && held.And(asked).Equals(held));
    }

    private static bool StatesLength(ConstructedType sequence)
    {
        return LengthErasure.ErasedLength(sequence) is not null
            || (LengthErasure.RuntimeLength(sequence) is not null && !(Lengths(sequence) is { } lengths && lengths.Equals(EveryLength)));
    }

    private static IntegralSet? Lengths(ConstructedType sequence)
    {
        if(LengthErasure.ErasedLength(sequence) is { } length)
        {
            return new IntegralSet([new IntegralInterval(length, length)]);
        }

        return LengthErasure.RuntimeLength(sequence) is { } slot && SlotPredicates.Refines(slot.Slot, slot.Argument)
            ? SlotPredicates.Values(slot.Slot, slot.Argument)?.And(EveryLength)
            : null;
    }

    private static IEnumerable<IMistType> Arguments(ConstructedType constructed)
    {
        return constructed.Enclosing is ConstructedType enclosing ? constructed.TypeArguments.Concat(Arguments(enclosing)) : constructed.TypeArguments;
    }

    private static IMistType Present(IMistType type)
    {
        return type is UnionType union && OptionalUnion.InnerType(union) is { } inner ? ErasedShape.Unwrapped(inner) : type;
    }

    private sealed class Declared(IReadOnlyList<MistType>? previous) : IDisposable
    {
        public void Dispose()
        {
            declared = previous;
        }
    }
}