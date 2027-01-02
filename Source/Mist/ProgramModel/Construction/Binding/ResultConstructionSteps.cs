using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed class ResultConstructionSteps(
    ConstructedType? result, TypeInterner interner, (Scope Scope, BuilderContext Context)? site) : IResultConstructionSteps
{
    public IFailureValue? Projected(IFailureValue value)
    {
        return ResultTransfers.Projected((Expression)value);
    }

    public bool IsOwned(IMistType subject)
    {
        return OwnedDeclarations.IsOwned(subject);
    }

    public IFailureValue ReadPayload(IFailureValue projection, IConcreteType definition, IMistType payload, bool moves)
    {
        var value = (Expression)projection;
        var field = ((ConcreteType)definition).FieldsList.Single(field => field.Name == "Payload");
        return new MemberAccessExpression(value.Node, value, field.Name, payload, member: new FieldResult(field, definition, [])) { MovesReceiver = moves };
    }

    public IFailureValue Convert(IFailureValue value, IMistType target)
    {
        return ImplicitConversions.At((Expression)value, target, interner, site);
    }

    public IFailureValue Construct(IFailureValue value, IFailureValue payload, ResultCase selected)
    {
        return new ResultConstructionExpression(((Expression)value).Node, (Expression)payload, result!, selected);
    }

    public IFailureValue Own(IFailureValue call, IConstructedType projection, IConstructor constructor, IFailureValue payload)
    {
        var closed = (ConstructedType)projection;
        var chosen = (Constructor)constructor;
        return new NewExpression(((Expression)call).Node, closed, [(Expression)payload], chosen, [],
            [TypeSubstitution.ForReceiver(closed).Apply(chosen.ParametersList[0].Type, interner)]);
    }
}