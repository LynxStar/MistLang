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
        OperatorDeclarations.Construct(opDecl, memberType is ConcreteType { CloneSource: not null }, new Steps(this, opDecl, memberType));
    }

    internal static SlotValue[] CountArguments(int[] expected, int count)
    {
        return [new SequenceValue(SlotKind.Quantity, [.. expected.Select(quantity => new QuantityValue(quantity))], Separator: " or "), new QuantityValue(count)];
    }

    private sealed class Steps(OperatorBuilder builder, OperatorDeclarationNode node, MemberType host) : IOperatorSteps
    {
        private readonly BuilderContext context = builder.context;
        private readonly MethodScope scope = new(host.Scope);
        private Operator generic = null!;
        private TypeResolution declaredReturn;
        private ResolvedDelegate common;
        private Operator created = null!;

        public void DeclareTypeParameters(OperatorKind kind)
        {
            generic = new Operator(kind, ErrorType.Instance, [], default);
            TypeParameterPopulator.Populate(generic, scope, host, node.TypeParams, context.Diagnostics, context.Domains);
        }

        public void ResolveReturn()
        {
            declaredReturn = builder.scopeResolver.ResolveWithFailure(node.ReturnType, scope);
        }

        public OperatorSignature ResolveSignature()
        {
            common = builder.delegateResolver.ResolveDelegate(node, scope, host, "operator");
            scope.IsStatic = common.Modifiers.IsStatic;
            return new OperatorSignature(common.Modifiers, common.Parameters);
        }

        public void Refuse(OperatorRefusal refusal)
        {
            OperatorRefusals.Report(refusal, node, context.Diagnostics);
        }

        public void RefuseCount(int[] expected, int count)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.OperatorWrongParameterCount, node, null, CountArguments(expected, count));
        }

        public void Create(OperatorKind kind)
        {
            created = new Operator(kind, declaredReturn.Type, common.Parameters, common.Modifiers)
            {
                ReturnTypeIsFailed = declaredReturn.IsFailed,
                Body = common.Body,
                Scope = scope,
                DeclaringType = host,
                DeclarationNode = node,
            };
            created.TypeParametersList.AddRange(generic.TypeParametersList);
            foreach(var parameter in created.TypeParametersList)
            {
                parameter.DeclaringMethod = created;
            }
        }

        public void ResolveConstraints()
        {
            new ConstraintResolver(context, builder.scopeResolver).Resolve(node.Constraints, created.TypeParametersList, created.ParametersList, scope);
        }

        public void BuildAttributes()
        {
            context.Attributes.Build(node.Attributes, created.DeclaredAttributesList, host.Scope);
        }

        public void Register()
        {
            host.OperatorsList.Add(created);
        }

        public void Unrecognized(OperatorSymbolNode symbol)
        {
            throw new InvalidOperationException($"Unrecognized operator symbol node: {symbol.GetType().Name}");
        }
    }
}