using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class TupleNewtypeInitializerEmissionTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void APartialInitializerStartsFromTheElementsDefaults(bool nested, bool statement)
    {
        var shapes = new GenericDefaultShapes();
        var outer = nested ? shapes.Type("Outer<>") : null;
        IMistType first = outer is null ? shapes.Integer : GenericDefaultShapes.Parameter(outer, defaultConstrained: true);
        var row = new TupleNewtype("Row<>", "Probe", null, outer);
        var pack = new TypeParameter("Ts", 0, row.Scope, row) { PackKind = TypePackKind.Unbracketed };
        row.TypeParametersList.Add(pack);
        row.Shape = new TupleType([first, new SpreadType(pack)]);
        row.CloneSourceType = row.Shape;
        var closed = GenericDefaultShapes.Construct(row, new LiftedType(shapes.Integer, new TypePackValue([shapes.String, shapes.Inner()])));
        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), "tuple\u03bbItem2",
            HandBuiltModel.Literal(shapes.String, "written"), shapes.String);
        var creation = new NewExpression(HandBuiltModel.Node(), closed, [], null, [entry], []);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        if(statement)
        {
            BodyEmitter.EmitStatement(new ReturnStatement(creation, closed), writer, diagnostics);
        }
        else
        {
            BodyEmitter.EmitExpression(creation, writer, diagnostics);
        }

        var emitted = writer.ToString();
        var firstDefault = nested ? "__default_T()" : "default(int)";
        Assert.Contains($")({firstDefault}, \"\", Inner.__CreateDefault()))", emitted, StringComparison.Ordinal);
        Assert.Contains("tuple\u03bbItem2 = ", emitted, StringComparison.Ordinal);
        Assert.Contains("\"written\"", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("new Probe.", emitted, StringComparison.Ordinal);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AnAssignedDefaultlessElementDoesNotEraseAnOmittedElementsDefault(bool spread, bool statement)
    {
        var shapes = new GenericDefaultShapes();
        var mode = new EnumType("Mode", "Probe", null, null, null);
        mode.MembersList.Add(new EnumMember("Active", true, HandBuiltModel.Literal(shapes.String, "active")));
        var connection = shapes.Connection();
        var row = new TupleNewtype("Row", "Probe", null, null);
        IMistType type = row;
        if(spread)
        {
            var pack = GenericDefaultShapes.Parameter(row);
            pack.PackKind = TypePackKind.Unbracketed;
            row.Shape = new TupleType([new SpreadType(pack)]);
            type = GenericDefaultShapes.Construct(row, new LiftedType(shapes.Integer, new TypePackValue([connection, mode])));
        }
        else
        {
            row.Shape = new NamedTupleType(new TupleType([connection, mode]), ["Head", "Tail"]);
        }

        row.CloneSourceType = row.Shape;
        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), spread ? "tuple\u03bbItem1" : "tuple\u03bbNamed_Head",
            new NewExpression(HandBuiltModel.Node(), connection, [HandBuiltModel.Literal(shapes.Integer, 4L)], connection.ConstructorsList[0], [], [shapes.Integer]), connection);
        var creation = new NewExpression(HandBuiltModel.Node(), type, [], null, [entry], []);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        if(statement)
        {
            BodyEmitter.EmitStatement(new ReturnStatement(creation, type), writer, diagnostics);
        }
        else
        {
            BodyEmitter.EmitExpression(creation, writer, diagnostics);
        }

        var emitted = writer.ToString();
        Assert.Contains("default(Connection), Mode.__CreateDefault()", emitted, StringComparison.Ordinal);
        Assert.Contains($"{entry.MemberName} = ", emitted, StringComparison.Ordinal);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

}