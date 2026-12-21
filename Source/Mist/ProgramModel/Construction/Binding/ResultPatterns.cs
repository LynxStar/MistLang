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

    /// <summary>
    /// The arms of a switch that mixes payload tests with arms seeing the whole Result, or null where the
    /// switch is not mixed. The scrutinee then stays the Result, evaluated once, and each payload arm
    /// tests Value as a member of it.
    /// </summary>
    public static IReadOnlyList<bool>? MixedPayloadArms(Expression scrutinee, IReadOnlyList<PatternNode> patterns, BindingContext ctx, BuilderContext context)
    {
        if(ResultTypes.Of(scrutinee.Type) is not { } result)
        {
            return null;
        }

        var tests = patterns.Select(pattern => Payload(pattern, result.Type, ctx, context)).ToList();
        return tests.Contains(Test.Whole) && tests.Contains(Test.Payload) ? tests.ConvertAll(test => test == Test.Payload) : null;
    }

    public static IMistType ValueType(ResultTypes result, BuilderContext context)
    {
        return TypeSubstitution.ForReceiver(result.Type).Apply(result.ValueProperty.Type, context.ProgramModel.TypeInterner);
    }

    /// <summary>A payload arm of a mixed switch: its pattern, bound against Value, applied to that member of the Result.</summary>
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

    /// <summary>
    /// A Result payload pattern may name a union or optional payload whole, as <c>int? value</c> against
    /// <c>Result&lt;int?, string&gt;</c> does, though Value flattens it among the other alternative's
    /// constituents. The tested union is then its own constituent: every member of it must be one Value
    /// can hold. Only the Result hook admits it, so ordinary union patterns keep their one-constituent rule.
    /// </summary>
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
        if(!NamesResult(type) && !NamesAlias(type, (stem, arity) => context.Resolver.FindGenericDefinition(stem, arity, ctx.Scope)))
        {
            return Test.Payload;
        }

        // The pattern's own binding resolves the type again and reports for it, so this reading reports nothing.
        IMistType named = ErrorType.Instance;
        context.Diagnostics.Withhold(() => named = context.Resolver.Resolve(type, ctx.Scope)).Discard();
        return ConversionRelation.IsIdentity(named, result) ? Test.Whole : Test.Payload;
    }

    /// <summary>
    /// Whether a pattern's type is spelled as a Result, bare or qualified, so it is resolved to ask whether it
    /// names the scrutinee's own Result type. A bare name's identifier is the lead, not one of the repeated ones.
    /// </summary>
    internal static bool NamesResult(TypeReferenceNode type)
    {
        return type.SingleTypeRefs.IsDefaultOrEmpty
            && type.First is NamedSingleTypeRefSingleTypeRefNode { Name: var name }
            && (name.IDENTIFIERs.IsDefaultOrEmpty ? name.IDENTIFIER : name.IDENTIFIERs[^1]).Lexeme == "Result";
    }

    /// <summary>
    /// Whether a pattern's type is a single name an alias answers, so it may name the scrutinee's own Result type
    /// under another spelling. The definition is found by its stem and arity, which reports nothing; resolution
    /// reports for the name when it is resolved.
    /// </summary>
    internal static bool NamesAlias(TypeReferenceNode type, Func<string, int, IMistType?> definition)
    {
        return type.SingleTypeRefs.IsDefaultOrEmpty
            && type.First is NamedSingleTypeRefSingleTypeRefNode { Name: var name } named
            && definition((name.IDENTIFIERs.IsDefaultOrEmpty ? name.IDENTIFIER : name.IDENTIFIERs[^1]).Lexeme,
                ScopeResolver.GetTypeArgumentArity(named.TypeArgs)) is TypeAlias;
    }

    private static Test Combine(IEnumerable<Test> tests)
    {
        var all = tests.ToList();
        return all.Contains(Test.Whole) ? Test.Whole : all.Contains(Test.Payload) ? Test.Payload : Test.Neither;
    }
}