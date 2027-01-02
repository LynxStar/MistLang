using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal sealed class AllocationSite(BindingContext ctx, BuilderContext context) : IAllocationSite
{
    private readonly SlotValueBinder values = new(ctx, context);
    private SlotCapture? lengthCapture;

    public TypeResolution ResolveWithFailure(ElementTypeRefNode node)
    {
        return context.Resolver.ResolveWithFailure(values, () => AllocationBinding.Element(node, this));
    }

    public IMistType WithValues(ElementTypeRefNode node)
    {
        return context.Resolver.WithValues(values, () => AllocationBinding.Element(node, this));
    }

    public IMistType Primitive(PrimitiveElementTypeRefElementTypeRefNode node)
    {
        return context.Resolver.ResolveReservedAlias(node.PrimitiveType);
    }

    public IMistType Unknown()
    {
        return UnknownType.Instance;
    }

    public IMistType Named(NamedElementTypeRefElementTypeRefNode node)
    {
        return context.Resolver.ResolveNamed(node.Name, node.TypeArgs, ctx.Scope, node);
    }

    public IMistType Single(IMistType resolved, ElementTypeRefNode node)
    {
        return PackPosition.AsSingleType(resolved, ctx.Scope, node, context.Diagnostics);
    }

    public IMistType Nested(NamedElementTypeRefElementTypeRefNode node, TypeArgumentListNode outer, ObjectCreationNestedNode nested)
    {
        return context.Resolver.ResolveNestedGeneric(node.Name, outer, nested, ctx.Scope, node);
    }

    public IMistType Function(FuncElementTypeRefElementTypeRefNode node)
    {
        return context.Resolver.ResolveFunction(node.TypeArgs, ctx.Scope, node);
    }

    public IMistType Resultless(ResultlessFuncElementTypeRefElementTypeRefNode node)
    {
        return context.Resolver.ResolveResultlessFunction(node.ResultlessFunctionType, ctx.Scope);
    }

    public IMistType TupleElement(TupleElementTypeRefElementTypeRefNode node)
    {
        return context.Resolver.Resolve(node.Tuple, ctx.Scope);
    }

    public IMistType UnionElement(UnionElementTypeRefElementTypeRefNode node)
    {
        return context.Resolver.Resolve(node.Union, ctx.Scope);
    }

    public IMistType Error()
    {
        return ErrorType.Instance;
    }

    public IMistType ApplyPure(IMistType resolved, ElementTypeRefNode node)
    {
        return PureFunctionReference.Apply(resolved, node, context);
    }

    public IFailureValue Bind(ExpressionNode node)
    {
        return ExpressionBinder.BindExpression(node, ctx, context);
    }

    public IFailureValue DeclareInt32(IFailureValue value)
    {
        return ImplicitConversions.DeclaredAt((Expression)value, context.Resolver.LookupWellKnown(WellKnownTypes.Int32),
            context.ProgramModel.TypeInterner, (ctx.Scope, context));
    }

    public decimal? IntegralLiteral(IFailureValue value)
    {
        return value is LiteralExpression literal ? (decimal?)IntegralConstant.Of(literal.Value) : null;
    }

    public string? TargetDefinition()
    {
        return (ctx.TargetType as ConstructedType)?.Definition.FullyQualifiedName;
    }

    public string ReadOnlyDefinition()
    {
        return WellKnownTypes.ReadOnlySpan.FullyQualifiedName;
    }

    public IMistType Lift(int length)
    {
        return context.Resolver.LiftInt(length);
    }

    public IMistType? Capture(IFailureValue size, ExpressionNode written, AllocationFamily family)
    {
        lengthCapture = SlotValueBinder.CaptureLength((Expression)size, written, Definition(family), context);
        return lengthCapture?.Value;
    }

    public IMistType Construct(AllocationFamily family, IMistType element, IMistType? length)
    {
        return context.Resolver.ConstructLengthIndexed(Definition(family), element, length);
    }

    public IFailureValue CreateArray(ArrayCreationExpressionPrimaryNode node, TypeResolution element, IFailureValue size, IMistType result)
    {
        return new ArrayCreationExpression(node, element.Type, (Expression)size, result)
        {
            ElementTypeIsFailed = element.IsFailed,
            Captures = Captures(),
        };
    }

    public IFailureValue CreateStack(StackallocExpressionPrimaryNode node, IMistType element, IFailureValue size, IMistType result)
    {
        return new StackallocExpression(node, element, (Expression)size, result) { Captures = Captures() };
    }

    private IReadOnlyList<SlotCapture> Captures()
    {
        return lengthCapture is null ? [.. values.Captures] : [.. values.Captures, lengthCapture];
    }

    private static WellKnownType Definition(AllocationFamily family)
    {
        return family switch
        {
            AllocationFamily.Array => WellKnownTypes.Array,
            AllocationFamily.Span => WellKnownTypes.Span,
            AllocationFamily.ReadOnlySpan => WellKnownTypes.ReadOnlySpan,
            _ => throw new ArgumentOutOfRangeException(nameof(family)),
        };
    }
}