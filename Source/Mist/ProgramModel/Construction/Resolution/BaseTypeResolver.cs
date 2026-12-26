using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Resolution;

internal sealed class BaseTypeResolver
{
    private readonly BuilderContext context;
    private readonly ScopeResolver scopeResolver;
    private readonly HashSet<MemberType> resolvedTypes = [];

    public BaseTypeResolver(BuilderContext context, ScopeResolver scopeResolver)
    {
        this.context = context;
        this.scopeResolver = scopeResolver;
    }

    public void Resolve(TypeDeclarationNode typeDecl, MemberType typeDef)
    {
        if(!resolvedTypes.Add(typeDef))
        {
            return;
        }

        var baseList = typeDecl switch
        {
            BodyTypeTypeDeclarationNode body => body.TypeBody.BaseList,
            _ => null
        };

        if(baseList is null)
        {
            return;
        }

        var allEntries = new List<BaseTypeRefNode>(baseList.BaseTypeRefs.Length + 1) { baseList.First };
        foreach(var entry in baseList.BaseTypeRefs)
        {
            allEntries.Add(entry);
        }

        for(var i = 0; i < allEntries.Count; i++)
        {
            var entry = allEntries[i];
            var access = CopyingMembers.Access(typeDef, entry, scopeResolver);
            if(access == CopyAccess.Never)
            {
                continue;
            }

            var resolved = ResolveBaseTypeRef(entry, typeDef);
            if(access == CopyAccess.WhereCopied && typeDef is ClassType { DisciplineSlot: { } slot } holder)
            {
                resolved = TypeSubstitution.ForParameters([slot], [CopyingMembers.CopiedSlot(holder)]).Apply(resolved, context.ProgramModel.TypeInterner);
            }

            if(i == 0 && typeDef is ConcreteType concrete && TryResolveConcreteBase(entry, concrete, resolved))
            {
                continue;
            }

            ResolveAbstractBase(entry, typeDef, resolved);
        }
    }

    /// <summary>
    /// False when the entry should be treated as an abstract; true when it is consumed, including
    /// when it is refused.
    /// </summary>
    private bool TryResolveConcreteBase(BaseTypeRefNode baseTypeRef, ConcreteType typeDef, IMistType resolved)
    {
        if(resolved is ErrorType)
        {
            // Already reported by the scope resolver.
            typeDef.BaseUnresolved = true;
            return true;
        }

        var definition = resolved is ConstructedType ct ? ct.Definition : resolved;

        if(definition is not ConcreteType resolvedConcrete)
        {
            return false;
        }

        var isSameKind = (typeDef, resolvedConcrete) switch
        {
            (ClassType, ClassType) => true,
            (StructType, StructType) => true,
            _ => false
        };

        if(!isSameKind)
        {
            var ownerKind = typeDef is ClassType ? "class" : "struct";
            var baseKind = resolvedConcrete is ClassType ? "class" : "struct";
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.BaseTypeKindMismatch, baseTypeRef, null, new EnumValue(ownerKind), new EnumValue(baseKind), new NameValue(QualifiedNameHelper.Build(baseTypeRef.Name)));
            return true;
        }

        typeDef.BaseType = (MistType)resolved;
        return true;
    }

    private void ResolveAbstractBase(BaseTypeRefNode baseTypeRef, MemberType typeDef, IMistType resolved)
    {
        if(resolved is ErrorType)
        {
            // Already reported by the scope resolver.
            return;
        }

        var definition = resolved is ConstructedType ct ? ct.Definition : resolved;

        if(definition is ConcreteType)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.ConcreteInAbstractList, baseTypeRef, null, new NameValue(QualifiedNameHelper.Build(baseTypeRef.Name)));
            return;
        }

        if(definition is not AbstractType)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.InvalidBaseType, baseTypeRef, null, new NameValue(QualifiedNameHelper.Build(baseTypeRef.Name)));
            return;
        }

        typeDef.BaseAbstractTypes.Add((MistType)resolved);
    }

    private IMistType ResolveBaseTypeRef(BaseTypeRefNode baseTypeRef, MemberType typeDef)
    {
        context.ProgramModel.ConstructorConstraintClosures.MarkSite(baseTypeRef, ClosingSite.ImplementsList, typeDef);

        return baseTypeRef.Enclosing is { } enclosing
            ? scopeResolver.ResolveNestedGeneric(
                baseTypeRef.Name, enclosing.OuterArgs, enclosing.Nested, baseTypeRef.TypeArgs, typeDef.Scope, baseTypeRef, baseTypeRef.Continuation)
            : scopeResolver.ResolveNamed(baseTypeRef.Name, baseTypeRef.TypeArgs, typeDef.Scope, baseTypeRef);
    }
}