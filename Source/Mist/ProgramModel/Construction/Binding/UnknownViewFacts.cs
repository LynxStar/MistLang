using Mist.ProgramModel.Construction.Binding.StorageWrites;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal class UnknownViewMember(object member, TypeSubstitution closing, BuilderContext context) : IUnknownViewMember
{
    public IEnumerable<ITypeParameter>? Writes(bool isStore)
    {
        return context.StorageWrites.TryWrites(member, isStore ? StorageAccess.Write : StorageAccess.Read, context, out var writes) ? writes : null;
    }

    public IMistType Close(ITypeParameter written)
    {
        return closing.Apply(written, context.ProgramModel.TypeInterner);
    }
}

internal sealed class UnknownViewMethod(Method method, TypeSubstitution closing, ConstructedType? receiver, BuilderContext context)
    : UnknownViewMember(method, closing, context), IUnknownViewMethod
{
    private readonly BuilderContext context = context;

    public string Name => method.Name;

    public bool IsDefault => receiver is not null && DefaultAnswers.SlotOwner(method) is not null;

    public IEnumerable<IUnknownViewMethod>? Answers()
    {
        var interner = context.ProgramModel.TypeInterner;

        return receiver is not null && DefaultAnswers.SlotOwner(method) is { } slotOwner
            && DefaultAnswers.ClassAnswering(receiver, slotOwner, interner) is { } answering
                ? DefaultAnswers.Qualified(answering, method, method.DefaultClosing, interner)
                    .Select(answer => new UnknownViewMethod(answer.Filler, answer.Closing, null, context))
                : null;
    }

    public IEnumerable<ITypeParameter> SignatureWrites()
    {
        return StorageWriteSummaries.FromSignature(method, StorageAccess.Read);
    }
}

/// <summary>
/// A method group as the rules read it. Extension methods are closed over their block's parameters by the
/// receiver rather than reached through its construction, so without a receiver the block's closing is read.
/// </summary>
internal sealed class UnknownViewGroup(MethodGroupResult group, ConstructedType? receiver, BuilderContext context) : IUnknownViewGroup
{
    public int Count => group.Methods.Count;

    public int LessSpecificCount => group.LessSpecific?.Count ?? 0;

    public IUnknownViewMethod Method(int index)
    {
        var method = group.Methods[index];

        if(receiver is null)
        {
            return new UnknownViewMethod(method, method.BlockClosing, null, context);
        }

        var path = group.Paths?.GetValueOrDefault(method);
        return new UnknownViewMethod(method, TypeSubstitution.ForPath(receiver, path, context.ProgramModel.TypeInterner), receiver, context);
    }

    public IUnknownViewMethod LessSpecific(int index)
    {
        var method = group.LessSpecific![index];
        return new UnknownViewMethod(method, method.BlockClosing, null, context);
    }
}

internal sealed class UnknownViewTarget(Expression target, BuilderContext context) : IUnknownViewTarget
{
    private readonly Expression? receiver = (target as MemberAccessExpression)?.Receiver ?? (target as IndexExpression)?.Receiver;

    public LookupResult? Member => (target as MemberAccessExpression)?.Member;

    public bool IsElement => target is IndexExpression { Indexer.DeclaringType: not null };

    public IMistType? ReferencedType => (receiver as TypeReferenceExpression)?.ReferencedType;

    public IMistType? ReceiverType => receiver?.Type;

    public IUnknownViewMember? Reach(IConstructedType owner)
    {
        var closed = (ConstructedType)owner;

        return target switch
        {
            MemberAccessExpression { Member: { } found } => UnknownViews.Reached(found, closed, context),
            IndexExpression { Indexer: { DeclaringType: { } declaring } indexer }
                when Ancestry.SubstitutionTo(closed, declaring, context.ProgramModel.TypeInterner) is { } substitution
                => new UnknownViewMember(indexer, substitution, context),
            _ => null,
        };
    }
}