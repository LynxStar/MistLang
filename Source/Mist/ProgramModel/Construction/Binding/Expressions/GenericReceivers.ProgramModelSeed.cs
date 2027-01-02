using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal readonly struct ReceiverRead
{
    public IFailureValue Member { get; }
    public bool Pending { get; }

    public ReceiverRead(IFailureValue member, bool pending)
    {
        Member = member;
        Pending = pending;
    }
}

internal interface IReceiverOwner
{
    bool HasCaptures { get; }
    IFailureValue Error();
    bool IsAccess(IFailureValue member);
    bool IsGroup(IFailureValue member);
    bool IsError(IFailureValue member);
    IFailureValue AttachAccess(IFailureValue member);
    IFailureValue AttachGroup(IFailureValue member);
    void ReportOutsideBody(int index);
}

internal interface IReceiverSteps : IReceiverOwner
{
    bool Nested { get; }
    string MemberName { get; }
    IMistType ResolveNested();
    IMistType Definition();
    bool IsErrorType(IMistType entity);
    IReadOnlyList<IMistType> Arguments(IMistType definition);
    IReadOnlyList<IMistType> Pack(IMistType definition, IReadOnlyList<IMistType> arguments);
    IConstructedType? Enclosing(IMistType definition);
    void Record(IMistType definition, IReadOnlyList<IMistType> arguments, IConstructedType? enclosing);
    IMistType Construct(IMistType definition, IReadOnlyList<IMistType> arguments, IConstructedType? enclosing);
    IMistType Expand(ITypeAlias alias, IReadOnlyList<IMistType> arguments);
    IProperty? Projection(ITypeParameter parameter);
    PropertyResult Property(ITypeAlias alias, IReadOnlyList<IMistType> arguments, IProperty projected);
    bool Refuse(IConstructedType closing, PropertyResult read);
    IFailureValue Project(IMistType expanded, PropertyResult read);
    IFailureValue FailedProjection(IMistType expanded, PropertyResult read);
    IFailureValue Lookup(IMistType receiver);
    IFailureValue State(IFailureValue member);
    IFailureValue Invoke(IFailureValue stated, bool pending);
}

internal static class GenericReceivers
{
    public static ReceiverRead Bind(IReceiverSteps steps, bool callee)
    {
        return Attach(Read(steps), callee, steps);
    }

    public static ReceiverRead Attach(ReceiverRead read, bool callee, IReceiverOwner steps)
    {
        if(!read.Pending)
        {
            return read;
        }

        var member = read.Member;
        if(callee && steps.IsGroup(member))
        {
            return read;
        }

        if(!steps.HasCaptures || steps.IsError(member))
        {
            return new ReceiverRead(member, false);
        }

        if(steps.IsAccess(member))
        {
            return new ReceiverRead(steps.AttachAccess(member), false);
        }

        if(steps.IsGroup(member))
        {
            return new ReceiverRead(steps.AttachGroup(member), false);
        }

        steps.ReportOutsideBody(0);
        return new ReceiverRead(steps.Error(), false);
    }

    public static IFailureValue Call(IReceiverSteps steps)
    {
        var read = Read(steps);
        var stated = steps.State(read.Member);
        return steps.Invoke(stated, read.Pending);
    }

    private static ReceiverRead Read(IReceiverSteps steps)
    {
        if(steps.Nested)
        {
            var nested = steps.ResolveNested();
            if(steps.IsErrorType(nested))
            {
                return new ReceiverRead(steps.Error(), false);
            }

            return new ReceiverRead(steps.Lookup(nested), true);
        }

        var definition = steps.Definition();
        if(steps.IsErrorType(definition))
        {
            return new ReceiverRead(steps.Error(), false);
        }

        var arguments = steps.Pack(definition, steps.Arguments(definition));
        var enclosing = steps.Enclosing(definition);
        if(definition is ITypeAlias alias)
        {
            var expanded = steps.Expand(alias, arguments);
            var parameters = alias.TypeParameters;
            for(var i = 0; i < parameters.Count; i++)
            {
                if(steps.Projection(parameters[i]) is IProperty projected && projected.Name == steps.MemberName)
                {
                    var read = steps.Property(alias, arguments, projected);
                    if(steps.Refuse(read.Path[0], read))
                    {
                        return new ReceiverRead(steps.FailedProjection(expanded, read), false);
                    }

                    return new ReceiverRead(steps.Project(expanded, read), false);
                }
            }

            return new ReceiverRead(steps.Lookup(expanded), true);
        }

        steps.Record(definition, arguments, enclosing);
        var constructed = steps.Construct(definition, arguments, enclosing);
        return new ReceiverRead(steps.Lookup(constructed), true);
    }
}