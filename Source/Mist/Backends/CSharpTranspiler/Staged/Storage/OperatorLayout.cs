using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Storage;

internal sealed record OperatorLayout(string? Symbol, bool Implicit)
{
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

            if(key.Declaration is Operator op && signature.Parameters.Contains(signature.Owner)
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
                && (source == signature.Owner || signature.Result == signature.Owner) && source != signature.Result
                && TypeClasses.Declaration(conversion.SourceParameter.Type) is not AbstractType
                && TypeClasses.Declaration(conversion.TargetType) is not AbstractType
                && !result.Keys.Any(other => other.Declaration is CastOperator && signatures[other].Result == signature.Result && matches(other)))
            {
                result.Add(key, new OperatorLayout(null, conversion.IsImplicit));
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