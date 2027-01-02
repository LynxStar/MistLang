using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal interface ICompoundUpdateFacts
{
    IMistType Underlying(IMistType entity);
    bool IsError(IMistType entity);
    bool IsNarrowedLocal(IFailureValue value);
    IFailureValue DeclaredLocal(IFailureValue value);
    bool IsBinary(IFailureValue value);
    IFailureValue BinaryRight(IFailureValue value);
    int ArgumentCount(IFailureValue value);
    IFailureValue Argument(IFailureValue value, int index);
}

internal interface ICompoundLiteralSite
{
    ICompoundUpdateFacts Facts { get; }
    object? BoxOne(IMistType entity);
    IFailureValue Literal(object value, IMistType entity);
}

internal interface ICompoundUpdateSite : ICompoundLiteralSite
{
    IAssignmentSyntaxFacts Syntax { get; }
    IAssignmentTargetFacts Targets { get; }
    IMistType ErrorType { get; }
    bool RejectedTypeArguments { get; }
    bool GuardsRemainder { get; }
    IFailureValue BindTarget(object? access);
    IFailureValue BindValue(IMistType target, bool failed);
    BinaryOperatorKind MapOperator(string lexeme);
    IFailureValue FallbackOne();
    IFailureValue Binary(IFailureValue read, BinaryOperatorKind op, IFailureValue value);
    IFailureValue Project(IFailureValue target, IFailureValue? read, BinaryOperatorKind op,
        IFailureValue value, IMistType resultType, IFailureValue? binary, bool guarded);
}

internal static class CompoundUpdates
{
    public static IFailureValue Bind(object targetNode, string lexeme, ICompoundUpdateSite site)
    {
        var target = site.BindTarget(WriteTargets.Access(targetNode, site.Syntax));
        if(site.RejectedTypeArguments)
        {
            return target;
        }

        var slot = Unnarrowed(target, site.Facts);
        var value = site.BindValue(WriteTargets.ContextualType(slot, site.Targets), WriteTargets.HasFailedType(target, site.Targets));
        return Make(target, site.MapOperator(lexeme.TrimEnd('=')), value, site);
    }

    public static IFailureValue Increment(IFailureValue target, string lexeme, ICompoundUpdateSite site)
    {
        var one = OwnOne(target.Type, site) ?? site.FallbackOne();
        var op = BinaryOperatorKind.Subtract;
        if(lexeme == "++")
        {
            op = BinaryOperatorKind.Add;
        }

        if(!Increments(target.Type, site.Facts))
        {
            return site.Project(Unnarrowed(target, site.Facts), null, op, one, site.ErrorType, null, false);
        }

        return Make(target, op, one, site);
    }

    public static bool Increments(IMistType entity, ICompoundUpdateFacts facts)
    {
        var underlying = facts.Underlying(entity);
        return facts.IsError(underlying) || underlying is ITypeParameter
            || (NumericOperands.IsNumeric(underlying)
                && underlying.FullyQualifiedName != "Standard.Char"
                && underlying.FullyQualifiedName != "Standard.Decimal");
    }

    public static IFailureValue? OwnOne(IMistType target, ICompoundLiteralSite site)
    {
        var underlying = site.Facts.Underlying(target);
        var boxed = site.BoxOne(underlying);
        if(boxed is not null)
        {
            return site.Literal(boxed, underlying);
        }

        return null;
    }

    public static IFailureValue Make(IFailureValue read, BinaryOperatorKind op, IFailureValue value, ICompoundUpdateSite site)
    {
        var target = Unnarrowed(read, site.Facts);
        var operation = site.Binary(read, op, value);
        if(site.Facts.IsBinary(operation))
        {
            return site.Project(target, read, op, site.Facts.BinaryRight(operation), operation.Type, operation, false);
        }

        if(site.Facts.ArgumentCount(operation) == 2)
        {
            return site.Project(target, read, op, site.Facts.Argument(operation, 1), operation.Type, null, site.GuardsRemainder);
        }

        return site.Project(target, read, op, value, operation.Type, null, false);
    }

    public static IFailureValue Unnarrowed(IFailureValue target, ICompoundUpdateFacts facts)
    {
        if(facts.IsNarrowedLocal(target))
        {
            return facts.DeclaredLocal(target);
        }

        return target;
    }
}