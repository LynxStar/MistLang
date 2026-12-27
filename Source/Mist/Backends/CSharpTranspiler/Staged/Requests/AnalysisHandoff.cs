using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.ProgramModel;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Staged.Requests;

internal sealed record BodyRequest(
    Method Method,
    Block Body,
    TypeSubstitution Closing,
    IReleaseDuties Duties,
    CloneDerivation Clones,
    IMistType Truth,
    IMistType Integer,
    object? OwnedReceiver = null,
    TemporaryOwners? Temporaries = null,
    IMistType? Unit = null,
    IMistType? Receiver = null,
    MemberTable? Writer = null)
{
    public ValueClosings Values { get; init; } = new();
}

internal sealed class AnalysisHandoff(Model model)
{
    public ProgramFacts Facts { get; } = new(model);

    public BodyRequest Request(Method method, TypeSubstitution closing)
    {
        var body = method.Body ?? throw new UnsupportedConstructException($"bodyless member {method.Name}");
        var owner = ProgramFacts.Receiver(method);
        var temporaries = Facts.Temporaries();
        return new BodyRequest(method, body, closing, Facts.Duties(method, body, closing, owner, temporaries), model.Clones,
            Required(WellKnownTypes.Boolean), Required(WellKnownTypes.Int32), owner, temporaries, Required(WellKnownTypes.Void));
    }

    private IMistType Required(WellKnownType type)
    {
        return model.FindType(type.Namespace, type.Name) ?? throw new UnsupportedConstructException($"missing {type.Name}");
    }
}