using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// The exceptions contract's one-layer payload hook: Standard's Result answers a payload type pattern through
/// <c>Value</c>, so ordinary union matching decides the match while an untyped binding, a discard or a pattern
/// naming the scrutinee's own Result type still sees the whole Result.
/// </summary>
internal static class ResultPatterns
{
    public static Expression Scrutinee(Expression scrutinee, IReadOnlyList<PatternNode> patterns, BindingContext ctx, BuilderContext context)
    {
        if(ResultTypes.Of(scrutinee.Type) is not { } result)
        {
            return scrutinee;
        }

        var tests = patterns.Select(pattern => Payload(pattern, result.Type, ctx, context)).ToList();
        return tests.Contains(Test.Whole) || !tests.Contains(Test.Payload) ? scrutinee : Value(scrutinee, result, context);
    }

    public static MemberAccessExpression Value(Expression scrutinee, ResultTypes result, BuilderContext context)
    {
        var property = result.ValueProperty;
        var type = TypeSubstitution.ForReceiver(result.Type).Apply(property.Type, context.ProgramModel.TypeInterner);
        return new MemberAccessExpression(scrutinee.Node, scrutinee, property.Name, type, member: new PropertyResult(property, result.Type, []));
    }

    public static ResultTypes? Matched(Expression scrutinee)
    {
        return scrutinee is MemberAccessExpression { MemberName: "Value", Member: PropertyResult, Receiver: var receiver } ? ResultTypes.Of(receiver.Type) : null;
    }

    public static bool SelectsError(ResultTypes? result, IMistType tested)
    {
        return result is not null && ConversionRelation.IsIdentity(tested, result.Error) && !ConversionRelation.IsIdentity(tested, result.Success);
    }

    private enum Test
    {
        Neither,
        Payload,
        Whole,
    }

    private static Test Payload(PatternNode node, IMistType result, BindingContext ctx, BuilderContext context)
    {
        return Combine(GrammarRepetition.LeadAndRepeated(node.OrPattern.Left, node.OrPattern.AndPatterns)
            .SelectMany(and => GrammarRepetition.LeadAndRepeated(and.Left, and.UnaryPatterns))
            .Select(unary => unary switch
            {
                DirectPatternUnaryPatternNode direct => Primary(direct.Primary, result, ctx, context),
                NotPatternUnaryPatternNode negated => Primary(negated.Operand, result, ctx, context),
                _ => Test.Whole,
            }));
    }

    private static Test Primary(PrimaryPatternNode node, IMistType result, BindingContext ctx, BuilderContext context)
    {
        return node switch
        {
            TypePatternPrimaryPatternNode typed => Named(typed.Type, result, ctx, context),
            MovingTypePatternPrimaryPatternNode moving => Named(moving.Type, result, ctx, context),
            BareTypePatternPrimaryPatternNode bare => Named(bare.Type, result, ctx, context),
            DiscardPatternPrimaryPatternNode => Test.Neither,
            ParenthesizedPatternPrimaryPatternNode paren => Payload(paren.Inner, result, ctx, context),
            _ => Test.Whole,
        };
    }

    private static Test Named(TypeReferenceNode type, IMistType result, BindingContext ctx, BuilderContext context)
    {
        if(type.SingleTypeRefs.Length > 0 || type.First is not NamedSingleTypeRefSingleTypeRefNode { Name.IDENTIFIERs: [.., var last] } || last.Lexeme != "Result")
        {
            return Test.Payload;
        }

        return ConversionRelation.IsIdentity(context.Resolver.Resolve(type, ctx.Scope), result) ? Test.Whole : Test.Payload;
    }

    private static Test Combine(IEnumerable<Test> tests)
    {
        var all = tests.ToList();
        return all.Contains(Test.Whole) ? Test.Whole : all.Contains(Test.Payload) ? Test.Payload : Test.Neither;
    }
}