using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Members;

internal sealed class OperatorBuilder
{
    private readonly BuilderContext context;
    private readonly ScopeResolver scopeResolver;
    private readonly DelegateResolver delegateResolver;

    public OperatorBuilder(BuilderContext context, ScopeResolver scopeResolver, DelegateResolver delegateResolver)
    {
        this.context = context;
        this.scopeResolver = scopeResolver;
        this.delegateResolver = delegateResolver;
    }

    public void Resolve(OperatorDeclarationNode opDecl, MemberType memberType)
    {
        if(memberType is ConcreteType { CloneSource: not null } && ReturnsResult(opDecl)
            && !opDecl.Modifiers.Any(modifier => modifier is IntrinsicModifierModifierNode))
        {
            return;
        }

        var operatorScope = new MethodScope(memberType.Scope);
        var generic = new Operator(MapOperatorSymbol(opDecl.Symbol), ErrorType.Instance, [], default);
        TypeParameterPopulator.Populate(generic, operatorScope, memberType, opDecl.TypeParams, context.Diagnostics, context.Domains);
        var declaredReturn = scopeResolver.ResolveWithFailure(opDecl.ReturnType, operatorScope);
        var common = delegateResolver.ResolveDelegate(opDecl, operatorScope, memberType, "operator");
        operatorScope.IsStatic = common.Modifiers.IsStatic;

        var kind = MapOperatorSymbol(opDecl.Symbol);

        if(!common.Modifiers.IsStatic)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.OperatorMustBeStatic, opDecl, null);
        }

        if(common.Modifiers.IsAsync)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.AsyncOnlyOnMethods, opDecl, null);
        }

        ValidateParameterCount(kind, common.Parameters.Count, opDecl);

        var op = new Operator(kind, declaredReturn.Type, common.Parameters, common.Modifiers)
        {
            ReturnTypeIsFailed = declaredReturn.IsFailed,
            Body = common.Body,
            Scope = operatorScope,
            DeclaringType = memberType,
            DeclarationNode = opDecl,
        };
        op.TypeParametersList.AddRange(generic.TypeParametersList);
        foreach(var parameter in op.TypeParametersList)
        {
            parameter.DeclaringMethod = op;
        }

        new ConstraintResolver(context, scopeResolver).Resolve(opDecl.Constraints, op.TypeParametersList, op.ParametersList, operatorScope);
        context.Attributes.Build(opDecl.Attributes, op.DeclaredAttributesList, memberType.Scope);
        memberType.OperatorsList.Add(op);
    }

    private static bool ReturnsResult(OperatorDeclarationNode opDecl)
    {
        return opDecl.ReturnType.First is NamedSingleTypeRefSingleTypeRefNode named
            && QualifiedNameHelper.Build(named.Name) is var built
            && (built == "Result" || built.EndsWith(".Result", StringComparison.Ordinal));
    }

    private void ValidateParameterCount(OperatorKind kind, int count, OperatorDeclarationNode opDecl)
    {
        var arguments = GetParameterCountErrorArguments(kind, count);

        if(arguments is not null)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.OperatorWrongParameterCount, opDecl, null, arguments);
        }
    }

    internal static SlotValue[]? GetParameterCountErrorArguments(OperatorKind kind, int count)
    {
        ImmutableArray<SlotValue> expected = kind switch
        {
            OperatorKind.Exclamation => count == 1 ? [] : [new QuantityValue(1)],
            OperatorKind.Minus => count is 1 or 2 ? [] : [new QuantityValue(1), new QuantityValue(2)],
            _ => count == 2 ? [] : [new QuantityValue(2)],
        };

        return expected.IsEmpty
            ? null
            : [new SequenceValue(SlotKind.Quantity, expected, Separator: " or "), new QuantityValue(count)];
    }

    internal static OperatorKind MapOperatorSymbol(OperatorSymbolNode symbol)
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
            _ => throw new InvalidOperationException($"Unrecognized operator symbol node: {symbol.GetType().Name}"),
        };
    }
}