using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal enum AllocationFamily : byte
{
    Array,
    Span,
    ReadOnlySpan
}

internal interface IAllocationSite
{
    TypeResolution ResolveWithFailure(ElementTypeRefNode node);
    IMistType WithValues(ElementTypeRefNode node);
    IMistType Primitive(PrimitiveElementTypeRefElementTypeRefNode node);
    IMistType Unknown();
    IMistType Named(NamedElementTypeRefElementTypeRefNode node);
    IMistType Single(IMistType resolved, ElementTypeRefNode node);
    IMistType Nested(NamedElementTypeRefElementTypeRefNode node, TypeArgumentListNode outer, ObjectCreationNestedNode nested);
    IMistType Function(FuncElementTypeRefElementTypeRefNode node);
    IMistType Resultless(ResultlessFuncElementTypeRefElementTypeRefNode node);
    IMistType TupleElement(TupleElementTypeRefElementTypeRefNode node);
    IMistType UnionElement(UnionElementTypeRefElementTypeRefNode node);
    IMistType Error();
    IMistType ApplyPure(IMistType resolved, ElementTypeRefNode node);
    IFailureValue Bind(ExpressionNode node);
    IFailureValue DeclareInt32(IFailureValue value);
    decimal? IntegralLiteral(IFailureValue value);
    string? TargetDefinition();
    string ReadOnlyDefinition();
    IMistType Lift(int length);
    IMistType? Capture(IFailureValue size, ExpressionNode written, AllocationFamily family);
    IMistType Construct(AllocationFamily family, IMistType element, IMistType? length);
    IFailureValue CreateArray(ArrayCreationExpressionPrimaryNode node, TypeResolution element, IFailureValue size, IMistType result);
    IFailureValue CreateStack(StackallocExpressionPrimaryNode node, IMistType element, IFailureValue size, IMistType result);
}

internal static class AllocationBinding
{
    public static IFailureValue BindArray(ArrayCreationExpressionPrimaryNode node, IAllocationSite site)
    {
        var element = site.ResolveWithFailure(node.Type);
        var size = Size(node.Size, site);
        var length = Length(node.Size, size, AllocationFamily.Array, site);
        var result = site.Construct(AllocationFamily.Array, element.Type, length);
        return site.CreateArray(node, element, size, result);
    }

    public static IFailureValue BindStack(StackallocExpressionPrimaryNode node, IAllocationSite site)
    {
        var element = site.WithValues(node.Type);
        var size = Size(node.Size, site);
        var family = StackFamily(site.TargetDefinition(), site.ReadOnlyDefinition());
        var length = Length(node.Size, size, family, site);
        var result = site.Construct(family, element, length);
        return site.CreateStack(node, element, size, result);
    }

    public static AllocationFamily StackFamily(string? definition, string readOnlyName)
    {
        if(definition is string name && name == readOnlyName)
        {
            return AllocationFamily.ReadOnlySpan;
        }

        return AllocationFamily.Span;
    }

    private static IFailureValue Size(ExpressionNode node, IAllocationSite site)
    {
        return site.DeclareInt32(site.Bind(node));
    }

    private static IMistType? Length(ExpressionNode written, IFailureValue size, AllocationFamily family, IAllocationSite site)
    {
        if(WrittenLength(site.IntegralLiteral(size)) is int stated)
        {
            return site.Lift(stated);
        }

        return site.Capture(size, written, family);
    }

    public static int? WrittenLength(decimal? literal)
    {
        if(literal is decimal value && value >= Convert.ToDecimal(0) && value <= Convert.ToDecimal(int.MaxValue))
        {
            return Convert.ToInt32(value);
        }

        return null;
    }

    public static IMistType Element(ElementTypeRefNode node, IAllocationSite site)
    {
        if(node is PrimitiveElementTypeRefElementTypeRefNode primitive)
        {
            return Qualify(site.Primitive(primitive), primitive, primitive.Pure is not null, site);
        }

        if(node is UnknownElementTypeRefElementTypeRefNode)
        {
            return site.Unknown();
        }

        if(node is NamedElementTypeRefElementTypeRefNode named)
        {
            if(named.TypeArgs is TypeArgumentListNode outer && named.Nested is ObjectCreationNestedNode nested)
            {
                return Qualify(site.Nested(named, outer, nested), named, named.Pure is not null, site);
            }

            return Qualify(site.Single(site.Named(named), named), named, named.Pure is not null, site);
        }

        if(node is FuncElementTypeRefElementTypeRefNode function)
        {
            return Qualify(site.Function(function), function, function.Pure is not null, site);
        }

        if(node is ResultlessFuncElementTypeRefElementTypeRefNode action)
        {
            return site.Resultless(action);
        }

        if(node is TupleElementTypeRefElementTypeRefNode pair)
        {
            return site.TupleElement(pair);
        }

        if(node is UnionElementTypeRefElementTypeRefNode choice)
        {
            return site.UnionElement(choice);
        }

        return site.Error();
    }

    private static IMistType Qualify(IMistType resolved, ElementTypeRefNode node, bool apply, IAllocationSite site)
    {
        if(apply)
        {
            return site.ApplyPure(resolved, node);
        }

        return resolved;
    }
}