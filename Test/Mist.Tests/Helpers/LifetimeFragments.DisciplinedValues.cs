using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed partial class LifetimeFragments
{
    public static Expression Converted(Expression value, string conversion)
    {
        return conversion switch
        {
            "as" => new AsExpression(HandBuiltModel.Node(), value, value.Type, AsConversionKind.Identity, null, value.Type),
            "cast" => new CastExpression(HandBuiltModel.Node(), value, value.Type, [], value.Type),
            "implicit" => new ImplicitConversionExpression(HandBuiltModel.Node(), value, value.Type, []),
            _ => throw new ArgumentOutOfRangeException(nameof(conversion)),
        };
    }

    public Expression Selected(string selection, Expression first, Expression second)
    {
        return selection switch
        {
            "switch" => new SwitchExpression(HandBuiltModel.Node(), Condition(), [arm(first, Condition()), arm(second, null)], first.Type),
            "coalesce" => new CoalesceExpression(HandBuiltModel.Node(), first, second, first.Type),
            _ => throw new ArgumentOutOfRangeException(nameof(selection)),
        };

        static SwitchArm arm(Expression result, Expression? guard)
        {
            return new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), result.Type, null), guard, result);
        }
    }

    public IMistType DisciplinedValue(string shape, SubstructuralDiscipline discipline)
    {
        ConcreteType definition = shape == "class" ? HandBuiltModel.Class("Value") : HandBuiltModel.Struct("Value");
        definition.Modifiers = new MemberModifiers { Discipline = discipline, IsRef = shape == "ref-struct" };
        definition.MethodsList.Add(new Method("Drop", Void, [], default) { DeclaringType = definition });
        definition.FieldsList.Add(new Field("Count", Int32, OwnershipKind.Unrestricted, default) { DeclaringType = definition });

        if(shape == "constructed-struct")
        {
            definition.TypeParametersList.Add(new TypeParameter("T", 0, definition.Scope, definition));
        }

        return shape == "constructed-struct" ? new ConstructedType(definition, [Int32]) : definition;
    }

    public IReadOnlyList<Diagnostic> AnalyzeMoves(Block body, IMistType valueType)
    {
        return Model.Analyze(new OwnershipCheckAnalyzer(), body, [Definition(valueType), Holder, Sink]);
    }

    public static NewExpression Fresh(IMistType type)
    {
        return new NewExpression(HandBuiltModel.Node(), type, [], null, [], []);
    }

    public MemberAccessExpression Count(LocalVariable local, int offset = 37)
    {
        var definition = Definition(local.Type);
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(offset), local);
        var field = definition.FieldsList.Single(field => field.Name == "Count");
        return new MemberAccessExpression(HandBuiltModel.Node(offset), receiver, field.Name, Int32, member: new FieldResult(field, definition, []));
    }

    private static ConcreteType Definition(IMistType type)
    {
        return (ConcreteType)(type is ConstructedType constructed ? constructed.Definition : type);
    }

    public Statement MoveValue(string operation, LocalVariable source, LocalVariable destination)
    {
        var value = Ref(source);
        switch(operation)
        {
            case "initialize":
                return Declare(destination, value);
            case "assign":
                return Run(Assign(destination, value));
            case "owned-argument":
                return Run(Call(new Method("Take", Void, [Owned("value", source.Type)], new MemberModifiers { IsStatic = true }) { DeclaringType = Sink }, value));
            case "owned-receiver":
                var definition = Definition(source.Type);
                var consume = new Method("Consume", Void, [], default) { DeclaringType = definition, DeclaredThisTier = ThisTier.Owned };
                definition.MethodsList.Add(consume);
                return Run(new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), value, consume.Name, Void), [], Void, consume, []));
            case "owned-field":
                var holder = new LocalVariable("holder", Holder) { Parameter = Owned("holder", Holder, OwnershipKind.Borrowed) };
                var field = new Field("Kept", source.Type, OwnershipKind.Unrestricted, default) { DeclaringType = Holder };
                Holder.FieldsList.Add(field);
                var slot = new MemberAccessExpression(HandBuiltModel.Node(), Ref(holder), field.Name, field.Type, member: new FieldResult(field, Holder, []));
                return Run(new AssignmentExpression(HandBuiltModel.Node(), slot, value, field.Type));
            case "return":
                return Return(value);
            case "drop":
                return Run(Drop(source));
            default:
                throw new ArgumentOutOfRangeException(nameof(operation));
        }
    }
}