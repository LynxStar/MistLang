using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltRefinements;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ConstructorStoragePurityTests
{
    [Theory]
    [InlineData("set", true)]
    [InlineData("get", true)]
    [InlineData("init", true)]
    [InlineData("explicit this", true)]
    [InlineData("inherited", true)]
    [InlineData("static", false)]
    [InlineData("external read", false)]
    [InlineData("external write", false)]
    public void ADefaultMayConstructAnInstanceByWritingItsStorage(string scenario, bool allowed)
    {
        var h = new HandBuiltRefinements();
        var parent = HandBuiltModel.Class("Parent");
        var built = HandBuiltModel.Class("Built");
        var shared = new Field("Shared", h.Int, default, new MemberModifiers { IsStatic = true }) { DeclaringType = built };
        built.FieldsList.Add(shared);
        Expression target;
        if(scenario == "inherited")
        {
            built.BaseType = parent;
            var field = new Field("N", h.Int, default, default) { DeclaringType = parent };
            parent.FieldsList.Add(field);
            target = new FieldReferenceExpression(HandBuiltModel.Node(), field);
        }
        else
        {
            var property = new Property("N", h.Int, new MemberModifiers { IsStatic = scenario == "static" })
            {
                DeclaringType = built,
                Getter = new PropertyAccessor { IsAuto = true },
                Setter = scenario == "get" ? null : new PropertyAccessor { IsAuto = true, IsInit = scenario == "init" },
            };
            built.PropertiesList.Add(property);
            target = scenario == "explicit this"
                ? new MemberAccessExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), built), property.Name, h.Int,
                    member: new PropertyResult(property, built, []))
                : new PropertyReferenceExpression(HandBuiltModel.Node(), property);
        }

        var external = new FieldReferenceExpression(HandBuiltModel.Node(), shared);
        var body = HandBuiltModel.Block(Evaluate(Assign(target, scenario == "external read" ? external : h.Literal(4L))));
        if(scenario == "external write")
        {
            body.Statements = [.. body.Statements, Evaluate(Assign(external, h.Literal(1L)))];
        }

        var constructor = new Constructor(built.Name, built, [], default) { DeclaringType = built, Body = body };
        built.ConstructorsList.Add(constructor);
        var host = HandBuiltModel.Class("Host");
        host.FieldsList.Add(new Field("X", built, default, default)
        {
            DeclaringType = host,
            Initializer = new NewExpression(HandBuiltModel.Node(), built, [], constructor, [], []),
        });

        var findings = h.Built.Analyze(new PurityAnalyzer(), types: [host, built, parent]);
        if(allowed)
        {
            Assert.Empty(findings);
        }
        else
        {
            Assert.Equal("MIST0143", Assert.Single(findings).Number.Value);
        }
    }
}