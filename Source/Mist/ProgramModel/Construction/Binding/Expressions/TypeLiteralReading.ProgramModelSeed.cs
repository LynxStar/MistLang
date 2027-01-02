using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal interface ITypeLiteralSteps
{
    IMistType Resolve(TypeReferenceNode written);
    bool IsFailed(IMistType resolved);
    bool IsVoid(IMistType subject);
    bool ContainsVoid(IMistType subject);
    bool RefuseOpenAttribute(SyntaxNode node, IMistType referenced);
    IFailureValue Failure(SyntaxNode node);
    IFailureValue Singleton(SyntaxNode node, IMistType unit);
    IFailureValue Absence(SyntaxNode node, IMistType optional);
    IFailureValue TypeValue(SyntaxNode node, IMistType referenced);
}

internal static class TypeLiteralReading
{
    public static IFailureValue Bind(
        TypeLiteralExpressionPrimaryNode node, IMistType? target, ITypeLiteralSteps steps, ITypeReading reading)
    {
        var referenced = steps.Resolve(node.TypeRef);
        if(steps.IsFailed(referenced))
        {
            return steps.Failure(node);
        }

        if(target is IMistType expected && steps.IsVoid(referenced))
        {
            if(ResultRecognition.ShapeOf(expected, reading) is ResultShape result
                && (HoldsVoid(result.Success, steps) || HoldsVoid(result.Error, steps)))
            {
                return steps.Singleton(node, referenced);
            }

            if(steps.IsVoid(expected))
            {
                return steps.Singleton(node, expected);
            }

            if(steps.ContainsVoid(expected))
            {
                return steps.Absence(node, expected);
            }
        }

        return Literal(node, referenced, steps);
    }

    public static IFailureValue Literal(SyntaxNode node, IMistType referenced, ITypeLiteralSteps steps)
    {
        if(steps.RefuseOpenAttribute(node, referenced))
        {
            return steps.Failure(node);
        }

        return steps.TypeValue(node, referenced);
    }

    public static bool IsTypeValue(IMistType? named, ITypeReading reading)
    {
        if(named is IMistType referenced)
        {
            if(referenced is ITypeParameter parameter)
            {
                return !reading.IsDependent(parameter) && reading.PackKindOf(parameter) == TypePackKind.None;
            }

            return reading.FormOf(referenced) is not (TypeForm.Value or TypeForm.Pack);
        }

        return false;
    }

    private static bool HoldsVoid(IMistType arm, ITypeLiteralSteps steps)
    {
        return steps.IsVoid(arm) || steps.ContainsVoid(arm);
    }
}