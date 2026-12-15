using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class AbstractSlotReturnTests
{
    [Theory]
    [InlineData(false, false, false, "MIST0647")]
    [InlineData(false, true, false, "MIST0647")]
    [InlineData(true, false, false, null)]
    [InlineData(true, true, false, null)]
    [InlineData(true, true, true, null)]
    public void TheAnswerMustReturnTheNominalConstruction(bool exact, bool throughLocal, bool nestedReturn, string? diagnostic)
    {
        var built = new HandBuiltModel();
        var box = HandBuiltModel.Class("Box<>");
        var contract = new AbstractType("IBox<>", "Probe", new Scope(null), null, null);
        var parameter = new TypeParameter("A", 0, contract.Scope, contract);
        contract.TypeParametersList.Add(parameter);
        contract.MethodsList.Add(new Method("Get", new ConstructedType(box, [parameter]), [], default) { DeclaringType = contract });

        var owner = new ClassType("Answer", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>());
        owner.BaseAbstractTypes.Add(new ConstructedType(contract, [UnknownType.Instance]));
        var view = new ConstructedType(box, [UnknownType.Instance]);
        var narrow = HandBuiltModel.Literal(new ConstructedType(box, [built.Type("Int32")]));
        var makerParameter = new TypeParameter("T", 0, new Scope(null), null);
        var make = new Method("Make", new ConstructedType(box, [makerParameter]), [], default);
        make.TypeParametersList.Add(makerParameter);
        Expression value = exact
            ? new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), make, [UnknownType.Instance]),
                [], view, make, [])
            : narrow;

        var statements = new List<Statement>();
        if(nestedReturn)
        {
            var nested = new Method("Nested", view, [], default)
            {
                Body = HandBuiltModel.Block(new ReturnStatement(narrow, view)),
            };
            statements.Add(new LocalFunctionStatement(nested, []));
        }

        if(throughLocal)
        {
            var local = new LocalVariable("result", view);
            statements.Add(new LocalDeclarationStatement(local, value));
            value = new LocalReferenceExpression(HandBuiltModel.Node(), local);
        }

        statements.Add(new ReturnStatement(value, view));
        var body = HandBuiltModel.Block([.. statements]);
        var answer = new Method("Get", view, [], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = owner,
            Body = body,
        };
        owner.MethodsList.Add(answer);

        var findings = built.Analyze(new ConformanceAnalyzer(), root: body, types: [owner], owner: owner, member: answer);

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