using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class DecodedSliceBindingTests
{
    [Theory]
    [InlineData("""var slice = "a\nb"[0..3]; var last = slice.ToCharArray()[2];""", 3)]
    [InlineData("""var slice = "a\nb"[0..4];""", 4)]
    public void AnInlineRangeRetainsBothBounds(string statements, int end)
    {
        var fixture = new IntrinsicIndexBindingTests.Fixture();
        var block = Bind(fixture, statements);
        var slice = Local(block, "slice");
        var access = Slice(fixture, slice.Initializer);
        AssertLiteral(fixture.String, @"a\nb", access.Receiver);
        AssertRange(fixture, access.Index, end);
        if(end == 3)
        {
            var source = CharacterAt(fixture, Local(block, "last"), 2);
            Assert.Same(slice.Local, Assert.IsType<LocalReferenceExpression>(source).Local);
        }
    }

    [Theory]
    [InlineData("""string text = "a\nb"; Range window = 0..3; var slice = text[window]; var last = slice.ToCharArray()[2];""", 3)]
    [InlineData("""string text = "a\nb"; Range window = 0..4; var slice = text[window];""", 4)]
    public void AStoredRangeRetainsBothBoundsAndIsReadByTheSlice(string statements, int end)
    {
        var fixture = new IntrinsicIndexBindingTests.Fixture();
        var block = Bind(fixture, statements);
        var text = Local(block, "text");
        var window = Local(block, "window");
        var slice = Local(block, "slice");
        var access = Slice(fixture, slice.Initializer);
        AssertLiteral(fixture.String, @"a\nb", text.Initializer);
        Assert.Same(text.Local, Assert.IsType<LocalReferenceExpression>(access.Receiver).Local);
        AssertRange(fixture, window.Initializer, end);
        AssertStoredRange(fixture, window, access);
        if(end == 3)
        {
            var source = CharacterAt(fixture, Local(block, "last"), 2);
            Assert.Same(slice.Local, Assert.IsType<LocalReferenceExpression>(source).Local);
        }
    }

    [Fact]
    public void AJoinedCopyIsTheSliceReceiver()
    {
        var fixture = new IntrinsicIndexBindingTests.Fixture();
        var block = Bind(fixture, """string text = "a\'b"; var copy = text; if(flag) { copy = "a'b"; } Range window = 0..3; var last = copy[window].ToCharArray()[2];""");
        var text = Local(block, "text");
        var copy = Local(block, "copy");
        var window = Local(block, "window");
        var access = Slice(fixture, CharacterAt(fixture, Local(block, "last"), 2));
        AssertLiteral(fixture.String, @"a\'b", text.Initializer);
        Assert.Same(text.Local, Assert.IsType<LocalReferenceExpression>(copy.Initializer).Local);
        AssertJoinedWrite(fixture, block, copy);
        Assert.Same(copy.Local, Assert.IsType<LocalReferenceExpression>(access.Receiver).Local);
        AssertRange(fixture, window.Initializer, 3);
        AssertStoredRange(fixture, window, access);
    }

    [Fact]
    public void AReassignmentTargetsTheOriginalAndTheSliceReadsItsCopy()
    {
        var fixture = new IntrinsicIndexBindingTests.Fixture();
        var block = Bind(fixture, """string text = "a\nb"; var copy = text; text = "x"; var last = copy[0..3].ToCharArray()[2];""");
        var text = Local(block, "text");
        var copy = Local(block, "copy");
        var access = Slice(fixture, CharacterAt(fixture, Local(block, "last"), 2));
        AssertLiteral(fixture.String, @"a\nb", text.Initializer);
        Assert.Same(text.Local, Assert.IsType<LocalReferenceExpression>(copy.Initializer).Local);
        var write = Assert.IsType<AssignmentExpression>(Assert.Single(block.Statements.OfType<ExpressionStatement>()).Expression);
        Assert.Same(text.Local, Assert.IsType<LocalReferenceExpression>(write.Target).Local);
        AssertLiteral(fixture.String, "x", write.Value);
        Assert.Same(copy.Local, Assert.IsType<LocalReferenceExpression>(access.Receiver).Local);
        AssertRange(fixture, access.Index, 3);
    }

    [Fact]
    public void ACharacterArrayFromALiteralRecordsTheWrittenBody()
    {
        var fixture = new IntrinsicIndexBindingTests.Fixture();
        var block = Bind(fixture, """var last = "a\nb".ToCharArray()[3];""");
        AssertLiteral(fixture.String, @"a\nb", CharacterAt(fixture, Local(block, "last"), 3));
    }

    [Fact]
    public void ACharacterArrayAfterAJoinReadsTheAssignedStorage()
    {
        var fixture = new IntrinsicIndexBindingTests.Fixture();
        var block = Bind(fixture, """string text = "a\'b"; if(flag) { text = "a'b"; } var last = text.ToCharArray()[3];""");
        var text = Local(block, "text");
        AssertLiteral(fixture.String, @"a\'b", text.Initializer);
        AssertJoinedWrite(fixture, block, text);
        Assert.Same(text.Local, Assert.IsType<LocalReferenceExpression>(CharacterAt(fixture, Local(block, "last"), 3)).Local);
    }

    private static Block Bind(IntrinsicIndexBindingTests.Fixture fixture, string statements)
    {
        var fragments = fixture.Fragments;
        var syntax = ParsedSyntax.Block("{ bool flag = true; " + statements + " }");
        var block = BodyBinder.BindStatementList(syntax, syntax.Statements, fragments.Scope, fragments.Binding, fragments.Builder);
        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
        var flag = Assert.IsType<LocalDeclarationStatement>(block.Statements[0]);
        Assert.Same(fragments.Built.Type("Boolean"), flag.Local.Type);
        AssertLiteral(flag.Local.Type, true, flag.Initializer);
        return block;
    }

    private static LocalDeclarationStatement Local(Block block, string name)
    {
        return Assert.Single(block.Statements.OfType<LocalDeclarationStatement>(), statement => statement.Local.Name == name);
    }

    private static IndexExpression Slice(IntrinsicIndexBindingTests.Fixture fixture, Expression? expression)
    {
        var slice = Assert.IsType<IndexExpression>(expression);
        Assert.Null(slice.Indexer);
        Assert.Null(slice.ParameterType);
        Assert.Same(fixture.String, slice.Type);
        return slice;
    }

    private static void AssertRange(IntrinsicIndexBindingTests.Fixture fixture, Expression? expression, int end)
    {
        var range = Assert.IsType<RangeExpression>(expression);
        Assert.Same(fixture.Fragments.Built.Type("Range"), range.Type);
        AssertLiteral(fixture.Integer, 0, range.Start);
        AssertLiteral(fixture.Integer, end, range.End);
    }

    private static void AssertStoredRange(IntrinsicIndexBindingTests.Fixture fixture, LocalDeclarationStatement window, IndexExpression access)
    {
        var reference = Assert.IsType<LocalReferenceExpression>(access.Index);
        Assert.Same(window.Local, reference.Local);
        Assert.Same(fixture.Fragments.Built.Type("Range"), reference.Type);
    }

    private static Expression CharacterAt(IntrinsicIndexBindingTests.Fixture fixture, LocalDeclarationStatement local, int offset)
    {
        var access = Assert.IsType<IndexExpression>(local.Initializer);
        Assert.Same(fixture.Character, access.Type);
        Assert.Null(access.Indexer);
        IntrinsicIndexBounds.AssertClosedParameter(access, "ArrayBounds", fixture.Integer);
        AssertLiteral(fixture.Integer, offset, access.Index);
        var call = Assert.IsType<InvocationExpression>(access.Receiver);
        var member = Assert.IsType<MemberAccessExpression>(call.Receiver);
        var length = Assert.IsType<SequenceOperation.Length>(call.Sequence);
        Assert.Same(fixture.ToCharArray, call.Method);
        var array = Assert.IsType<ConstructedType>(call.Type);
        Assert.Same(fixture.Fragments.Built.Type("Array<,>"), array.Definition);
        Assert.Collection(array.TypeArguments, element => Assert.Same(fixture.Character, element),
            lengthType => Assert.Same(fixture.Integer, Assert.IsType<UnknownValueType>(lengthType).Domain));
        Assert.Same(member.Receiver, length.Source);
        Assert.Same(fixture.String, length.Source.Type);
        return length.Source;
    }

    private static void AssertJoinedWrite(IntrinsicIndexBindingTests.Fixture fixture, Block block, LocalDeclarationStatement local)
    {
        var branch = Assert.Single(block.Statements.OfType<IfStatement>());
        Assert.Same(Local(block, "flag").Local, Assert.IsType<LocalReferenceExpression>(branch.Condition).Local);
        var statement = Assert.IsType<ExpressionStatement>(Assert.Single(branch.ThenBranch.Statements));
        var write = Assert.IsType<AssignmentExpression>(statement.Expression);
        Assert.Same(local.Local, Assert.IsType<LocalReferenceExpression>(write.Target).Local);
        AssertLiteral(fixture.String, "a'b", write.Value);
    }

    private static void AssertLiteral<T>(IMistType type, T value, Expression? expression)
    {
        var literal = Assert.IsType<LiteralExpression>(expression);
        Assert.Same(type, literal.Type);
        Assert.Equal(value, Assert.IsType<T>(literal.Value));
    }
}