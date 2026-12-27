using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class InheritedReceiverTests
{
    [Fact]
    public void ARefStructCanRunAnInheritedBodyThatCopiesItsBase()
    {
        var declarations = new DeclarationFragments();
        var parent = declarations.Struct("Parent");
        var child = declarations.Struct("Child");
        child.Modifiers = DeclarationFragments.Public with { IsRef = true };
        child.BaseType = parent;
        var number = declarations.Built.Type("Int32");
        var copy = new Method("Copy", number, [], DeclarationFragments.Public)
        {
            DeclaringType = parent,
            DeclarationNode = Node(),
            Body = Block(new LocalDeclarationStatement(new LocalVariable("saved", parent), new ThisExpression(Node(), parent)),
                new ReturnStatement(Literal(number, 1), number)),
        };
        parent.MethodsList.Add(copy);
        var receiver = new MemberAccessExpression(Node(), Literal(child), copy.Name, number);
        var call = new InvocationExpression(Node(), receiver, [], number, copy, []);

        var findings = declarations.Built.Analyze(new RefStructPositionAnalyzer(), new ExpressionStatement(call), declarations.Types);

        Assert.Empty(findings);
    }
}