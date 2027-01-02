using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Scaffolding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramModel.Construction.Types;

internal sealed partial class TypeBuilder
{
    private sealed class Level(Scope scope, string namespaceName) : INamespaceLevel
    {
        public Scope Scope { get; } = scope;

        public string NamespaceName { get; } = namespaceName;
    }

    private sealed class Site(BuilderContext context, FileScope fileScope, MistAssembly assembly) : IRegistrationSite, IProgramSite
    {
        public List<DeclaredType> Types { get; } = [];

        public INamespaceLevel Enter(INamespaceLevel parent, string namespaceName)
        {
            return new Level(new NamespaceScope(((Level)parent).Scope, namespaceName, context.ProgramModel), namespaceName);
        }

        public void EnsureNamespace(string namespaceName)
        {
            _ = context.ProgramModel.GetOrAddNamespace(namespaceName);
        }

        public void DeferExtension(ExtensionBlockDeclarationNode declaration, INamespaceLevel level)
        {
            context.PendingExtensions.Add(new PendingExtension(declaration, ((Level)level).Scope, level.NamespaceName));
        }

        public void DeferConformance(WithDeclarationNode declaration, INamespaceLevel level)
        {
            context.PendingConformances.Add(new PendingConformance(declaration, ((Level)level).Scope, level.NamespaceName));
        }

        public void Publish(IMistType declared)
        {
            fileScope.DeclareTopLevelType(declared.Name, declared);
        }

        public BodyTypeTypeDeclarationNode Wrap(TypeBodyDeclarationNode body)
        {
            return new BodyTypeTypeDeclarationNode { TypeBody = body };
        }

        public IMistType Class(string name, INamespaceLevel level, IMistType? declaringType, BodyTypeTypeDeclarationNode declaration)
        {
            return new ClassType(name, level.NamespaceName, Parent(level, declaringType), (MistType?)declaringType, declaration);
        }

        public IMistType Struct(string name, INamespaceLevel level, IMistType? declaringType, BodyTypeTypeDeclarationNode declaration)
        {
            return new StructType(name, level.NamespaceName, Parent(level, declaringType), (MistType?)declaringType, declaration);
        }

        public IMistType Abstract(string name, INamespaceLevel level, IMistType? declaringType, BodyTypeTypeDeclarationNode declaration)
        {
            return new AbstractType(name, level.NamespaceName, Parent(level, declaringType), (MistType?)declaringType, declaration);
        }

        public IMistType Enum(string name, INamespaceLevel level, IMistType? declaringType, EnumDeclarationNode declaration)
        {
            return new EnumType(name, level.NamespaceName, Parent(level, declaringType), (MistType?)declaringType, declaration);
        }

        public IMistType Newtype(string name, INamespaceLevel level, IMistType? declaringType, NewtypeDeclarationNode declaration)
        {
            return new Newtype(name, level.NamespaceName, Parent(level, declaringType), (MistType?)declaringType, declaration);
        }

        public IMistType Alias(string name, INamespaceLevel level, IMistType? declaringType, TypeAliasDeclarationNode declaration)
        {
            return new TypeAlias(name, level.NamespaceName, Parent(level, declaringType), (MistType?)declaringType, declaration);
        }

        private static Scope Parent(INamespaceLevel level, IMistType? declaringType)
        {
            return declaringType is MistType owner ? owner.Scope : ((Level)level).Scope;
        }

        public void UnexpectedKeyword(TypeKeywordNode keyword)
        {
            throw new InvalidOperationException($"Unexpected type keyword: {keyword.GetType().Name}");
        }

        public void RefuseDeclaration(TypeDeclarationNode declaration)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.UnknownTypeDeclaration, declaration, null, new NameValue(declaration.GetType().Name));
        }

        public OwnershipKind? ProjectedOwnership(ITypeParameter parameter)
        {
            return ((TypeParameter)parameter).ProjectedOwnership;
        }

        public IMistType Variant(IMistType source, ProjectionVariant variant, string name, INamespaceLevel level, BodyTypeTypeDeclarationNode declaration)
        {
            var origin = (ClassType)source;
            var projection = new ClassType(name, level.NamespaceName, ((Level)level).Scope, null, declaration)
            {
                ProjectionSource = origin,
                ProjectionMode = variant.Mode,
                IsUndisciplinedProjection = variant.IsUndisciplined,
            };
            (variant.IsUndisciplined ? origin.UndisciplinedProjections : origin.StorageProjections).Add(variant.Mode, projection);
            return projection;
        }

        public void RefuseProjection(BodyTypeTypeDeclarationNode declaration)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.InvalidDisciplineProjection, declaration, null,
                new TextValue("expected a top-level class with one @discipline parameter"));
        }

        public void Populate(IMistType declared, TypeParameterListNode parameters)
        {
            var type = (DeclaredType)declared;
            TypeParameterPopulator.Populate((IHasTypeParameters)type, type.Scope, type, parameters, context.Diagnostics);
        }

        public void Stamp(IMistType declared)
        {
            ((DeclaredType)declared).Assembly = assembly;
        }

        public void MarkIntrinsic(IMistType declared)
        {
            var type = (ConcreteType)declared;
            type.Modifiers = type.Modifiers with { IsIntrinsic = true };
        }

        public SyntaxNode? DeclarationOf(IMistType declared)
        {
            return declared switch
            {
                MemberType member => member.DeclarationNode,
                TypeAlias alias => alias.DeclarationNode,
                Newtype newtype => newtype.DeclarationNode,
                EnumType enumType => enumType.DeclarationNode,
                _ => null,
            };
        }

        public bool Register(IMistType declared)
        {
            return context.ProgramModel.RegisterType(declared);
        }

        public void RefuseDuplicate(IMistType declared, SyntaxNode declaration)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.DuplicateTypeName, declaration, null,
                new NameValue(declared.Name), new NameValue(((DeclaredType)declared).NamespaceName));
        }

        public void RefuseExternalDuplicate(IMistType declared)
        {
            context.Diagnostics.ReportTyped(ProgramModelDiagnostics.DuplicateTypeName,
                new ExternalLocation(declared.Assembly.Name, declared.FullyQualifiedName),
                new NameValue(declared.Name), new NameValue(((DeclaredType)declared).NamespaceName));
        }

        public bool IsValueSlot(ITypeParameter parameter)
        {
            return (TypeParameter)parameter is { IsDependent: true, IsPack: false };
        }

        public void RefuseParameterName(SyntaxNode declaration, ITypeParameter parameter, IMistType declaringType)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.NestedTypeNamedLikeTypeParameter,
                (declaration as BodyTypeTypeDeclarationNode)?.TypeBody ?? declaration, null,
                new NameValue(parameter.Name), DiagnosticSnapshot.Type(declaringType));
        }

        public void Attach(IMistType nested, IMistType declaringType)
        {
            // This is also what makes a nested type visible by simple name inside its declaring type,
            // whose scope reads NestedTypes rather than keeping a table of its own.
            ((MistType)declaringType).NestedTypes.Add((DeclaredType)nested);
        }

        public void Collect(IMistType declared)
        {
            Types.Add((DeclaredType)declared);
        }

        public IMistType ProgramType(string name, INamespaceLevel level, Accessibility accessibility, bool isStatic)
        {
            return new ClassType(name, level.NamespaceName, ((Level)level).Scope, declaringType: null, declarationNode: null)
            {
                Assembly = assembly,
                Modifiers = new MemberModifiers { Accessibility = accessibility, IsStatic = isStatic },
            };
        }

        public IMistType VoidType()
        {
            return context.Resolver.LookupWellKnown(WellKnownTypes.Void);
        }

        public IMistType StringType()
        {
            return context.Resolver.LookupWellKnown(WellKnownTypes.String);
        }

        public IMistType ArrayOf(IMistType element)
        {
            return context.Resolver.ConstructArray(element, null);
        }

        public IMethod Method(IMistType owner, string name, Accessibility accessibility, bool isStatic, IMistType returned,
            string parameter, IMistType parameterType, ImmutableArray<StatementNode> statements)
        {
            return new Method(name, returned, [new Parameter(parameter, parameterType)],
                new MemberModifiers { Accessibility = accessibility, IsStatic = isStatic })
            {
                Body = new Block(new BlockNode { Statements = statements }),
                Scope = ((ClassType)owner).Scope,
                IsTopLevelProgram = true,
            };
        }

        // Not recorded among the assembly's entry points: a declared Main elsewhere stays valid, and choosing
        // between the two is left to whoever judges the finished model from entry_point in mist.toml.
        public void AddProgram(IMistType program, IMethod entry)
        {
            ((ClassType)program).MethodsList.Add((Method)entry);
            _ = context.ProgramModel.RegisterType(program);
        }
    }
}