using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Declarations;

internal sealed record ClosingPath(object Declaration, IReadOnlyList<IMistType> Arguments, ClosingPath? Parent)
{
    public string? Refusal { get; private init; }

    public static ClosingPath? For(MethodKey key, ClosingPath? parent)
    {
        if(key.Arguments.IsEmpty && key.Owner is not ConstructedType && key.Contract is null)
        {
            return parent;
        }

        var identity = key.Declaration is MemberBody body ? body.Origin : key.Declaration;
        return Extend(identity, key.Declaration.Name,
            [.. Positions(key.Owner), .. Positions(key.Contract), .. key.Arguments], parent);
    }

    public static ClosingPath? For(IMistType type, ClosingPath? parent)
    {
        return type is ConstructedType closing
            ? Extend(closing.Definition, closing.Definition.Name, [.. Positions(closing)], parent)
            : parent;
    }

    private static IEnumerable<IMistType> Positions(IMistType? owner)
    {
        for(var type = owner as ConstructedType; type is not null; type = type.Enclosing)
        {
            foreach(var argument in type.TypeArguments)
            {
                yield return argument;
            }
        }
    }

    private static ClosingPath Extend(object declaration, string name, IMistType[] arguments, ClosingPath? parent)
    {
        // A finite substitution can shift a fixed argument through every position before it settles.
        for(var i = 0; i < arguments.Length; i++)
        {
            var current = arguments[i];
            var growth = 0;
            for(var earlier = parent; earlier is not null; earlier = earlier.Parent)
            {
                if(!ReferenceEquals(earlier.Declaration, declaration) || earlier.Arguments.Count != arguments.Length
                    || !Expands(earlier.Arguments[i], current))
                {
                    continue;
                }

                current = earlier.Arguments[i];
                if(++growth > arguments.Length)
                {
                    return new ClosingPath(declaration, arguments, parent) { Refusal = $"unbounded specialization of '{name}'" };
                }
            }
        }

        return new ClosingPath(declaration, arguments, parent);
    }

    private static bool Expands(IMistType previous, IMistType current)
    {
        previous = ClosingComparison.Underlying(previous);
        current = ClosingComparison.Underlying(current);
        if(previous is LiftedType { Value: TypePackValue before } && current is LiftedType { Value: TypePackValue after })
        {
            return after.Elements.Length > before.Elements.Length
                || (after.Elements.Length == before.Elements.Length && before.Elements.Zip(after.Elements).Any(pair => Expands(pair.First, pair.Second)));
        }

        var parts = current switch
        {
            ConstructedType type => Positions(type),
            ITupleType tuple => tuple.ElementTypes,
            UnionType union => union.Constituents,
            FunctionType function => function.ParameterTypes.Append(function.ReturnType),
            QualifiedType qualified => [qualified.ReferentType],
            AnonymousType anonymous => anonymous.Fields.Select(field => field.Type),
            LiftedType { Value: TypePackValue pack } => pack.Elements,
            _ => [],
        };

        return parts.Any(part => ClosingComparison.Copy.Equals(part, previous) || Expands(previous, part));
    }
}