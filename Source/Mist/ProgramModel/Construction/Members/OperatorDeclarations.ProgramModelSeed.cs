using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel.Construction.Members;

internal enum OperatorRefusal
{
    NotStatic,
    Async,
    SourceMissing,
    ExtraParameters,
}

internal readonly struct OperatorSignature
{
    public MemberModifiers Modifiers { get; }
    public IReadOnlyList<IParameter> Parameters { get; }

    public OperatorSignature(MemberModifiers modifiers, IReadOnlyList<IParameter> parameters)
    {
        Modifiers = modifiers;
        Parameters = parameters;
    }
}

internal interface IDeclaredOperatorSteps
{
    OperatorSignature ResolveSignature();
    void Refuse(OperatorRefusal refusal);
    void BuildAttributes();
    void Register();
}

internal interface IOperatorSteps : IDeclaredOperatorSteps
{
    void DeclareTypeParameters(OperatorKind kind);
    void ResolveReturn();
    void RefuseCount(int[] expected, int count);
    void Create(OperatorKind kind);
    void ResolveConstraints();
    void Unrecognized(OperatorSymbolNode symbol);
}

internal interface ICastOperatorSteps : IDeclaredOperatorSteps
{
    void ResolveTarget();
    void Create(IParameter source, bool isImplicit);
}

internal static class OperatorDeclarations
{
    public static void Construct(OperatorDeclarationNode node, bool hostIsClone, IOperatorSteps steps)
    {
        if(hostIsClone && IsOmittedFromClone(node))
        {
            return;
        }

        if(KindOf(node.Symbol) is OperatorKind kind)
        {
            steps.DeclareTypeParameters(kind);
            steps.ResolveReturn();
            var signature = steps.ResolveSignature();
            JudgeModifiers(signature.Modifiers, steps);
            var count = signature.Parameters.Count;
            if(ExpectedCounts(kind, count) is int[] expected)
            {
                steps.RefuseCount(expected, count);
            }

            steps.Create(kind);
            steps.ResolveConstraints();
            steps.BuildAttributes();
            steps.Register();
        }
        else
        {
            steps.Unrecognized(node.Symbol);
        }
    }

    public static void ConstructCast(CastOperatorDeclarationNode node, ICastOperatorSteps steps)
    {
        var signature = steps.ResolveSignature();
        steps.ResolveTarget();
        JudgeModifiers(signature.Modifiers, steps);
        var count = signature.Parameters.Count;
        if(count == 0)
        {
            steps.Refuse(OperatorRefusal.SourceMissing);
            return;
        }

        if(count > 1)
        {
            steps.Refuse(OperatorRefusal.ExtraParameters);
        }

        steps.Create(signature.Parameters[0], node.CastKind is ImplicitCastCastOperatorKindNode);
        steps.BuildAttributes();
        steps.Register();
    }

    public static bool IsOmittedFromClone(OperatorDeclarationNode node)
    {
        if(node.ReturnType.First is NamedSingleTypeRefSingleTypeRefNode named)
        {
            var name = QualifiedNameHelper.Build(named.Name);
            return (name == "Result" || name.EndsWith(".Result", StringComparison.Ordinal)) && !IsIntrinsic(node);
        }

        return false;
    }

    public static int[]? ExpectedCounts(OperatorKind kind, int count)
    {
        if(kind == OperatorKind.Exclamation)
        {
            if(count == 1)
            {
                return null;
            }

            return [1];
        }

        if(count == 2)
        {
            return null;
        }

        if(kind == OperatorKind.Minus)
        {
            if(count == 1)
            {
                return null;
            }

            return [1, 2];
        }

        return [2];
    }

    public static OperatorKind? KindOf(OperatorSymbolNode symbol)
    {
        return symbol switch
        {
            PlusOpOperatorSymbolNode => OperatorKind.Plus,
            MinusOpOperatorSymbolNode => OperatorKind.Minus,
            StarOpOperatorSymbolNode => OperatorKind.Star,
            SlashOpOperatorSymbolNode => OperatorKind.Slash,
            ModuloOpOperatorSymbolNode => OperatorKind.Modulo,
            EqualEqualOpOperatorSymbolNode => OperatorKind.EqualEqual,
            NotEqualOpOperatorSymbolNode => OperatorKind.NotEqual,
            LessThanOrEqualOpOperatorSymbolNode => OperatorKind.LessThanOrEqual,
            GreaterThanOrEqualOpOperatorSymbolNode => OperatorKind.GreaterThanOrEqual,
            LessThanOpOperatorSymbolNode => OperatorKind.LessThan,
            GreaterThanOpOperatorSymbolNode => OperatorKind.GreaterThan,
            LogicalAndOpOperatorSymbolNode => OperatorKind.LogicalAnd,
            LogicalOrOpOperatorSymbolNode => OperatorKind.LogicalOr,
            ExclamationOpOperatorSymbolNode => OperatorKind.Exclamation,
            _ => null,
        };
    }

    private static void JudgeModifiers(MemberModifiers modifiers, IDeclaredOperatorSteps steps)
    {
        if(!modifiers.IsStatic)
        {
            steps.Refuse(OperatorRefusal.NotStatic);
        }

        if(modifiers.IsAsync)
        {
            steps.Refuse(OperatorRefusal.Async);
        }
    }

    private static bool IsIntrinsic(OperatorDeclarationNode node)
    {
        foreach(var modifier in node.Modifiers)
        {
            if(modifier is IntrinsicModifierModifierNode)
            {
                return true;
            }
        }

        return false;
    }
}