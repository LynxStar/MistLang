using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Types;

internal static class TypeParameterPopulator
{
    /// <param name="declaringScope">
    /// Not taken from the declaration: a method's scope exists before the final
    /// <see cref="Model.Members.Method"/> it will belong to, so there is a caller for whom the
    /// declaration cannot yet name it.
    /// </param>
    /// <param name="declaringType">
    /// Null when the declaration is not a type, as an extension block is not.
    /// </param>
    public static void Populate(
        IHasTypeParameters declaration,
        Scope declaringScope,
        MistType? declaringType,
        TypeParameterListNode? typeParams,
        DiagnosticBag diagnostics,
        TypeParameterDomainResolver? domains = null)
    {
        if(typeParams is null)
        {
            return;
        }

        var nodes = new List<TypeParameterNode>(1 + typeParams.TypeParameters.Length) { typeParams.TypeParameter };
        nodes.AddRange(typeParams.TypeParameters);

        // A lone explicit pack is bracket-free as well, so whether THIS parameter needs brackets is
        // a fact about the whole list. Nothing here can be decided one parameter at a time.
        var lonePack = nodes.Count(IsPack) == 1;

        TypeParameter? unbracketed = null;
        var names = new HashSet<string>(StringComparer.Ordinal);

        for(var ordinal = 0; ordinal < nodes.Count; ordinal++)
        {
            var typeParam = AddTypeParameter(
                declaration, declaringScope, declaringType, nodes[ordinal], ordinal, lonePack);

            if(nodes[ordinal] is RegularTypeParameterTypeParameterNode { Projection: not null } projected)
            {
                if(declaration is ClassType { DeclarationNode: BodyTypeTypeDeclarationNode { TypeBody.Projection: not null } } holder)
                {
                    typeParam.ProjectedOwnership = holder.ProjectionMode;
                }
                else
                {
                    diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.InvalidDisciplineProjection, projected, null,
                        new TextValue("the parameter must belong to a class marked @discipline"));
                }
            }

            if(!names.Add(typeParam.Name))
            {
                diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.DuplicateTypeParameter, nodes[ordinal], null, new NameValue(typeParam.Name));
            }

            if(typeParam.PackKind != TypePackKind.Unbracketed)
            {
                continue;
            }

            if(unbracketed is not null)
            {
                diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.MultipleUnbracketedPacks, nodes[ordinal], null, new NameValue(typeParam.Name), new NameValue(unbracketed.Name));

                // Demoted so the rest of the pipeline still reads an unambiguous list. The
                // diagnostic is the verdict; leaving two absorbing slots behind would make every
                // later question about this declaration unanswerable as well.
                typeParam.PackKind = TypePackKind.Bracketed;
                continue;
            }

            unbracketed = typeParam;
        }

        // Null for the Phase 1 caller alone, which runs before Standard is registered and whose
        // parameters ProgramModelBuilder resolves in one pass once it is.
        domains?.Resolve(declaration.TypeParametersList, typeParams);
    }

    /// <summary>
    /// The parent's parameter a nested type repeats the name of (nested-scoping Requirement 9.5). An alias declares no
    /// type, and a dependent parameter's conflicts, with every kind of member, are
    /// <see cref="ProgramAnalysis.Rules.DeclarationShapeAnalyzer.DependentNameConflicts"/>'s to find.
    /// </summary>
    internal static TypeParameter? NamedLike(DeclaredType nested, MistType parent)
    {
        return nested is TypeAlias
            ? null
            : (parent as IHasTypeParameters)?.TypeParametersList.Find(parameter =>
                parameter is not { IsDependent: true, IsPack: false } && parameter.Name == MistType.StripArity(nested.Name));
    }

    private static bool IsPack(TypeParameterNode node)
    {
        return node is ParamsPackTypeParameterTypeParameterNode or ExplicitPackTypeParameterTypeParameterNode;
    }

    private static TypeParameter AddTypeParameter(
        IHasTypeParameters declaration,
        Scope declaringScope,
        MistType? declaringType,
        TypeParameterNode node,
        int ordinal,
        bool lonePack)
    {
        var name = node.GetName().Lexeme;

        var typeParam = new TypeParameter(name, ordinal, declaringScope, declaringType);

        switch(node)
        {
            // A pack is dependent for the same reason `Size:int` is: its domain is a comptime
            // `Type[]`, so what fills the slot is a value and the construction's identity is that
            // value. `params TArgs` is sugar for `Type[]:TArgs`.
            case ParamsPackTypeParameterTypeParameterNode:
                typeParam.PackKind = TypePackKind.Unbracketed;
                typeParam.IsDependent = true;
                break;

            case ExplicitPackTypeParameterTypeParameterNode explicitPack:
                typeParam.PackKind = lonePack ? TypePackKind.Unbracketed : TypePackKind.Bracketed;
                typeParam.PackLength = FixedLength(explicitPack.ArrayRank);
                typeParam.IsDependent = true;
                break;

            case DependentTypeParameterTypeParameterNode dependent:
                typeParam.IsDependent = true;
                typeParam.DomainPrimitive = PrimitiveDomain(dependent.ValueType);
                break;

            case NamedConstraintDependentTypeParameterTypeParameterNode named:
                typeParam.IsDependent = true;
                typeParam.DomainTypeName = QualifiedNameHelper.Build(named.ConstraintName);
                break;
        }

        declaration.TypeParametersList.Add(typeParam);

        // Only scopes that keep their own table need telling. The ones backed by the declaration
        // these were just added to will read the list back out, and telling them as well would be
        // the duplicate store this exists to avoid.
        if(declaringScope is ITypeNameScope declaring)
        {
            declaring.DeclareType(name, typeParam);
        }

        return typeParam;
    }

    private static WellKnownType? PrimitiveDomain(PrimitiveTypeNode valueType)
    {
        return valueType switch
        {
            IntTypePrimitiveTypeNode => WellKnownTypes.Int32,
            UintTypePrimitiveTypeNode => WellKnownTypes.UInt32,
            LongTypePrimitiveTypeNode => WellKnownTypes.Int64,
            UlongTypePrimitiveTypeNode => WellKnownTypes.UInt64,
            ShortTypePrimitiveTypeNode => WellKnownTypes.Int16,
            UshortTypePrimitiveTypeNode => WellKnownTypes.UInt16,
            ByteTypePrimitiveTypeNode => WellKnownTypes.Byte,
            SbyteTypePrimitiveTypeNode => WellKnownTypes.SByte,
            BoolTypePrimitiveTypeNode => WellKnownTypes.Boolean,
            CharTypePrimitiveTypeNode => WellKnownTypes.Char,

            // Resolved despite being disallowed domains, so the refusal can name what was written.
            // Returning null here instead would leave the annotation looking absent and the
            // parameter indistinguishable from a plain one.
            FloatTypePrimitiveTypeNode => WellKnownTypes.Single,
            DoubleTypePrimitiveTypeNode => WellKnownTypes.Double,
            DecimalTypePrimitiveTypeNode => WellKnownTypes.Decimal,
            StringTypePrimitiveTypeNode => WellKnownTypes.String,
            RegexTypePrimitiveTypeNode => WellKnownTypes.Regex,
            _ => null,
        };
    }

    private static int? FixedLength(ArrayRankSuffixNode arrayRank)
    {
        return arrayRank is SizedArrayRankArrayRankSuffixNode sized
            ? IntegerLiterals.Length(sized.Size.Lexeme)
            : null;
    }
}