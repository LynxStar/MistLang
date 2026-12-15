using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class AbstractArgumentValueTests
{
    [Theory]
    [InlineData(true, false, false, null)]
    [InlineData(true, true, false, null)]
    [InlineData(false, false, false, "MIST0645")]
    [InlineData(false, true, false, "MIST0645")]
    [InlineData(true, false, true, "MIST0645")]
    public void AnAbstractCallNeedsAnExactValueEvenWhenTheLocalTypeMatches(bool exact, bool reassigned, bool aliased, string? diagnostic)
    {
        var built = new HandBuiltModel();
        var box = HandBuiltModel.Class("Box<>");
        var contract = new AbstractType("IBox<>", "Probe", new Scope(null), null, null);
        var parameter = new TypeParameter("A", 0, contract.Scope, contract);
        contract.TypeParametersList.Add(parameter);
        var view = new ConstructedType(box, [UnknownType.Instance]);
        var use = new Method("Use", built.Type("Void"), [new Parameter("x", new ConstructedType(box, [parameter]))], default) { DeclaringType = contract };
        var receiver = HandBuiltRefinements.Local(new ConstructedType(contract, [UnknownType.Instance]), "target");
        var local = new LocalVariable("value", view);
        var source = new LocalVariable("source", view);
        var read = new LocalReferenceExpression(HandBuiltModel.Node(), local);
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, use.Name, use.ReturnType);
        var call = new InvocationExpression(HandBuiltModel.Node(10), callee, [read], use.ReturnType, use, [view]);
        var makerType = new TypeParameter("T", 0, new Scope(null), null);
        var make = new Method("Make", new ConstructedType(box, [makerType]), [], default);
        make.TypeParametersList.Add(makerType);
        var exactValue = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), make, [UnknownType.Instance]),
            [], view, make, []);
        var narrowValue = HandBuiltModel.Literal(new ConstructedType(box, [built.Type("Int32")]));
        var statements = new List<Statement> { new LocalDeclarationStatement(source, reassigned || exact ? exactValue : narrowValue) };
        if(reassigned)
        {
            statements.Add(HandBuiltRefinements.Evaluate(new AssignmentExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), source),
                exact ? exactValue : narrowValue, view)));
        }

        if(aliased)
        {
            statements.Add(new LocalDeclarationStatement(new LocalVariable("alias", view) { IsRef = true }, new LocalReferenceExpression(HandBuiltModel.Node(), source)));
        }

        statements.Add(new LocalDeclarationStatement(local, new LocalReferenceExpression(HandBuiltModel.Node(), source)));
        statements.Add(HandBuiltRefinements.Evaluate(call));

        var findings = built.Analyze(new AssignabilityAnalyzer(), root: HandBuiltModel.Block([.. statements]));

        if(diagnostic is null)
        {
            Assert.Empty(findings);
        }
        else
        {
            Assert.Equal(diagnostic, Assert.Single(findings).Number.Value);
        }
    }
}