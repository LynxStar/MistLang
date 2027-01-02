using Mist.Common.Diagnostics;
using Mist.Generated;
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

        ParameterDeclarations.Populate(typeParams, new Sink(declaration, declaringScope, declaringType, diagnostics));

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

    private sealed class Sink(IHasTypeParameters declaration, Scope scope, MistType? declaringType, DiagnosticBag diagnostics) : IParameterSink
    {
        private readonly int start = declaration.TypeParametersList.Count;

        public string Name(TypeParameterNode node)
        {
            return node.GetName().Lexeme;
        }

        public void Add(string name, int ordinal, bool dependent, TypePackKind kind, int? length, string? keyword, string? domainName)
        {
            var parameter = new TypeParameter(name, ordinal, scope, declaringType)
            {
                PackKind = kind,
                PackLength = length,
                IsDependent = dependent,
                DomainPrimitive = keyword is null ? null : Descriptor(keyword),
                DomainTypeName = domainName,
            };
            declaration.TypeParametersList.Add(parameter);
            if(scope is ITypeNameScope declaring)
            {
                declaring.DeclareType(name, parameter);
            }
        }

        private static WellKnownType Descriptor(string keyword)
        {
            foreach(var type in WellKnownTypes.PrimitiveTypes)
            {
                if(type.Keyword == keyword)
                {
                    return type;
                }
            }

            throw new ArgumentOutOfRangeException(nameof(keyword), keyword, null);
        }

        public bool HasDiscipline()
        {
            return declaration is ClassType { DeclarationNode: BodyTypeTypeDeclarationNode { TypeBody.Projection: not null } };
        }

        public void Project(int ordinal)
        {
            declaration.TypeParametersList[start + ordinal].ProjectedOwnership = ((ClassType)declaration).ProjectionMode;
        }

        public void InvalidProjection(TypeParameterNode node)
        {
            diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.InvalidDisciplineProjection, node, null,
                new TextValue("the parameter must belong to a class marked @discipline"));
        }

        public void Duplicate(TypeParameterNode node, string name)
        {
            diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.DuplicateTypeParameter, node, null, new NameValue(name));
        }

        public void MultiplePacks(TypeParameterNode node, string name, string first)
        {
            diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.MultipleUnbracketedPacks, node, null, new NameValue(name), new NameValue(first));
        }
    }
}