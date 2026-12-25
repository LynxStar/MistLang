using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class StoredProjectionOwnershipTests
{
    private readonly ResultModel shapes = new(projected: true);

    [Theory]
    [InlineData("unconverted", null)]
    [InlineData("converted", null)]
    [InlineData("payload read, then converted", null)]
    [InlineData("payload used after projecting", "MIST0227")]
    [InlineData("payload projected twice", "MIST0227")]
    [InlineData("converted twice", "MIST0227")]
    [InlineData("payload read after converting", "MIST0227")]
    [InlineData("written payload moved", "MIST0584")]
    public void AnOwningProjectionTakesItsPayloadAndIsConsumedOnce(string shape, string? expected)
    {
        var modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        var token = Class("Token");
        token.Modifiers = modifiers;
        shapes.Definition.Modifiers = modifiers;
        var id = OwnedSlotFragments.Hold(token, "Id", shapes.Integer);
        var projection = shapes.Projection(token, success: true, SubstructuralDiscipline.Linear);
        var definition = (ClassType)projection.Definition;
        var result = shapes.Result(token, shapes.Text);
        var held = new LocalVariable("token", token);
        var stored = new LocalVariable("p", projection);
        var payload = new FieldResult(definition.FieldsList[0], projection, []);

        var body = new List<Statement> { new LocalDeclarationStatement(held, LifetimeFragments.Fresh(token)), project(stored) };
        body.AddRange(shape switch
        {
            "unconverted" => [],
            "converted" => [convert("r", Ref(stored))],
            "payload read, then converted" => [read(written()), convert("r", Ref(stored))],
            "payload used after projecting" => [read(Ref(held))],
            "payload projected twice" => [project(new LocalVariable("q", projection))],
            "converted twice" => [convert("r", Ref(stored)), convert("s", Ref(stored))],
            "payload read after converting" => [convert("r", Ref(stored)), read(written())],
            "written payload moved" => new Statement[] { convert("r", written()) },
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        });

        var found = shapes.Built.Analyze(new OwnershipCheckAnalyzer(), Block([.. body]), [token]);

        Assert.Equal(expected is null ? [] : [expected], found.Select(diagnostic => diagnostic.Number.Value));

        LocalDeclarationStatement project(LocalVariable into)
        {
            return new LocalDeclarationStatement(into, new NewExpression(Node(), projection, [Ref(held)], definition.ConstructorsList[0], [], [token]));
        }

        LocalDeclarationStatement convert(string name, Expression value)
        {
            return new LocalDeclarationStatement(new LocalVariable(name, result), ImplicitConversions.At(value, result, shapes.Built.Interner));
        }

        MemberAccessExpression written()
        {
            return new MemberAccessExpression(Node(), Ref(stored), "Payload", token, member: payload);
        }

        ExpressionStatement read(Expression value)
        {
            return new ExpressionStatement(new MemberAccessExpression(Node(), value, id.Name, id.Type, member: new FieldResult(id, token, [])));
        }
    }

    private static LocalReferenceExpression Ref(LocalVariable local)
    {
        return new LocalReferenceExpression(Node(), local);
    }
}