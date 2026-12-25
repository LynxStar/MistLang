using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal enum ResultCase
{
    Success,
    Failure,
}

internal sealed record ResultTypes(ConstructedType Type, IMistType Success, IMistType Error)
{
    public static ResultTypes? Of(IMistType? type)
    {
        return type is ConstructedType { TypeArguments: [var success, var error] } result && IsResult(result.Definition)
            ? new ResultTypes(result, success, error)
            : null;
    }

    public static bool IsResult(IMistType definition)
    {
        return Declared(definition).FullyQualifiedName == "Standard.Result<,>";
    }

    public static bool IsProjection(IMistType definition)
    {
        return Case(definition) is not null;
    }

    private static ResultCase? Case(IMistType definition)
    {
        return Declared(definition).FullyQualifiedName switch
        {
            "Standard.ResultSuccess<>" => ResultCase.Success,
            "Standard.ResultFailure<>" => ResultCase.Failure,
            _ => null,
        };
    }

    private static IMistType Declared(IMistType definition)
    {
        return definition is ClassType { ProjectionSource: { } source } ? source : definition;
    }

    public static bool IsTag(LookupResult? member)
    {
        return IsProperty(member, "IsSuccess");
    }

    public static bool IsPayload(LookupResult? member)
    {
        return IsProperty(member, "Value");
    }

    private static bool IsProperty(LookupResult? member, string name)
    {
        return member is PropertyResult { Property: { DeclaringType: { } declaring } property } && property.Name == name && IsResult(declaring);
    }

    public static (ResultCase Case, IMistType Payload)? Projection(IMistType type)
    {
        return type is ConstructedType { TypeArguments: [var payload] } projection && Case(projection.Definition) is { } selected
            ? (selected, payload) : null;
    }

    public static Expression Formed(InvocationExpression call, TypeInterner interner)
    {
        return ResultTransfers.Projected(call) is { } payload && OwnedDeclarations.IsOwned(call.Type)
            && call.Type is ConstructedType { Definition: ClassType { ConstructorsList: [var constructor] } } projection
            ? new NewExpression(call.Node, projection, [payload], constructor, [],
                [TypeSubstitution.ForReceiver(projection).Apply(constructor.ParametersList[0].Type, interner)])
            : call;
    }

    public ResultCase? Select(IMistType from, TypeInterner? interner, Int128? constant = null)
    {
        if(Projection(from) is { } projection)
        {
            return Fits(projection.Payload, projection.Case == ResultCase.Success ? Success : Error, interner) ? projection.Case : null;
        }

        if(Of(from) is not null)
        {
            return null;
        }

        return SelectCases(Fits(from, Success, interner, constant), Fits(from, Error, interner, constant));
    }

    public ResultCase? Select(TupleLiteralExpression tuple, TypeInterner interner, TupleArgumentConversion.Trials trials = default)
    {
        return SelectCases(FitsPayload(tuple, Success, interner, trials), FitsPayload(tuple, Error, interner, trials));
    }

    private static ResultCase? SelectCases(bool success, bool failure)
    {
        return success == failure ? null : success ? ResultCase.Success : ResultCase.Failure;
    }

    private static bool FitsPayload(TupleLiteralExpression tuple, IMistType target, TypeInterner interner, TupleArgumentConversion.Trials trials)
    {
        return Fits(tuple.Type, target, interner)
            || (Of(target) is null && TupleArgumentConversion.Accepts(tuple, target, interner, trials));
    }

    public static bool Fits(IMistType from, IMistType to, TypeInterner? interner, Int128? constant = null)
    {
        if(Of(to) is not null && !ConversionRelation.IsIdentity(from, to))
        {
            return false;
        }

        return ConversionClassifier.Classify(from, to, interner) is ConversionKind.Identity or ConversionKind.Implicit
            || (constant is { } value && ConstantConversion.Fits(value, from, to));
    }

    public Expression? Construct(Expression value, TypeInterner interner, (Scope Scope, BuilderContext Context)? site)
    {
        var selected = value is TupleLiteralExpression tuple ? Select(tuple, interner)
            : Select(value.Type, interner, ConstantConversion.IntegerConstant(value));
        if(selected is null)
        {
            return null;
        }

        return Construct(value, selected.Value, interner, site);
    }

    public IMistType PayloadType(ResultCase selected)
    {
        return selected == ResultCase.Success ? Success : Error;
    }

    public Expression Construct(Expression value, ResultCase selected, TypeInterner interner, (Scope Scope, BuilderContext Context)? site)
    {
        var payload = ResultTransfers.Projected(value) ?? value;
        if(ReferenceEquals(payload, value) && Projection(value.Type) is { } projection && value.Type is ConstructedType { Definition: ConcreteType definition })
        {
            payload = new MemberAccessExpression(value.Node, value, "Payload", projection.Payload,
                member: new FieldResult(definition.FieldsList.Single(field => field.Name == "Payload"), definition, []))
            { MovesReceiver = OwnedDeclarations.IsOwned(value.Type) };
        }

        return new ResultConstructionExpression(value.Node, ImplicitConversions.At(payload, PayloadType(selected), interner, site), Type, selected);
    }

    public Property ValueProperty => ((ConcreteType)Type.Definition).PropertiesList.Single(property => property.Name == "Value");

    public Property TagProperty => ((ConcreteType)Type.Definition).PropertiesList.Single(property => property.Name == "IsSuccess");
}