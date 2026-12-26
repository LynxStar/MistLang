using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltRefinements;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class StructFieldFactTests
{
    [Theory]
    [InlineData("local", true)]
    [InlineData("field", false)]
    [InlineData("replacement", false)]
    [InlineData("method", false)]
    [InlineData("ref field", false)]
    [InlineData("ref receiver", false)]
    [InlineData("loop", false)]
    [InlineData("class", false)]
    public void AGuardProvesOnlyTheCurrentFieldOfAValueLocal(string scenario, bool allowed)
    {
        var h = new HandBuiltRefinements();
        ConcreteType type = scenario == "class" ? HandBuiltModel.Class("Point") : HandBuiltModel.Struct("Point");
        var field = new Field("X", h.Between(h.Int, 0L, 7L), default, default) { DeclaringType = type };
        type.FieldsList.Add(field);
        var p = Local(type, "p");
        MemberAccessExpression x()
        {
            return new(HandBuiltModel.Node(), Read(p.Local), field.Name, field.Type, member: new FieldResult(field, type, []));
        }

        var inside = new List<Statement>();
        switch(scenario)
        {
            case "field":
                inside.Add(Evaluate(Assign(x(), h.Literal(7L))));
                break;
            case "replacement":
                inside.Add(Evaluate(Assign(Read(p.Local), Local(type, "other"))));
                break;
            case "method":
                var method = new Method("Reset", h.Int, [], default) { DeclaringType = type };
                var callee = new MemberAccessExpression(HandBuiltModel.Node(), Read(p.Local), method.Name, h.Int);
                inside.Add(Evaluate(new InvocationExpression(HandBuiltModel.Node(), callee, [], h.Int, method, [])));
                break;
            case "ref field":
            case "ref receiver":
                Expression target = scenario == "ref field" ? x() : Read(p.Local);
                var parameter = new Parameter("target", target.Type, new ParameterModifier(false, true, default, ByRefDirection.Ref));
                var reset = new Method("Reset", h.Int, [parameter], default);
                inside.Add(Evaluate(new InvocationExpression(HandBuiltModel.Node(), h.Literal(0L), [target], h.Int, reset, [target.Type])));
                break;
        }

        var increment = Evaluate(new CompoundAssignmentExpression(HandBuiltModel.Node(), x(), BinaryOperatorKind.Add, h.Literal(1L), field.Type, null, IncrementForm.Postfix)
        { ResultType = h.Int });
        inside.Add(scenario == "loop" ? new WhileStatement(Local(h.Bool), HandBuiltModel.Block(increment)) : increment);
        var body = HandBuiltModel.Block(Give(p, Local(type, "input")), If(h.Binary(x(), BinaryOperatorKind.LessThan, h.Literal(5L)), [.. inside]));
        var findings = h.Built.Analyze(new RefinementAnalyzer(), body);

        if(allowed)
        {
            Assert.Empty(findings);
        }
        else
        {
            Assert.Equal(scenario == "field" ? "MIST0271" : "MIST0272", Assert.Single(findings).Number.Value);
        }
    }
}