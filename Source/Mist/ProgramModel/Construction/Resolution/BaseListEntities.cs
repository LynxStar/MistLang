using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Resolution;

internal sealed class BaseListEntities(BuilderContext context, ScopeResolver scopeResolver, MemberType owner) : IBaseListEntities
{
    public BaseEntryAccess AccessOf(BaseTypeRefNode entry)
    {
        return CopyingMembers.Access(owner, entry, scopeResolver) switch
        {
            CopyAccess.Never => BaseEntryAccess.Withheld,
            CopyAccess.WhereCopied => BaseEntryAccess.Copied,
            _ => BaseEntryAccess.Written,
        };
    }

    public IMistType Resolve(BaseTypeRefNode entry)
    {
        context.ProgramModel.ConstructorConstraintClosures.MarkSite(entry, ClosingSite.ImplementsList, owner);

        return entry.Enclosing is { } enclosing
            ? scopeResolver.ResolveNestedGeneric(
                entry.Name, enclosing.OuterArgs, enclosing.Nested, entry.TypeArgs, owner.Scope, entry, entry.Continuation)
            : scopeResolver.ResolveNamed(entry.Name, entry.TypeArgs, owner.Scope, entry);
    }

    public IMistType AsCopied(IMistType resolved)
    {
        var holder = (ClassType)owner;

        return TypeSubstitution.ForParameters([holder.DisciplineSlot!], [CopyingMembers.CopiedSlot(holder)])
            .Apply(resolved, context.ProgramModel.TypeInterner);
    }

    public bool IsFailed(IMistType resolved)
    {
        return resolved is ErrorType;
    }

    public void Record(BaseTypeRefNode entry, IMistType resolved, BaseEntryOutcome outcome)
    {
        switch(outcome)
        {
            case BaseEntryOutcome.Base:
                ((ConcreteType)owner).BaseType = (MistType)resolved;
                break;
            case BaseEntryOutcome.Abstract:
                owner.BaseAbstractTypes.Add((MistType)resolved);
                break;
            case BaseEntryOutcome.UnresolvedBase:
                ((ConcreteType)owner).BaseUnresolved = true;
                break;
            case BaseEntryOutcome.ClassListsStruct:
                Report(ProgramModelDiagnostics.BaseTypeKindMismatch, entry, new EnumValue("class"), new EnumValue("struct"), Written(entry));
                break;
            case BaseEntryOutcome.StructListsClass:
                Report(ProgramModelDiagnostics.BaseTypeKindMismatch, entry, new EnumValue("struct"), new EnumValue("class"), Written(entry));
                break;
            case BaseEntryOutcome.ConcreteAmongAbstracts:
                Report(ProgramModelDiagnostics.ConcreteInAbstractList, entry, Written(entry));
                break;
            case BaseEntryOutcome.NotAbstract:
                Report(ProgramModelDiagnostics.InvalidBaseType, entry, Written(entry));
                break;
            default:
                break;
        }
    }

    private void Report(MistDiagnostic descriptor, BaseTypeRefNode entry, params ReadOnlySpan<SlotValue> arguments)
    {
        context.Diagnostics.ReportAtNodeTyped(descriptor, entry, null, arguments);
    }

    private static NameValue Written(BaseTypeRefNode entry)
    {
        return new NameValue(QualifiedNameHelper.Build(entry.Name));
    }
}