using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class InstanceArrayPurityTests
{
    private readonly HandBuiltModel model = new();
    private readonly ClassType buffer = HandBuiltModel.Class("Buffer");

    [Theory]
    [InlineData("fresh", true)]
    [InlineData("fresh replacement", true)]
    [InlineData("reader alias", true)]
    [InlineData("read via helper", true)]
    [InlineData("shared parameter", false)]
    [InlineData("returned alias", false)]
    [InlineData("alias via local", false)]
    [InlineData("mutable alias", false)]
    [InlineData("returned from helper", false)]
    [InlineData("element by ref", false)]
    [InlineData("used assignment", false)]
    [InlineData("public field", false)]
    public void LocalReadsAndWritesRequireInstanceControlledStorage(string use, bool admitted)
    {
        var integer = model.Type("Int32");
        integer.Modifiers = new MemberModifiers { IsIntrinsic = true, IsReadonly = true };
        var array = new ConstructedType(model.Type("Array<,>"), [integer, new LiftedType(integer, 1L)]);
        var initial = new ArrayLiteralExpression(HandBuiltModel.Node(), integer, [HandBuiltModel.Literal(integer, 0)], array);
        var data = new Field("data", array, OwnershipKind.Unrestricted,
            new MemberModifiers { Accessibility = use == "public field" ? Accessibility.Public : Accessibility.Private })
        {
            DeclaringType = buffer,
            Initializer = initial,
        };
        buffer.FieldsList.Add(data);

        FieldReferenceExpression storage()
        {
            return new FieldReferenceExpression(HandBuiltModel.Node(), data);
        }

        IndexExpression element()
        {
            return new IndexExpression(HandBuiltModel.Node(10), storage(), HandBuiltModel.Literal(integer, 0), integer);
        }

        AssignmentExpression assign(Expression target, Expression value)
        {
            return new AssignmentExpression(HandBuiltModel.Node(), target, value, target.Type);
        }

        var get = new Method("Read", integer, [], new MemberModifiers { IsLocal = true, IsReadonly = true })
        {
            DeclaringType = buffer,
            Body = HandBuiltModel.Block(new ReturnStatement(element(), integer)),
        };
        var set = new Method("Write", model.Type("Void"), [], new MemberModifiers { IsLocal = true })
        {
            DeclaringType = buffer,
            Body = HandBuiltModel.Block(new ExpressionStatement(assign(element(), HandBuiltModel.Literal(integer, 3)))),
        };
        buffer.MethodsList.AddRange([get, set]);

        var input = new Parameter("source", array);
        var alias = new LocalVariable("alias", array);
        var aliasRead = new LocalReferenceExpression(HandBuiltModel.Node(), alias);
        var aliasElement = new IndexExpression(HandBuiltModel.Node(), aliasRead, HandBuiltModel.Literal(integer, 0), integer);
        var helper = Observe(use == "returned from helper", array, integer);
        var other = use switch
        {
            "fresh replacement" => HandBuiltModel.Block(new ExpressionStatement(assign(storage(), initial))),
            "shared parameter" => HandBuiltModel.Block(new ExpressionStatement(assign(storage(), new LocalReferenceExpression(HandBuiltModel.Node(),
                new LocalVariable("source", array) { Parameter = input })))),
            "returned alias" => HandBuiltModel.Block(new ReturnStatement(storage(), array)),
            "alias via local" => HandBuiltModel.Block(new LocalDeclarationStatement(alias, storage()),
                new ReturnStatement(aliasRead, array)),
            "reader alias" => HandBuiltModel.Block(new LocalDeclarationStatement(alias, storage()), new ReturnStatement(aliasElement, integer)),
            "mutable alias" => HandBuiltModel.Block(new LocalDeclarationStatement(alias, storage()),
                new ExpressionStatement(assign(aliasElement, HandBuiltModel.Literal(integer, 2)))),
            "read via helper" or "returned from helper" => HandBuiltModel.Block(new ReturnStatement(
                new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), helper),
                    [storage()], helper.ReturnType, helper, [array]), helper.ReturnType)),
            "element by ref" => HandBuiltModel.Block(new ReturnStatement(element(), integer, isRef: true)),
            "used assignment" => HandBuiltModel.Block(new ReturnStatement(assign(storage(), initial), array)),
            _ => null,
        };
        if(other is not null)
        {
            var result = other.Statements.LastOrDefault() is ReturnStatement { Value: { } returned } ? returned.Type : model.Type("Void");
            buffer.MethodsList.Add(new Method("Other", result,
                use == "shared parameter" ? [input] : [],
                new MemberModifiers { IsRef = use == "element by ref" })
            { DeclaringType = buffer, Body = other });
        }

        var assembly = model.Model.AddSelfAssembly("Probe", isLibrary: true);
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.Add(buffer);
        assembly.CompilationUnits.Add(unit);

        var graphs = new FlowGraphs(model.Model);
        var findings = model.Analyze(new PurityAnalyzer(), SourceBodies.Of(model.Model).ToList(), [buffer], graphs: graphs);
        string[] expected = admitted ? [] : ["MIST0137", "MIST0138"];
        Assert.Equal(expected, findings.Select(finding => finding.Number.Value).Order(StringComparer.Ordinal));
    }

    private Method Observe(bool exposes, ConstructedType array, ClassType integer)
    {
        var parameter = new Parameter("source", array);
        var source = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("source", array) { Parameter = parameter });
        Expression result = exposes ? source : new IndexExpression(HandBuiltModel.Node(), source, HandBuiltModel.Literal(integer, 0), integer);
        var helper = new Method("Observe", result.Type, [parameter], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = buffer,
            Body = HandBuiltModel.Block(new ReturnStatement(result, result.Type)),
        };
        buffer.MethodsList.Add(helper);
        return helper;
    }
}