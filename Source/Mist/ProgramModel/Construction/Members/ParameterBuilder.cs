using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Members;

internal sealed class ParameterBuilder(
    ScopeResolver scopeResolver, AttributeBuilder attributeBuilder, DiagnosticBag diagnostics)
{
    public List<Parameter> Resolve(ParameterListNode? paramList, Scope scope)
    {
        if(paramList is null)
        {
            return [];
        }

        var sink = new Sink(scopeResolver, attributeBuilder, diagnostics, scope, paramList.Parameters.Length + 1);
        ValueParameters.Populate(paramList, sink, ParamsModifiers.Facts);
        if(scope is MemberScope member)
        {
            member.Parameters = sink.Parameters;
        }

        return sink.Parameters;
    }

    private sealed class Sink(
        ScopeResolver resolver, AttributeBuilder attributes, DiagnosticBag reports, Scope scope, int capacity) : IValueParameterSink
    {
        public List<Parameter> Parameters { get; } = new(capacity);

        IReadOnlyList<IParameter> IValueParameterSink.Parameters => Parameters;

        public IMistType RejectSpread(ParameterNode node)
        {
            reports.ReportAtNodeTyped(ProgramModelDiagnostics.SpreadValueParameter, node, null, new NameValue(node.Name.Lexeme));
            return ErrorType.Instance;
        }

        public ITypeParameter? FindPack(string name)
        {
            return resolver.FindGenericDefinition(name, 0, scope) is TypeParameter { IsPack: true } pack ? pack : null;
        }

        public IMistType SpreadTuple(ITypeParameter pack)
        {
            return resolver.Interner.GetOrCreateTupleType([new SpreadType(pack)]);
        }

        public TypeResolution ResolveType(TypeReferenceNode node)
        {
            return resolver.ResolveWithFailure(node, scope);
        }

        public OwnershipKind Written(OwnershipSpecifierNode node)
        {
            return MemberTypeBuilder.ResolveOwnership(node);
        }

        public OwnershipKind Projection(IMistType subject)
        {
            return (subject as TypeParameter)?.ProjectedOwnership ?? OwnershipKind.Unrestricted;
        }

        public ParameterModifier Qualification(OwnershipKind mode)
        {
            return ParameterModifier.ForQualification(mode);
        }

        public void Add(ParameterNode node, IMistType subject, bool failed, ParameterModifier modifier, bool flattened, bool refFirst)
        {
            var parameter = new Parameter(node.Name.Lexeme, subject, modifier)
            {
                IsFlattened = flattened,
                IsFailed = failed,
                DeclarationNode = node,
                RefPrecedesOwnership = refFirst,
            };
            attributes.Build(node.Attributes, parameter.DeclaredAttributesList, scope);
            Parameters.Add(parameter);
        }

        public void Malformed(int index, string reason)
        {
            var parameter = Parameters[index];
            reports.ReportAtNodeTyped(ProgramModelDiagnostics.ParamsParameterMalformed, parameter.DeclarationNode!, null, new NameValue(parameter.Name), new TextValue(reason));
        }

        public void Demote(int index, int first)
        {
            var parameter = Parameters[index];
            reports.ReportAtNodeTyped(ProgramModelDiagnostics.MultipleParamsParameters, parameter.DeclarationNode!, null, new NameValue(parameter.Name), new NameValue(Parameters[first].Name));
            parameter.IsFlattened = false;
        }

        public void NotLast(int index)
        {
            var parameter = Parameters[index];
            reports.ReportAtNodeTyped(ProgramModelDiagnostics.ParamsArrayNotLast, parameter.DeclarationNode!, null, new NameValue(parameter.Name));
        }
    }
}