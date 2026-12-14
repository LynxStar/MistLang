using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Members;

internal sealed class ParameterBuilder
{
    private readonly ScopeResolver scopeResolver;
    private readonly AttributeBuilder attributeBuilder;
    private readonly DiagnosticBag diagnostics;

    public ParameterBuilder(
        ScopeResolver scopeResolver, AttributeBuilder attributeBuilder, DiagnosticBag diagnostics)
    {
        this.scopeResolver = scopeResolver;
        this.attributeBuilder = attributeBuilder;
        this.diagnostics = diagnostics;
    }

    public List<Parameter> Resolve(ParameterListNode? paramList, Scope scope)
    {
        if(paramList is null)
        {
            return [];
        }

        var nodes = new List<ParameterNode> { paramList.Parameter };
        nodes.AddRange(paramList.Parameters);

        var parameters = nodes.ConvertAll(node => ResolveParameter(node, scope));
        var absorbing = ValuePack.FlattenedSlot(parameters);

        for(var i = 0; i < parameters.Count; i++)
        {
            if(ParamsModifiers.WhyMalformed(parameters[i]) is { } reason)
            {
                diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.ParamsParameterMalformed, nodes[i], null, new NameValue(parameters[i].Name), new TextValue(reason));
            }
        }

        // Demoted for the reason a second bracket-free type pack is: the diagnostic is the verdict, and
        // a list left with two absorbing slots has no reading a call could be bound or judged against.
        foreach(var surplus in ParamsModifiers.Surplus(parameters))
        {
            diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.MultipleParamsParameters, nodes[surplus], null, new NameValue(parameters[surplus].Name), new NameValue(parameters[absorbing!.Value].Name));

            parameters[surplus].IsFlattened = false;
        }

        // Only the HOMOGENEOUS form is pinned to the end. Its arguments are whatever runs off the
        // end of the fixed ones, which no earlier slot can collect; a value pack binds inward from
        // both ends instead and so may sit anywhere the Binding_Rule can reach it.
        for(var i = 0; i < parameters.Count - 1; i++)
        {
            if(parameters[i].IsFlattened && ValuePack.PackParameterOf(parameters[i]) is null
                && ParamsModifiers.WhyMalformed(parameters[i]) is null)
            {
                diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.ParamsArrayNotLast, nodes[i], null, new NameValue(parameters[i].Name));
            }
        }

        if(scope is MemberScope member)
        {
            member.Parameters = parameters;
        }

        return parameters;
    }

    private Parameter ResolveParameter(ParameterNode param, Scope scope)
    {
        var name = param.Name.Lexeme;

        // `params TArgs args` gives args the tuple the pack expands to, which is what makes it a
        // real value: one parameter slot, a tuple type, and a flat call site. The homogeneous
        // `params string[]` keeps the array it was written with and only takes the convention.
        var resolution = ResolveParameterType(param, scope);

        var isReadonly = param.Modifier is not null;
        var isSlotBorrow = param.OwnershipSpecifier is SlotBorrowSpecifierParameterOwnershipSpecifierNode;
        var written = (param.OwnershipSpecifier as WrittenOwnershipSpecifierParameterOwnershipSpecifierNode)?.Specifier;
        var ownership = isSlotBorrow ? OwnershipKind.Borrowed : MemberTypeBuilder.ResolveOwnership(written);
        var isRef = param.RefModifier is not null || isSlotBorrow;
        var type = resolution.Type;
        if(ownership == OwnershipKind.Unrestricted && type is QualifiedType { ReferentType: TypeParameter { ProjectedOwnership: OwnershipKind.Borrowed or OwnershipKind.Frozen or OwnershipKind.ReadonlyRef } referent })
        {
            type = referent;
            var projected = ParameterModifier.ForQualification(referent.ProjectedOwnership.Value);
            ownership = projected.Ownership;
            isRef |= projected.IsRef;
            isReadonly |= projected.IsReadonly;
        }
        else if(ownership == OwnershipKind.Unrestricted && type is TypeParameter { ProjectedOwnership: OwnershipKind.Owned })
        {
            ownership = OwnershipKind.Owned;
        }

        // For a Mist parameter the direction follows from what was written, since the language has
        // one by-ref spelling and `readonly ref` is the only readonly one. It is recorded anyway so
        // that a call site reads the same field whether the callee was declared here or projected.
        var modifier = new ParameterModifier(
            IsReadonly: isReadonly,
            IsRef: isRef,
            // Read from the specifier rather than left at the default: an `owned` parameter is the
            // promise a caller has to honour, and a call site that cannot see it hands over a value
            // someone else still holds. See OwnedProvenance.
            Ownership: ownership,
            Direction: !isRef
                ? ByRefDirection.None
                : isReadonly ? ByRefDirection.In : ByRefDirection.Ref);

        var parameter = new Parameter(name, type, modifier)
        {
            IsFlattened = param.ParamsModifier is not null,
            IsFailed = resolution.IsFailed,
            DeclarationNode = param,
            RefPrecedesOwnership = param.RefModifier is not null && ownership != OwnershipKind.Unrestricted,
        };
        attributeBuilder.Build(param.Attributes, parameter.DeclaredAttributesList, scope);

        return parameter;
    }

    private TypeResolution ResolveParameterType(ParameterNode parameter, Scope scope)
    {
        if(parameter.Type.First is SpreadSingleTypeRefSingleTypeRefNode)
        {
            diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.SpreadValueParameter, parameter, null, new NameValue(parameter.Name.Lexeme));
            return new TypeResolution(ErrorType.Instance, IsFailed: true);
        }

        return PackNamedBy(parameter, scope) is { } pack
            ? new TypeResolution(scopeResolver.Interner.GetOrCreateTupleType([new SpreadType(pack)]))
            : scopeResolver.ResolveWithFailure(parameter.Type, scope);
    }

    private TypeParameter? PackNamedBy(ParameterNode param, Scope scope)
    {
        if(param is not
            {
                ParamsModifier: not null,
                Type:
                {
                    SingleTypeRefs.Length: 0,
                    First: NamedSingleTypeRefSingleTypeRefNode
                    {
                        Pure: null, TypeArgs: null, ArrayRank: null, Optional: null, Name: { IDENTIFIERs.Length: 0 } written,
                    },
                },
            })
        {
            return null;
        }

        return scopeResolver.FindGenericDefinition(written.IDENTIFIER.Lexeme, arity: 0, scope) is TypeParameter { IsPack: true } named
            ? named
            : null;
    }
}