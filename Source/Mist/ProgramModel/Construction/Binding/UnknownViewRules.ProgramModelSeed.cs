using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Binding;

internal readonly struct HiddenMember(string name, string operation, ITypeParameter parameter)
{
    public string Name { get; } = name;

    public string Operation { get; } = operation;

    public ITypeParameter Parameter { get; } = parameter;
}

internal readonly struct HiddenAssignment(HiddenMember member, IMistType receiver)
{
    public HiddenMember Member { get; } = member;

    public IMistType Receiver { get; } = receiver;
}

internal interface IUnknownViewMember
{
    IEnumerable<ITypeParameter>? Writes(bool isStore);

    IMistType Close(ITypeParameter written);
}

internal interface IUnknownViewMethod : IUnknownViewMember
{
    string Name { get; }

    bool IsDefault { get; }

    IEnumerable<IUnknownViewMethod>? Answers();

    IEnumerable<ITypeParameter> SignatureWrites();
}

internal interface IUnknownViewGroup
{
    int Count { get; }

    int LessSpecificCount { get; }

    IUnknownViewMethod Method(int index);

    IUnknownViewMethod LessSpecific(int index);
}

internal interface IUnknownViewTarget
{
    LookupResult? Member { get; }

    bool IsElement { get; }

    IMistType? ReferencedType { get; }

    IMistType? ReceiverType { get; }

    IUnknownViewMember? Reach(IConstructedType owner);
}

internal sealed class UnknownViewSelection(IReadOnlyList<int> kept, IReadOnlyList<int> lessSpecific, HiddenMember? hidden, bool isUnchanged)
{
    public IReadOnlyList<int> Kept { get; } = kept;

    public IReadOnlyList<int> LessSpecific { get; } = lessSpecific;

    public HiddenMember? Hidden { get; } = hidden;

    public bool IsUnchanged { get; } = isUnchanged;
}

/// <summary>
/// What a receiver closed with <c>unknown</c> may still reach (unknown-type Requirement 10). A member
/// is hidden when the storage it writes is typed by a parameter the receiver binds to <c>unknown</c>:
/// the value stored would be the top type, where the runtime object holds the concrete argument it was
/// built with. A receiver inside the declaring body is open, binds nothing to <c>unknown</c>, and hides nothing.
/// </summary>
internal sealed class UnknownViewRules(ITypeWalkAdapter walk, Func<IMistType, IMistType> unwrap)
{
    public bool IsClosedWithUnknown(IMistType receiver)
    {
        return View(receiver) is not null;
    }

    private IConstructedType? View(IMistType receiver)
    {
        return unwrap(receiver) is IConstructedType constructed && BearsUnknown(constructed) ? constructed : null;
    }

    private bool BearsUnknown(IMistType entity)
    {
        return ParameterOccurrenceQuery.BearsUnknown(entity, walk);
    }

    public ITypeParameter? HiddenBy(IEnumerable<ITypeParameter> writes, IUnknownViewMember member)
    {
        foreach(var written in writes)
        {
            if(BearsUnknown(member.Close(written)))
            {
                return written;
            }
        }

        return null;
    }

    public UnknownViewSelection Declared(IUnknownViewGroup group)
    {
        return Select(group, Called);
    }

    public UnknownViewSelection Extensions(IUnknownViewGroup group)
    {
        var selection = Select(group, Writing);

        if(selection.Kept.Count == 0)
        {
            return selection;
        }

        var rest = new List<int>();

        for(var i = 0; i < group.LessSpecificCount; i++)
        {
            if(Writing(group.LessSpecific(i)) is null)
            {
                rest.Add(i);
            }
        }

        return new UnknownViewSelection(selection.Kept, rest, selection.Hidden, false);
    }

    private static UnknownViewSelection Select(IUnknownViewGroup group, Func<IUnknownViewMethod, HiddenMember?> judge)
    {
        HiddenMember? hidden = null;
        var kept = new List<int>(group.Count);

        for(var i = 0; i < group.Count; i++)
        {
            if(judge(group.Method(i)) is { } found)
            {
                hidden ??= found;
            }
            else
            {
                kept.Add(i);
            }
        }

        return new UnknownViewSelection(kept, [], hidden, kept.Count == group.Count);
    }

    private HiddenMember? Writing(IUnknownViewMethod method)
    {
        return method.Writes(false) is { } writes ? Written(method, writes) : null;
    }

    private HiddenMember? Written(IUnknownViewMethod method, IEnumerable<ITypeParameter> writes)
    {
        return HiddenBy(writes, method) is { } parameter ? new HiddenMember(method.Name, "called", parameter) : null;
    }

    private HiddenMember? Called(IUnknownViewMethod method)
    {
        if(method.Writes(false) is not { } writes)
        {
            return null;
        }

        return Written(method, writes) ?? (method.IsDefault ? Answered(method) : null);
    }

    private HiddenMember? Answered(IUnknownViewMethod method)
    {
        if(method.Answers() is not { } answers)
        {
            return Written(method, method.SignatureWrites());
        }

        foreach(var answer in answers)
        {
            if(Writing(answer) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    public HiddenMember? Accessed(LookupResult found, bool reads, bool stores, Func<IUnknownViewMember> reach)
    {
        return found switch
        {
            FieldResult field when stores => Judge(field.Declared.Name, reach(), false, true),
            PropertyResult property => Judge(property.Declared.Name, reach(), reads, stores),
            _ => null,
        };
    }

    public HiddenMember? Element(IUnknownViewMember indexer, bool reads, bool stores)
    {
        return Judge("this[]", indexer, reads, stores);
    }

    private HiddenMember? Judge(string name, IUnknownViewMember member, bool reads, bool stores)
    {
        if(stores && member.Writes(true) is { } written && HiddenBy(written, member) is { } assigned)
        {
            return new HiddenMember(name, "assigned", assigned);
        }

        if(reads && member.Writes(false) is { } reading && HiddenBy(reading, member) is { } read)
        {
            return new HiddenMember(name, "read", read);
        }

        return null;
    }

    public HiddenMember? IntrinsicElement(IMistType receiver)
    {
        if(unwrap(receiver) is not IConstructedType constructed)
        {
            return null;
        }

        foreach(var parameter in walk.Parameters(constructed.Definition).Cast<ITypeParameter>())
        {
            if(!walk.IsDependentArgument(constructed, parameter.Ordinal)
                && parameter.Ordinal < constructed.TypeArguments.Count
                && BearsUnknown(constructed.TypeArguments[parameter.Ordinal]))
            {
                return new HiddenMember("this[]", "assigned", parameter);
            }
        }

        return null;
    }

    public HiddenAssignment? Assigned(IUnknownViewTarget target)
    {
        if(!target.IsElement && target.Member is not (FieldResult or PropertyResult))
        {
            return null;
        }

        return (target.ReferencedType ?? target.ReceiverType) is { } written
            && View(written) is { } owner
            && target.Reach(owner) is { } member
            && Stored(target.Member, member) is { } hidden
                ? new HiddenAssignment(hidden, owner)
                : null;
    }

    private HiddenMember? Stored(LookupResult? found, IUnknownViewMember member)
    {
        return found is null ? Element(member, false, true) : Accessed(found, false, true, () => member);
    }
}