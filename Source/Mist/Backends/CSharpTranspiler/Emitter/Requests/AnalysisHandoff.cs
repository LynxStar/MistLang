using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.Generated;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Emitter.Requests;

internal sealed record BodyRequest(
    Method Method,
    Block Body,
    TypeSubstitution Closing,
    BodyContent Content,
    ReleaseDuties Duties,
    CloneDerivation Clones,
    IMistType Truth,
    IMistType Integer,
    object? OwnedReceiver = null,
    IMistType? Unit = null,
    IMistType? Receiver = null,
    MemberTable? Writer = null)
{
    public (MethodKey Target, Field Receiver)? ForwardTo { get; init; }

    public IMistType? Index { get; init; }

    public IMistType? Range { get; init; }

    public IMistType? MutableSpan { get; init; }

    public IMistType? Text { get; init; }

    public IMistType? Character { get; init; }

    public ValueClosings Values { get; init; } = new();
}

internal sealed class AnalysisHandoff(Model model, ProgramFacts facts)
{
    public IMistType Integer => Required(WellKnownTypes.Int32);

    public IMistType Unit => Required(WellKnownTypes.Void);

    public ProgramFacts Facts { get; } = facts;

    public BodyRequest Request(Method method, TypeSubstitution closing, IReadOnlyList<int>? retained = null,
        (MethodKey Target, Field Receiver)? forwardTo = null)
    {
        var body = forwardTo is null ? method.Body : null;
        body ??= forwardTo is not null || method is CastOperator { CopiesClone: true } or { IsDerivedClone: true }
            ? new Block(new BlockNode())
            : throw new UnsupportedConstructException($"bodyless member {method.Name}");
        var owner = Facts.Receiver(method);
        var (content, duties) = Facts.Read(method, body, closing, owner, retained);
        return new BodyRequest(method, body, closing, content, duties, model.Clones,
            Required(WellKnownTypes.Boolean), Integer, owner, Unit)
        {
            ForwardTo = forwardTo,
            Index = Required(WellKnownTypes.Index),
            Range = Required(WellKnownTypes.Range),
            MutableSpan = Required(WellKnownTypes.Span),
            Text = Required(WellKnownTypes.String),
            Character = Required(WellKnownTypes.Char),
        };
    }

    private IMistType Required(WellKnownType type)
    {
        return model.FindType(type.Namespace, type.Name) ?? throw new UnsupportedConstructException($"missing {type.Name}");
    }
}