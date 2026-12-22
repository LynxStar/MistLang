using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class ErasedArguments
{
    private static readonly string[] ArrayAbstracts = ["System.Collections.Generic.IList`1", "System.Collections.Generic.IReadOnlyList`1"];

    [ThreadStatic]
    private static Known? known;

    public static IDisposable Enter(IEnumerable<MistType> types)
    {
        var all = types.ToList();
        known = new Known(all, [.. all.OfType<AbstractType>().Where(type => ArrayAbstracts.Contains(type.ClrMetadataName))], known);
        return known;
    }

    private static bool CouldPass(IMistType held, IMistType tested)
    {
        return held is UnknownType or TypeParameter || Overlaps(held, tested) || Meets(held, tested) || Meets(tested, held)
            || (known?.Types ?? []).Any(type => Joins(type, held, tested)) || MayJoinUnseen(held, tested);
    }

    private static bool Meets(IMistType type, IMistType ancestor)
    {
        return Closings(type, ancestor).Any(closing => Overlaps(closing, ancestor));
    }

    private static bool Joins(MistType type, IMistType held, IMistType tested)
    {
        foreach(var closing in Closings(type, held))
        {
            var bound = Bound(closing, held);

            if(Overlaps(bound.Apply(closing, interner: null), held)
                && Closings(type, tested).Select(reached => bound.Apply(reached, interner: null))
                    .Any(reached => Overlaps(reached, tested) && !Fits(reached, tested)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MayJoinUnseen(IMistType held, IMistType tested)
    {
        if(tested is not ConstructedType closing || !IsLibraryAbstract(held) || !IsLibraryAbstract(tested))
        {
            return false;
        }

        var reached = Ancestors(held).ToList();

        return !reached.Exists(ancestor => Fixes(ancestor, closing))
            && Ancestors(tested).All(asked => reached.Where(ancestor => ConversionRelation.IsIdentity(Declaration(ancestor), Declaration(asked)))
                .All(ancestor => Admits(ancestor, asked)));
    }

    private static bool Admits(IMistType held, IMistType asked)
    {
        return Overlaps(held, asked) || Varies(held, asked, (from, to) => Overlaps(from, to)
            || Closings(from, to).Any(closing => Admits(closing, to)) || Closings(to, from).Any(closing => Admits(from, closing)));
    }

    private static bool FitsAsWider(IMistType known, IMistType tested)
    {
        return Closings(known, tested).Any(closing => Fits(closing, tested) || Varies(closing, tested, FitsAsWider)) || Fits(known, tested);
    }

    private static bool Varies(IMistType held, IMistType asked, Func<IMistType, IMistType, bool> argument)
    {
        return IsLibraryAbstract(held) && held is ConstructedType from && asked is ConstructedType to
            && ConversionRelation.IsIdentity(from.Definition, to.Definition)
            && from.TypeArguments.Zip(to.TypeArguments).All(pair => argument(pair.First, pair.Second));
    }

    private static bool IsLibraryAbstract(IMistType type)
    {
        return Declaration(type) is AbstractType { ClrMetadataName: not null };
    }

    private static IEnumerable<IMistType> Closings(IMistType type, IMistType ancestor)
    {
        return Ancestors(type).Where(reached => ConversionRelation.IsIdentity(Declaration(reached), Declaration(ancestor)));
    }

    private static IEnumerable<IMistType> Ancestors(IMistType type)
    {
        var pending = new Stack<IMistType>([ErasedShape.Unwrapped(type)]);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        while(pending.TryPop(out var next))
        {
            if(!seen.Add(next.FullyQualifiedName))
            {
                continue;
            }

            yield return next;

            foreach(var wider in ConversionRelation.Bases(next).Concat(ArrayBases(next)))
            {
                pending.Push(ErasedShape.Unwrapped(wider));
            }
        }
    }

    private static IEnumerable<IMistType> ArrayBases(IMistType type)
    {
        return type is ConstructedType { TypeArguments: [var element, _] } array
            && array.Definition.FullyQualifiedName == WellKnownTypes.Array.FullyQualifiedName
            ? (known?.ArrayAbstracts ?? []).Select(definition => new ConstructedType(definition, [element]))
            : [];
    }

    private static TypeSubstitution Bound(IMistType open, IMistType closed)
    {
        var bindings = new Dictionary<TypeParameter, IMistType>();
        Bind(open, closed, bindings);
        return TypeSubstitution.ForParameters([.. bindings.Keys], [.. bindings.Values]);
    }

    private static void Bind(IMistType open, IMistType closed, Dictionary<TypeParameter, IMistType> bindings)
    {
        switch(ErasedShape.Unwrapped(open), ErasedShape.Unwrapped(closed))
        {
            case (TypeParameter parameter, var argument):
                _ = bindings.TryAdd(parameter, argument);
                break;

            case (ConstructedType from, ConstructedType to):
                Bind(from.TypeArguments, to.TypeArguments, bindings);
                break;

            case (ITupleType from, ITupleType to):
                Bind(from.ElementTypes, to.ElementTypes, bindings);
                break;
        }
    }

    private static void Bind(IReadOnlyList<IMistType> open, IReadOnlyList<IMistType> closed, Dictionary<TypeParameter, IMistType> bindings)
    {
        foreach(var (from, to) in open.Zip(closed))
        {
            Bind(from, to, bindings);
        }
    }

    private static IMistType Declaration(IMistType type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }

    private sealed record Known(IReadOnlyList<MistType> Types, IReadOnlyList<AbstractType> ArrayAbstracts, Known? Previous) : IDisposable
    {
        public void Dispose()
        {
            known = Previous;
        }
    }
}