using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend;

// Tier 2: BodyEmitter over hand-built calls whose arguments a spread fills. The tuple is written into the first
// element's place, kept in a pattern variable, and read by name after it (variadics Requirement 8.2).
[Trait("Tier", "2")]
public sealed class SpreadSourceEmissionTests
{
    private readonly StructType number = Struct("Number");
    private readonly StructType flag = Struct("Flag");

    public SpreadSourceEmissionTests()
    {
        BodyEmitter.ResetTemporaries();
    }

    [Fact]
    public void AnExpandedSpreadWritesItsOperandOnce()
    {
        var pair = new TupleType([number, flag]);
        var source = new SpreadSourceExpression(Node(), Invoke("Make", pair));
        var call = Invoke(
            "Take",
            number,
            new MemberAccessExpression(Node(), source, "Item1", number),
            new MemberAccessExpression(Node(), new SpreadSourceReadExpression(Node(), source), "Item2", flag));

        Assert.Equal("Take((((Number, Flag))(Make()) is var __e1 ? __e1 : default!).Item1, __e1.Item2)", Text(call));
        Assert.Equal("Take((((Number, Flag))(Make()) is var __e2 ? __e2 : default!).Item1, __e2.Item2)", Text(call));
    }

    [Theory]
    [InlineData(true, "Take(args.Item1, args.Item2)")]
    [InlineData(false, "Take((((Number, Flag))(Make()) is var __e1 ? __e1 : default!).Item1, __e1.Item2)")]
    public void AForwardedPackWritesAnOperandThatRunsCodeOnce(bool local, string expected)
    {
        var pack = new TypeParameter("TArgs", 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed };
        var open = new TupleType([new SpreadType(pack)]);
        Expression operand = local ? new LocalReferenceExpression(Node(), new LocalVariable("args", open)) : Invoke("Make", open);
        var call = Invoke("Take", number, new SpreadExpression(Node(), operand, open));
        var closing = new LiftedType(Class("Type"), new TypePackValue([number, flag]));

        using(TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([pack], [closing])))
        {
            Assert.Equal(expected, Text(call));
        }
    }

    private static string Text(Expression expression)
    {
        var diagnostics = new DiagnosticBag();
        var text = BodyEmitter.Render(expression, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return text;
    }

    private static InvocationExpression Invoke(string name, IMistType returns, params Expression[] arguments)
    {
        var method = new Method(name, returns, [], new MemberModifiers { IsStatic = true });
        return new InvocationExpression(Node(), new MethodReferenceExpression(Node(), method), arguments, returns, method, null);
    }
}