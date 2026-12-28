using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Storage;

internal sealed record OperatorLayout(string? Symbol, bool Implicit)
{
    public CsSignature? NullableCopy { get; init; }

    public static ImmutableDictionary<MethodKey, OperatorLayout> Choose(ClosedType type, IReadOnlyDictionary<MethodKey, CsSignature> signatures)
    {
        if(type.Companion || type.IsView)
        {
            return ImmutableDictionary<MethodKey, OperatorLayout>.Empty;
        }

        var result = ImmutableDictionary.CreateBuilder<MethodKey, OperatorLayout>();
        var candidates = type.Members.Select(member => member.Signature.Key)
            .Where(key => key.Declaration is Operator or CastOperator && key.Retained.IsEmpty && key.Arguments.IsEmpty
                && signatures[key] is { Access: Accessibility.Public, Static: true, Async: false, RefResult: false, Result: not CsVoid }
                && key.Declaration.ParametersList.Count == signatures[key].Parameters.Length
                && !key.Declaration.ParametersList.Exists(parameter => parameter.Modifier.IsRef)).ToArray();

        foreach(var key in candidates)
        {
            var signature = signatures[key];
            bool matches(MethodKey other)
            {
                return Representation.SameParameters(signatures[other].Parameters, signature.Parameters);
            }

            if(key.Declaration is Operator op && signature.Parameters.Any(parameter => parameter.RuntimeType == signature.Owner)
                && op.Kind is not (OperatorKind.LogicalAnd or OperatorKind.LogicalOr))
            {
                var pair = Pair(op.Kind);
                if(pair is not null && !candidates.Any(other => other.Declaration is Operator partner && partner.Kind == pair && matches(other)))
                {
                    continue;
                }

                if(!result.Keys.Any(other => other.Declaration is Operator prior && prior.Kind == op.Kind && matches(other)))
                {
                    result.Add(key, new OperatorLayout(op.Symbol, false));
                }
            }
            else if(key.Declaration is CastOperator conversion && signature.Parameters is [var source]
                && signature.Result is { } target && (source.RuntimeType == signature.Owner || target.RuntimeType == signature.Owner)
                && !Representation.SameType(source, target)
                && TypeClasses.Declaration(conversion.SourceParameter.Type) is not AbstractType
                && TypeClasses.Declaration(conversion.TargetType) is not AbstractType
                && !result.Keys.Any(other => other.Declaration is CastOperator && Representation.SameType(signatures[other].Result!, target) && matches(other)))
            {
                var copy = conversion.CopiesClone && type.Declaration is ClassType;
                result.Add(key, new OperatorLayout(null, conversion.IsImplicit)
                {
                    NullableCopy = copy ? signature with { Parameters = [source.NullableReference()], Result = target.NullableReference() } : null,
                });
            }
        }

        return result.ToImmutable();
    }

    private static OperatorKind? Pair(OperatorKind kind)
    {
        return kind switch
        {
            OperatorKind.EqualEqual => OperatorKind.NotEqual,
            OperatorKind.NotEqual => OperatorKind.EqualEqual,
            OperatorKind.GreaterThan => OperatorKind.LessThan,
            OperatorKind.LessThan => OperatorKind.GreaterThan,
            OperatorKind.GreaterThanOrEqual => OperatorKind.LessThanOrEqual,
            OperatorKind.LessThanOrEqual => OperatorKind.GreaterThanOrEqual,
            _ => null,
        };
    }
}