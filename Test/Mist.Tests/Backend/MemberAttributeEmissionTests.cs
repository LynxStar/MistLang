using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class MemberAttributeEmissionTests
{
    private const string Mark = "[Probe.MarkAttribute]";

    private static readonly MistAssembly Source = new("Probe", MistAssemblyKind.Self);
    private static readonly MemberModifiers PublicStatic = new() { Accessibility = Accessibility.Public, IsStatic = true };

    private readonly HandBuiltModel built = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAbstractMemberIsPrecededByItsAttributes(bool hasDefault)
    {
        var integer = built.Type("Int32");
        var contract = new AbstractType("IThing", "Probe", new Scope(null), null, null) { Assembly = Source };
        var get = Marked(new Method("Get", integer, [], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = contract,
            Body = hasDefault ? Returning(integer) : null,
        });

        var lines = Lines(writer => TypeEmitter.EmitInterfaceMethod(get, writer, new DiagnosticBag()));

        Assert.Equal([Mark, hasDefault ? "int Get()" : "int Get();"], lines.Take(2));
        Assert.Single(lines, Mark);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOperatorIsPrecededByItsAttributes(bool borrows)
    {
        ConcreteType host = borrows ? HandBuiltModel.OwnedStruct("Host") : Class("Host");
        var left = new Parameter("a", host, borrows ? new ParameterModifier(false, false, OwnershipKind.Borrowed) : default);
        var plus = Marked(new Operator(OperatorKind.Plus, built.Type("Int32"), [left, new Parameter("b", host)], PublicStatic)
        {
            DeclaringType = host,
            Body = Returning(built.Type("Int32")),
        });

        var lines = Lines(writer => OperatorEmitter.Emit(plus, writer, new DiagnosticBag()));

        Assert.Equal(borrows, CarriedOperator.BorrowsAtLocation(plus));
        Assert.Equal(Mark, lines[0]);
        Assert.StartsWith(borrows ? "public static int op_Addition(" : "public static int operator +(", lines[1], StringComparison.Ordinal);
        Assert.Single(lines, Mark);
    }

    [Fact]
    public void AnOperatorCarriedByANamedMethodIsPrecededByItsAttributes()
    {
        var host = Class("Host");
        var plus = Marked(new Operator(OperatorKind.Plus, built.Type("Int32"), [new Parameter("a", host), new Parameter("b", host)], PublicStatic)
        {
            DeclaringType = host,
            Body = Returning(built.Type("Int32")),
        });

        var lines = Lines(writer => CarriedOperator.Emit(plus, writer, new DiagnosticBag()));

        Assert.Equal(Mark, lines[0]);
        Assert.StartsWith("public static int op_Addition(", lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public void ACastOperatorIsPrecededByItsAttributes()
    {
        var host = Class("Host");
        var toInteger = Marked(new CastOperator(built.Type("Int32"), new Parameter("value", host), isImplicit: false, PublicStatic)
        {
            DeclaringType = host,
            Body = Returning(built.Type("Int32")),
        });

        var lines = Lines(writer => CastOperatorEmitter.Emit(toInteger, writer, new DiagnosticBag()));

        Assert.Equal(Mark, lines[0]);
        Assert.StartsWith("public static explicit operator int(", lines[1], StringComparison.Ordinal);
    }

    private static T Marked<T>(T method) where T : Method
    {
        method.DeclaredAttributesList.Add(new DeclaredAttribute(HandBuiltModel.Node(), Class("MarkAttribute"), [], []));
        return method;
    }

    private static ClassType Class(string name)
    {
        var type = HandBuiltModel.Class(name);
        type.Assembly = Source;
        return type;
    }

    private static Block Returning(IMistType integer)
    {
        return HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(integer, 1), integer));
    }

    private static List<string> Lines(Action<CSharpWriter> emit)
    {
        var writer = new CSharpWriter();
        emit(writer);
        return [.. writer.ToString().Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0)];
    }
}