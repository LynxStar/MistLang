using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Helpers;

internal sealed class ResultModel
{
    public HandBuiltModel Built { get; } = new();
    public ClassType Definition { get; } = new("Result<,>", "Standard", null, null, null) { Modifiers = new MemberModifiers { IsSealed = true } };
    public IMistType Integer => Built.Type("Int32");
    public IMistType Text => Built.Type("String");
    public IMistType Boolean => Built.Type("Boolean");
    public IMistType Void => Built.Type("Void");
    public RefinedType True { get; }
    public RefinedType False { get; }

    /// <param name="projected">Whether T is Standard's @discipline slot, making Value its auto-implemented projected storage.</param>
    public ResultModel(bool projected = false)
    {
        True = new RefinedType(Boolean, Node(), "True") { Predicate = Tag(true) };
        False = new RefinedType(Boolean, Node(), "False") { Predicate = Tag(false) };
        var t = new TypeParameter("T", 0, Definition.Scope, Definition) { ProjectedOwnership = projected ? OwnershipKind.Owned : null };
        var e = new TypeParameter("E", 1, Definition.Scope, Definition);
        Definition.TypeParametersList.AddRange([t, e]);
        var value = Built.Interner.GetOrCreateUnionType([t, e]);
        Definition.PropertiesList.Add(new Property("Value", value, default) { DeclaringType = Definition, Getter = new PropertyAccessor { IsAuto = projected } });
        Definition.PropertiesList.Add(new Property("IsSuccess", Boolean, default) { DeclaringType = Definition, Getter = new PropertyAccessor() });
        Definition.ConstructorsList.Add(new Constructor("Result", Definition, [new Parameter("value", t)], default));
    }

    public ConstructedType Result(IMistType success, IMistType error)
    {
        return Built.Interner.GetOrCreateConstructedType(Definition, [success, error]);
    }

    public ConstructedType Projection(IMistType payload, bool success, SubstructuralDiscipline discipline = SubstructuralDiscipline.None)
    {
        var definition = new ClassType(success ? "ResultSuccess<>" : "ResultFailure<>", "Standard", null, null, null) { Modifiers = new MemberModifiers { Discipline = discipline } };
        var parameter = new TypeParameter("T", 0, definition.Scope, definition)
        { ProjectedOwnership = discipline == SubstructuralDiscipline.None ? null : OwnershipKind.Owned };
        if(discipline != SubstructuralDiscipline.None)
        {
            parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Affine));
        }

        definition.TypeParametersList.Add(parameter);
        definition.FieldsList.Add(new Field("Payload", parameter, default, default) { DeclaringType = definition });
        definition.ConstructorsList.Add(new Constructor(definition.Name, definition, [new Parameter("payload", parameter, new ParameterModifier(false, false, discipline == SubstructuralDiscipline.None ? OwnershipKind.Unrestricted : OwnershipKind.Owned))], default));
        return Built.Interner.GetOrCreateConstructedType(definition, [payload]);
    }

    public ComparisonPattern Tag(bool success)
    {
        return new ComparisonPattern(Node(), Boolean, ComparisonKind.Equal, Literal(Boolean, success));
    }

    public ResultPropagationExpression Propagate(Expression operand, IMistType? destination)
    {
        var shape = ResultTypes.Of(operand.Type) ?? new ResultTypes(Result(Integer, Text), Integer, Text);
        var error = new ElementReadExpression(Node(), shape.Error, operand);
        var target = ResultTypes.Of(destination);
        Expression returned = target is null ? error : new ResultConstructionExpression(Node(), error, target.Type, ResultCase.Failure);
        return new ResultPropagationExpression(Node(), operand, shape, error, new ReturnStatement(returned, destination));
    }

    public MemberAccessExpression Value(Expression operand)
    {
        var shape = ResultTypes.Of(operand.Type)!;
        var property = shape.ValueProperty;
        return new MemberAccessExpression(Node(), operand, property.Name, Built.Interner.GetOrCreateUnionType([shape.Success, shape.Error]),
            member: new PropertyResult(property, shape.Type, []));
    }

    public IsPatternExpression Matches(Expression result, IMistType tested, LocalVariable binding)
    {
        var value = Value(result);
        return new IsPatternExpression(Node(), value, new TypeTestPattern(Node(), tested, binding, tested) { UnionInput = (UnionType)value.Type }, Boolean);
    }
}