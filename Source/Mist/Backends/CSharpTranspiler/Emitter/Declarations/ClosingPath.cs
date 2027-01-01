using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.Backends.CSharpTranspiler.Emitter.Declarations;

internal sealed record ClosingPath(object Declaration, IReadOnlyList<ClosingArgument> Arguments, ClosingPath? Parent)
{
    public Admission? Refusal { get; private init; }

    public static ClosingPath? For(MethodKey key, ClosingPath? parent, SyntaxNode? site)
    {
        if(key.Arguments.IsEmpty && key.Owner is not ConstructedType && key.Contract is null)
        {
            return parent;
        }

        return Extend(key.Declaration,
            [.. Positions(key.Owner), .. Positions(key.Contract), .. Positions(key.Declaration, key.Arguments)], parent, site);
    }

    public static ClosingPath? For(IMistType type, ClosingPath? parent, SyntaxNode? site)
    {
        return type is ConstructedType closing
            ? Extend(closing.Definition, [.. Positions(closing)], parent, site)
            : parent;
    }

    private static IEnumerable<ClosingArgument> Positions(object declaration, IReadOnlyList<IMistType> arguments)
    {
        var parameters = (declaration as IHasTypeParameters)?.TypeParametersList;
        for(var i = 0; i < arguments.Count; i++)
        {
            yield return new ClosingArgument(arguments[i], parameters?.ElementAtOrDefault(i));
        }
    }

    private static IEnumerable<ClosingArgument> Positions(IMistType? owner)
    {
        for(var type = owner as ConstructedType; type is not null; type = type.Enclosing)
        {
            foreach(var argument in Positions(type.Definition, type.TypeArguments))
            {
                yield return argument;
            }
        }
    }

    private static ClosingPath Extend(object target, ClosingArgument[] arguments, ClosingPath? parent, SyntaxNode? site)
    {
        var declaration = target is MemberBody body ? body.Origin : target;
        // A finite substitution can shift a fixed argument through every position before it settles.
        for(var i = 0; i < arguments.Length; i++)
        {
            var current = arguments[i].Type;
            var widening = true;
            var growth = 0;
            for(var earlier = parent; earlier is not null; earlier = earlier.Parent)
            {
                if(!ReferenceEquals(earlier.Declaration, declaration) || earlier.Arguments.Count != arguments.Length)
                {
                    continue;
                }

                var previous = earlier.Arguments[i].Type;
                if(!Expands(previous, current, out var wider))
                {
                    continue;
                }

                widening &= wider;
                current = previous;
                if(++growth > arguments.Length)
                {
                    var pack = widening ? arguments[i].Parameter : null;
                    return new ClosingPath(declaration, arguments, parent)
                    {
                        Refusal = GrowthDiagnostic.Create(target, site, pack),
                    };
                }
            }
        }

        return new ClosingPath(declaration, arguments, parent);
    }

    private static bool Expands(IMistType previous, IMistType current, out bool wider)
    {
        wider = false;
        previous = ClosingComparison.Underlying(previous);
        current = ClosingComparison.Underlying(current);
        if(previous is LiftedType { Value: TypePackValue before } && current is LiftedType { Value: TypePackValue after })
        {
            wider = after.Elements.Length > before.Elements.Length;
            return wider || (after.Elements.Length == before.Elements.Length && before.Elements.Zip(after.Elements).Any(pair => Expands(pair.First, pair.Second, out _)));
        }

        var parts = current switch
        {
            ConstructedType type => Positions(type).Select(position => position.Type),
            ITupleType tuple => tuple.ElementTypes,
            UnionType union => union.Constituents,
            FunctionType function => function.ParameterTypes.Append(function.ReturnType),
            QualifiedType qualified => [qualified.ReferentType],
            AnonymousType anonymous => anonymous.Fields.Select(field => field.Type),
            LiftedType { Value: TypePackValue pack } => pack.Elements,
            _ => [],
        };

        return parts.Any(part => ClosingComparison.Copy.Equals(part, previous) || Expands(previous, part, out _));
    }
}

internal readonly record struct ClosingArgument(IMistType Type, TypeParameter? Parameter);