using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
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

    [Fact]
    public void AnElementLentToBorrowedSlotsIsPassedByReferenceThroughTheKeptArrayAndIndex()
    {
        var part = OwnedStruct("Part");
        var pair = new TupleType([part, part]);
        var definition = new HandBuiltModel().Type(WellKnownTypes.Array.Name);
        var items = new ConstructedType(definition, [pair, new LiftedType(number, 1L)]);
        var array = new SpreadSourceExpression(Node(), Invoke("Make", items));
        var index = new SpreadSourceExpression(Node(), Invoke("Next", number));
        var modifier = new ParameterModifier(false, false, OwnershipKind.Borrowed);
        var take = new Method("Take", number, [new Parameter("a", part, modifier), new Parameter("b", part, modifier)], new MemberModifiers { IsStatic = true });
        var fields = pair.PositionalFields;
        var first = new IndexExpression(Node(), array, index, pair);
        var later = new IndexExpression(Node(), new SpreadSourceReadExpression(Node(), array), new SpreadSourceReadExpression(Node(), index), pair) { IsRepeated = true };
        var call = new InvocationExpression(
            Node(), new MethodReferenceExpression(Node(), take),
            [new MemberAccessExpression(Node(), first, "Item1", part, member: new FieldResult(fields[0], pair, [])),
                new MemberAccessExpression(Node(), later, "Item2", part, member: new FieldResult(fields[1], pair, []))],
            number, take, [part, part]);

        var text = Text(call);

        Assert.StartsWith("Take(ref (", text, StringComparison.Ordinal);
        Assert.EndsWith(".Item1, ref __e1[__e2].Item2)", text, StringComparison.Ordinal);
        Assert.Equal(1, text.Split("Make()").Length - 1);
        Assert.Equal(1, text.Split("Next()").Length - 1);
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

    [Fact]
    public void AnEmptySpreadRunsAheadOfTheStatementAfterTheArgumentsBeforeIt()
    {
        var call = new InvocationExpression(Node(), Invoke("Take", number).Receiver, [Invoke("First", number), Invoke("Second", number)], number, null, null)
        {
            EmptySpreads = [new EmptySpread(1, new SpreadExpression(Node(), Invoke("None", new TupleType([])), new TupleType([])))],
        };

        Assert.Equal("Number __e1 = First();\nSystem.ValueTuple __e2 = None();\nreturn Take(__e1, Second());\n", Statement(call));
    }

    [Theory]
    [InlineData(0, "(((System.ValueTuple)(None())) is var __e1 ? Take(n, First()) : default!)")]
    [InlineData(1, "(((System.ValueTuple)(None())) is var __e1 ? Take(n, First()) : default!)")]
    [InlineData(2, "(((Number)(First())) is var __e1 && ((System.ValueTuple)(None())) is var __e2 ? Take(n, __e1) : default!)")]
    public void AnEmptySpreadWrittenWhereNoStatementCanRunAheadIsEvaluatedInline(int before, string expected)
    {
        var call = new InvocationExpression(
            Node(), Invoke("Take", number).Receiver,
            [new LocalReferenceExpression(Node(), new LocalVariable("n", number)), Invoke("First", number)], number, null, null)
        {
            EmptySpreads = [new EmptySpread(before, new SpreadExpression(Node(), Invoke("None", new TupleType([])), new TupleType([])))],
        };

        Assert.Equal(expected, Text(call));
    }

    [Theory]
    [InlineData(0, "Number __e1 = First();\nSystem.ValueTuple __e2 = Make();\nreturn Take(__e1, Second());\n")]
    [InlineData(1, "return Take(First(), Make().Item1, Second());\n")]
    public void AForwardedPackBetweenArgumentsRunsAheadOnlyWhereItClosesEmpty(int width, string expected)
    {
        var pack = new TypeParameter("TArgs", 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed };
        var open = new TupleType([new SpreadType(pack)]);
        var call = Invoke("Take", number, Invoke("First", number), new SpreadExpression(Node(), Invoke("Make", open), open), Invoke("Second", number));
        var closing = new LiftedType(Class("Type"), new TypePackValue([.. Enumerable.Repeat<IMistType>(flag, width)]));

        using(TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([pack], [closing])))
        {
            Assert.Equal(expected, Statement(call));
        }
    }

    [Fact]
    public void AForwardedPackStoredAheadOfALaterEmptySpreadIsNotEvaluatedAgain()
    {
        var pack = new TypeParameter("TArgs", 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed };
        var open = new TupleType([new SpreadType(pack)]);
        var call = new InvocationExpression(
            Node(), Invoke("Take", number).Receiver, [new SpreadExpression(Node(), Invoke("Make", open), open)], number, null, null)
        {
            EmptySpreads = [new EmptySpread(1, new SpreadExpression(Node(), Invoke("None", new TupleType([])), new TupleType([])))],
        };
        var closing = new LiftedType(Class("Type"), new TypePackValue([flag]));

        using(TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([pack], [closing])))
        {
            Assert.Equal("System.ValueTuple<Flag> __e1 = Make();\nSystem.ValueTuple __e2 = None();\nreturn Take(__e1.Item1);\n", Statement(call));
        }
    }

    private static string Statement(Expression value)
    {
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        BodyEmitter.EmitSequenced(value, "return ", writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString().ReplaceLineEndings("\n");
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