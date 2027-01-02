using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// The exceptions contract's one-layer payload hook: Standard's Result answers a payload type pattern through Value,
/// so ordinary union matching decides the match, while an untyped binding, a discard or a pattern naming the
/// scrutinee's own Result type under any alias or qualification still sees the whole Result. A switch mixing both
/// keeps the Result as its once-evaluated scrutinee and tests Value in each payload arm. Only this hook admits a
/// pattern naming a union payload whole, so ordinary union patterns keep their one-constituent rule.
/// </summary>
internal static class ResultPatterns
{
    public static Expression Scrutinee(Expression scrutinee, IReadOnlyList<PatternNode> patterns, BindingContext ctx, BuilderContext context)
    {
        return ResultTypes.Of(scrutinee.Type) is { } result && MatchesValue(patterns, Whole(result.Type, ctx, context))
            ? Value(scrutinee, result, context)
            : scrutinee;
    }

    public static IReadOnlyList<bool>? MixedPayloadArms(Expression scrutinee, IReadOnlyList<PatternNode> patterns, BindingContext ctx, BuilderContext context)
    {
        return ResultTypes.Of(scrutinee.Type) is { } result ? MixedPayloadArms(patterns, Whole(result.Type, ctx, context)) : null;
    }

    internal static bool MatchesValue(IReadOnlyList<PatternNode> patterns, Func<TypeReferenceNode, bool> whole)
    {
        return ResultPatternSelection.MatchesValue(patterns, whole);
    }

    internal static IReadOnlyList<bool>? MixedPayloadArms(IReadOnlyList<PatternNode> patterns, Func<TypeReferenceNode, bool> whole)
    {
        return ResultPatternSelection.MixedPayloadArms(patterns, whole);
    }

    public static IMistType ValueType(ResultTypes result, BuilderContext context)
    {
        return TypeSubstitution.ForReceiver(result.Type).Apply(result.ValueProperty.Type, context.ProgramModel.TypeInterner);
    }

    public static PropertyPattern ThroughValue(SyntaxNode node, Pattern payload, ResultTypes result, BuilderContext context)
    {
        var property = result.ValueProperty;
        var member = new PropertySubpattern(node, property.Name, payload, ValueType(result, context), new PropertyResult(property, result.Type, []));
        return new PropertyPattern(node, result.Type, [member]) { IsFailed = payload.IsFailed };
    }

    public static MemberAccessExpression Value(Expression scrutinee, ResultTypes result, BuilderContext context)
    {
        var property = result.ValueProperty;
        return new MemberAccessExpression(scrutinee.Node, scrutinee, property.Name, ValueType(result, context), member: new PropertyResult(property, result.Type, []));
    }

    public static ResultTypes? Matched(Expression scrutinee)
    {
        return scrutinee is MemberAccessExpression access && ResultPatternSelection.IsValue(access.MemberName, access.Member)
            ? ResultTypes.Of(access.Receiver.Type)
            : null;
    }

    public static bool SelectsError(ResultTypes? result, IMistType tested)
    {
        return ResultPatternSelection.SelectsError(result?.Success, result?.Error, tested, ConversionRelation.IsIdentity);
    }

    public static UnionType? PayloadUnion(ResultTypes? result, UnionType value, IMistType tested)
    {
        return (UnionType?)ResultPatternSelection.PayloadUnion(result is not null, value, tested);
    }

    public static bool IsPayloadUnion(TypeTestPattern test)
    {
        return ResultPatternSelection.IsPayloadUnion(test.Constituent, test.UnionInput is not null);
    }

    private static Func<TypeReferenceNode, bool> Whole(IMistType result, BindingContext ctx, BuilderContext context)
    {
        return type => NamesWhole(type, result, (stem, arity) => context.Resolver.FindGenericDefinition(stem, arity, ctx.Scope), () =>
        {
            IMistType named = ErrorType.Instance;
            context.Diagnostics.Withhold(() => named = context.Resolver.Resolve(type, ctx.Scope)).Discard();
            return named;
        });
    }

    internal static bool NamesWhole(TypeReferenceNode type, IMistType result, Func<string, int, IMistType?> definition, Func<IMistType> resolve)
    {
        return ResultPatternSelection.NamesWhole(type, result, definition, resolve, ConversionRelation.IsIdentity);
    }

    internal static bool NamesResult(TypeReferenceNode type)
    {
        return ResultPatternSelection.NamesResult(type);
    }

    internal static bool NamesAlias(TypeReferenceNode type, Func<string, int, IMistType?> definition)
    {
        return ResultPatternSelection.NamesAlias(type, definition);
    }
}