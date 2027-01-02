using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Types;

internal sealed class NewtypeBuilder
{
    private readonly BuilderContext context;
    private readonly ScopeResolver scopeResolver;

    public NewtypeBuilder(BuilderContext context, ScopeResolver scopeResolver)
    {
        this.context = context;
        this.scopeResolver = scopeResolver;
    }

    public void Build(Newtype typeDef)
    {
        var decl = typeDef.DeclarationNode;
        var modifiers = ModifierBuilder.Build(decl, context.Diagnostics, typeDef.DeclaringType);

        typeDef.Modifiers = modifiers;
        typeDef.SourceType = context.ProgramModel.ConstructorConstraintClosures.BindSubstitutionTarget(
            typeDef, typeDef.Scope, target: null, () => scopeResolver.Resolve(decl.SourceType, typeDef.Scope));

        if(typeDef.SourceType is ConcreteType { IsIntrinsic: true } intrinsicSource)
        {
            typeDef.ValueField = new Field(
                "Value",
                intrinsicSource,
                OwnershipKind.Unrestricted,
                new MemberModifiers { Accessibility = Accessibility.Public, IsReadonly = true });
        }

        if(IsUnsupported(typeDef.SourceType))
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.NewtypeSourceNotSupported, decl, null, DiagnosticSnapshot.Type(typeDef.SourceType!));
            typeDef.SourceRejected = true;
        }
    }

    public void RejectCycles(IEnumerable<Newtype> newtypes)
    {
        foreach(var cyclic in NewtypeSourceCycles.Find(newtypes).Cast<Newtype>())
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.NewtypeSourceNotSupported,
                cyclic.DeclarationNode, null, DiagnosticSnapshot.Type(cyclic.SourceType!));
            cyclic.SourceRejected = true;
            cyclic.SourceType = ErrorType.Instance;
        }
    }

    private static bool IsUnsupported(IMistType? source)
    {
        return source switch
        {
            null or ErrorType or Newtype or ITupleType => false,
            TypeAlias { AliasedType: { } aliased } => IsUnsupported(aliased),
            ConcreteType { DeclarationNode: BodyTypeTypeDeclarationNode body } => !NewtypeCloner.Cloneable(body),
            ConstructedType constructed => IsUnsupported(constructed.Definition),
            _ => true,
        };
    }
}