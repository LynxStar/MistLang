using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal sealed class ArrayLiteralFacts(TypeInterner interner) : IArrayLiteralFacts
{
    public static IReadOnlyList<Expression>? ElementsOf(IFailureValue value)
    {
        return (value as ArrayLiteralExpression)?.Elements;
    }

    public IReadOnlyList<IFailureValue>? Elements(IFailureValue value)
    {
        return ElementsOf(value);
    }

    public IConstructedType Array(IFailureValue literal)
    {
        return (ConstructedType)literal.Type;
    }

    public IMistType ElementType(IFailureValue literal)
    {
        return ((ArrayLiteralExpression)literal).ElementType;
    }

    public bool LacksType(IFailureValue literal)
    {
        return ((ArrayLiteralExpression)literal).HasNoCommonType;
    }

    public bool IsFailed(IFailureValue value)
    {
        return PriorFailure.Of((Expression)value);
    }

    public bool IsFailedType(IMistType entity)
    {
        return entity is ErrorType;
    }

    public IMistType? Slot(IMistType target)
    {
        return LiteralBinder.ArrayElementType(target);
    }

    public IMistType Entry(IMistType slot, IFailureValue element)
    {
        return BorrowedElements.EntryTarget(slot, (Expression)element);
    }

    public IMistType Close(IConstructedType array, IReadOnlyList<IMistType> arguments)
    {
        return interner.GetOrCreateConstructedType(((ConstructedType)array).Definition, arguments);
    }

    public bool Converts(IMistType source, IMistType target)
    {
        return ConversionClassifier.IsImplicit(source, target, interner);
    }

    public bool Same(IMistType left, IMistType right)
    {
        return ConversionRelation.IsIdentity(left, right);
    }

    public bool FitsElement(IFailureValue element, IMistType entry)
    {
        return TupleLiteralConversion.FitsElement((Expression)element, entry, interner);
    }
}

internal sealed class ArrayLiteralBuilder(Scope scope, BuilderContext context) : IArrayLiteralBuilder
{
    public IFailureValue Retarget(IFailureValue literal, IMistType slot, IReadOnlyList<IFailureValue> elements, IMistType array)
    {
        return new ArrayLiteralExpression(((Expression)literal).Node, slot, Expressions(elements), array) { IsTargetTyped = true };
    }

    public IFailureValue Convert(IFailureValue element, IMistType entry)
    {
        return ImplicitConversions.At((Expression)element, entry, context.ProgramModel.TypeInterner, (scope, context));
    }

    public void Report(IFailureValue literal, IReadOnlyList<IFailureValue> elements)
    {
        LiteralBinder.ReportNoCommonType(Expressions(elements), ((Expression)literal).Node, context);
    }

    public IFailureValue Fail(IFailureValue literal, IReadOnlyList<IFailureValue> elements)
    {
        return new ErrorExpression(((Expression)literal).Node, Expressions(elements));
    }

    private static IReadOnlyList<Expression> Expressions(IReadOnlyList<IFailureValue> elements)
    {
        return [.. elements.Cast<Expression>()];
    }
}

internal sealed class ArrayLiteralSyntax : IArrayLiteralSyntax
{
    public static readonly ArrayLiteralSyntax Instance = new();

    public ArrayLiteralExpressionPrimaryNode? Literal(ExpressionNode expression)
    {
        return ArgumentBinder.PrimaryOf(ArgumentBinder.Unparenthesized(expression)) as ArrayLiteralExpressionPrimaryNode;
    }

    public bool NeedsTarget(ExpressionNode expression)
    {
        return ArgumentBinder.NeedsTarget(expression);
    }

    public bool NeedsParameterTypes(LambdaExpressionNode lambda)
    {
        return LambdaBinder.NeedsParameterTypes(lambda);
    }
}