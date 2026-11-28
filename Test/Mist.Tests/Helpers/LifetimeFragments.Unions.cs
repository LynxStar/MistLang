using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed partial class LifetimeFragments
{
    public ClassType Text => Model.Type("String");

    public UnionType TokenOrText => new([Text, Token]);

    public UnionType Optional(IMistType member)
    {
        return new UnionType([member, Void]);
    }

    public Method Taking(string name, IMistType type)
    {
        return Static(name, Void, new Parameter("u", type));
    }

    public Method Making(string name, IMistType type)
    {
        var method = new Method(name, type, [], new MemberModifiers { IsStatic = true }) { DeclaringType = Sink, ReturnOwnership = OwnershipKind.Owned };
        Sink.MethodsList.Add(method);
        return method;
    }

    public IsPatternExpression Moving(Expression scrutinee, LocalVariable binding)
    {
        return Testing(scrutinee, binding, moves: true);
    }

    public IsPatternExpression Lending(Expression scrutinee, LocalVariable binding)
    {
        return Testing(scrutinee, binding, moves: false);
    }

    private IsPatternExpression Testing(Expression scrutinee, LocalVariable binding, bool moves)
    {
        var constituent = scrutinee.Type is UnionType ? binding.Type : null;
        return new IsPatternExpression(
            HandBuiltModel.Node(), scrutinee, new TypeTestPattern(HandBuiltModel.Node(), binding.Type, binding, constituent) { MovesScrutinee = moves }, Boolean);
    }

    public BinaryExpression Both(Expression left, Expression right)
    {
        return new BinaryExpression(HandBuiltModel.Node(), left, BinaryOperatorKind.LogicalAnd, right, Boolean);
    }

    public BinaryExpression Either(Expression left, Expression right)
    {
        return new BinaryExpression(HandBuiltModel.Node(), left, BinaryOperatorKind.LogicalOr, right, Boolean);
    }

    public static IfStatement When(Expression condition, Block then, Block? otherwise = null)
    {
        return new IfStatement(condition, then, otherwise);
    }
}