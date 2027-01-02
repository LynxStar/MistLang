using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Members;

internal sealed class AccessorBuilder
{
    private readonly BuilderContext context;

    public AccessorBuilder(BuilderContext context)
    {
        this.context = context;
    }

    public PropertyAccessor BuildGetter(
        AccessorPromiseNode? promise, ModifierNode? modifier, AccessorSite site, Storm.Runtime.SyntaxNode locationNode,
        bool isAuto, BlockNode? body, ExpressionNode? expression)
    {
        return Build(promise, modifier, site, locationNode, isAuto, isSetter: false, isInit: false, body, expression);
    }

    public PropertyAccessor BuildSetter(
        AccessorPromiseNode? promise, ModifierNode? modifier, AccessorSite site, Storm.Runtime.SyntaxNode locationNode,
        bool isAuto, bool isInit, BlockNode? body, ExpressionNode? expression)
    {
        return Build(promise, modifier, site, locationNode, isAuto, isSetter: true, isInit, body, expression);
    }

    public PropertyAccessor? BuildInitAccessor(
        AccessorPromiseNode? promise, ModifierNode? modifier, AccessorSite site, Storm.Runtime.SyntaxNode locationNode,
        bool isAuto, BlockNode? body, ExpressionNode? expression)
    {
        var recovery = AccessorAccess.Init(site.IsAbstract, site.Owner.IsStatic);
        if(recovery == InitRecovery.DropAbstract)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.AbstractPropertyInitAccessor, locationNode, null, new NameValue(site.MemberName));
            return null;
        }

        if(recovery == InitRecovery.StaticSetter)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.StaticPropertyInitAccessor, locationNode, null, new NameValue(site.MemberName));
        }

        return BuildSetter(promise, modifier, site, locationNode, isAuto, recovery == InitRecovery.Keep, body, expression);
    }

    private PropertyAccessor Build(
        AccessorPromiseNode? promise, ModifierNode? modifier, AccessorSite site, Storm.Runtime.SyntaxNode locationNode,
        bool isAuto, bool isSetter, bool isInit, BlockNode? body, ExpressionNode? expression)
    {
        var owner = site.Owner.Accessibility;
        var access = AccessorAccess.Decide(modifier, owner, Declarations.IsAtLeast(owner, AccessorAccess.Written(modifier)),
            isSetter, site.IsAbstract, site.IsExtension, site.IsQualified);
        Report(access.Refusal, site, locationNode);

        var type = site.DeclaringType;
        var plan = new AccessorPromisePlan(promise, site.Owner.IsStatic, type?.Modifiers.IsPure ?? false,
            type?.Modifiers.IsLocal ?? false, type?.IsReadonly ?? false);
        if(plan.PureAndLocal)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.PureAndLocal, locationNode, null);
        }

        if(plan.LocalRequiresInstance)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.LocalRequiresInstance, locationNode, null);
        }

        return new PropertyAccessor
        {
            IsAuto = isAuto,
            IsInit = isInit,
            Accessibility = access.Access,
            OwnModifiers = plan.ReplacesOwner ? WithPromise(site.Owner, plan) : null,
            Body = body is not null ? new Block(body) : null,
            ExpressionBody = expression is not null ? new UnresolvedExpression(expression) : null,
        };
    }

    private static MemberModifiers WithPromise(MemberModifiers owner, AccessorPromisePlan plan)
    {
        return owner with { IsPure = plan.IsPure, IsReadonly = plan.IsReadonly, IsLocal = plan.IsLocal };
    }

    private void Report(AccessorRefusal refusal, AccessorSite site, Storm.Runtime.SyntaxNode locationNode)
    {
        switch(refusal)
        {
            case AccessorRefusal.None:
                return;
            case AccessorRefusal.MisplacedPure:
            case AccessorRefusal.MisplacedLocal:
                var written = refusal == AccessorRefusal.MisplacedPure ? "pure" : "local";
                context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.PurityModifierPlacement, locationNode, null,
                    new EnumValue(written), new TextValue("an accessor"), new TextValue(string.Empty));
                return;
            case AccessorRefusal.AbstractModifier:
                context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.AbstractAccessorCannotHaveModifier, locationNode, null, new NameValue(site.MemberName));
                return;
            case AccessorRefusal.GetterNotNarrower:
                context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.GetterModifierNotNarrower, locationNode, null, new NameValue(site.MemberName));
                return;
            case AccessorRefusal.SetterNotNarrower:
                context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.SetterModifierNotNarrower, locationNode, null, new NameValue(site.MemberName));
                return;
        }
    }
}

internal readonly record struct AccessorSite(string MemberName, MemberModifiers Owner, MemberType? DeclaringType, bool IsAbstract, bool IsExtension = false, bool IsQualified = false);