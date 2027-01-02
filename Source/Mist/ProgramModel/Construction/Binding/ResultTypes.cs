using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed record ResultTypes(ConstructedType Type, IMistType Success, IMistType Error)
{
    private static readonly ITypeReading Reading = TypeReading.Instance;

    private ResultShape Shape => new(Type, Success, Error);

    public static ResultTypes? Of(IMistType? type)
    {
        return ResultRecognition.ShapeOf(type, Reading) is { } shape ? new ResultTypes((ConstructedType)shape.Type, shape.Success, shape.Error) : null;
    }

    public static bool IsResult(IMistType definition)
    {
        return ResultRecognition.IsResult(definition, Reading);
    }

    public static bool IsProjection(IMistType definition)
    {
        return ResultRecognition.CaseOf(definition, Reading) is not null;
    }

    public static bool IsTag(LookupResult? member)
    {
        return ResultRecognition.IsTag(member, Declaring(member), Reading);
    }

    public static bool IsPayload(LookupResult? member)
    {
        return ResultRecognition.IsPayload(member, Declaring(member), Reading);
    }

    private static MemberType? Declaring(LookupResult? member)
    {
        return (member as PropertyResult)?.Property.DeclaringType;
    }

    public static (ResultCase Case, IMistType Payload)? Projection(IMistType type)
    {
        return ResultRecognition.ProjectionOf(type, Reading) is { } projection ? (projection.Case, projection.Payload) : null;
    }

    public static Expression Formed(InvocationExpression call, TypeInterner interner)
    {
        return (Expression)ResultConstruction.Formed(call, new ResultConstructionSteps(null, interner, null));
    }

    public ResultCase? Select(IMistType from, TypeInterner? interner, Int128? constant = null)
    {
        return ResultSelection.Select(Shape, from, new ResultConversions(interner, constant), Reading);
    }

    public ResultCase? Select(TupleLiteralExpression tuple, TypeInterner interner, TupleArgumentConversion.Trials trials = default)
    {
        return ResultSelection.SelectTuple(Shape, tuple.Type, new ResultConversions(interner, null, tuple, trials), Reading);
    }

    public static bool Fits(IMistType from, IMistType to, TypeInterner? interner, Int128? constant = null)
    {
        return ResultSelection.Fits(from, to, readsConstant: true, new ResultConversions(interner, constant), Reading);
    }

    public Expression? Construct(Expression value, TypeInterner interner, (Scope Scope, BuilderContext Context)? site)
    {
        var selected = value is TupleLiteralExpression tuple ? Select(tuple, interner)
            : Select(value.Type, interner, ConstantConversion.IntegerConstant(value));
        return selected is { } chosen ? Construct(value, chosen, interner, site) : null;
    }

    public IMistType PayloadType(ResultCase selected)
    {
        return Shape.PayloadType(selected);
    }

    public Expression Construct(Expression value, ResultCase selected, TypeInterner interner, (Scope Scope, BuilderContext Context)? site)
    {
        return (Expression)ResultConstruction.Construct(value, Shape, selected, new ResultConstructionSteps(Type, interner, site), Reading);
    }

    public Property ValueProperty => ((ConcreteType)Type.Definition).PropertiesList.Single(property => property.Name == "Value");

    public Property TagProperty => ((ConcreteType)Type.Definition).PropertiesList.Single(property => property.Name == "IsSuccess");
}