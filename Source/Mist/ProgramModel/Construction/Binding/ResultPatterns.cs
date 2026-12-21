using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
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
        var tests = patterns.Select(pattern => Payload(pattern, whole)).ToList();
        return !tests.Contains(Test.Whole) && tests.Contains(Test.Payload);
    }

    internal static IReadOnlyList<bool>? MixedPayloadArms(IReadOnlyList<PatternNode> patterns, Func<TypeReferenceNode, bool> whole)
    {
        var tests = patterns.Select(pattern => Payload(pattern, whole)).ToList();
        return tests.Contains(Test.Whole) && tests.Contains(Test.Payload) ? tests.ConvertAll(test => test == Test.Payload) : null;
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
        return scrutinee is MemberAccessExpression { MemberName: "Value", Member: PropertyResult, Receiver: var receiver } ? ResultTypes.Of(receiver.Type) : null;
    }

    public static bool SelectsError(ResultTypes? result, IMistType tested)
    {
        return result is not null && ConversionRelation.IsIdentity(tested, result.Error) && !ConversionRelation.IsIdentity(tested, result.Success);
    }

    public static UnionType? PayloadUnion(ResultTypes? result, UnionType value, IMistType tested)
    {
        return result is not null
            && tested is UnionType payload
            && payload.Constituents.All(part => value.Constituents.Any(held => ReferenceEquals(held, part)))
                ? payload
                : null;
    }

    public static bool IsPayloadUnion(TypeTestPattern test)
    {
        return test is { Constituent: UnionType, UnionInput: not null };
    }

    private enum Test
    {
        Neither,
        Payload,
        Whole,
    }

    private static Test Payload(PatternNode node, Func<TypeReferenceNode, bool> whole)
    {
        return Combine(GrammarRepetition.LeadAndRepeated(node.OrPattern.Left, node.OrPattern.AndPatterns)
            .SelectMany(and => GrammarRepetition.LeadAndRepeated(and.Left, and.UnaryPatterns))
            .Select(unary => unary switch
            {
                DirectPatternUnaryPatternNode direct => Primary(direct.Primary, whole),
                NotPatternUnaryPatternNode negated => Primary(negated.Operand, whole),
                _ => Test.Whole,
            }));
    }

    private static Test Primary(PrimaryPatternNode node, Func<TypeReferenceNode, bool> whole)
    {
        return node switch
        {
            TypePatternPrimaryPatternNode typed => Named(typed.Type, whole),
            MovingTypePatternPrimaryPatternNode moving => Named(moving.Type, whole),
            BareTypePatternPrimaryPatternNode bare => Named(bare.Type, whole),
            DiscardPatternPrimaryPatternNode => Test.Neither,
            ParenthesizedPatternPrimaryPatternNode paren => Payload(paren.Inner, whole),
            _ => Test.Whole,
        };
    }

    private static Test Named(TypeReferenceNode type, Func<TypeReferenceNode, bool> whole)
    {
        return whole(type) ? Test.Whole : Test.Payload;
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
        return (NamesResult(type) || NamesAlias(type, definition)) && ConversionRelation.IsIdentity(resolve(), result);
    }

    internal static bool NamesResult(TypeReferenceNode type)
    {
        return type.SingleTypeRefs.IsDefaultOrEmpty
            && type.First is NamedSingleTypeRefSingleTypeRefNode { Name: var name }
            && (name.IDENTIFIERs.IsDefaultOrEmpty ? name.IDENTIFIER : name.IDENTIFIERs[^1]).Lexeme == "Result";
    }

    internal static bool NamesAlias(TypeReferenceNode type, Func<string, int, IMistType?> definition)
    {
        if(!type.SingleTypeRefs.IsDefaultOrEmpty || type.First is not NamedSingleTypeRefSingleTypeRefNode { Name: var name } named)
        {
            return false;
        }

        var found = definition(QualifiedNameHelper.Build(name), ScopeResolver.GetTypeArgumentArity(named.TypeArgs));
        return found is TypeAlias || (found is null && !name.IDENTIFIERs.IsDefaultOrEmpty);
    }

    private static Test Combine(IEnumerable<Test> tests)
    {
        var all = tests.ToList();
        return all.Contains(Test.Whole) ? Test.Whole : all.Contains(Test.Payload) ? Test.Payload : Test.Neither;
    }
}