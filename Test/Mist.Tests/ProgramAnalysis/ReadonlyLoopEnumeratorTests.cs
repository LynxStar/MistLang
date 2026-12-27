using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ReadonlyLoopEnumeratorTests
{
    private readonly HandBuiltModel model = new();
    private readonly ClassType store = HandBuiltModel.Class("Store");
    private readonly ClassType integer;
    private readonly ClassType boolean;

    public ReadonlyLoopEnumeratorTests()
    {
        integer = model.Type("Int32");
        boolean = model.Type("Boolean");
    }

    [Theory]
    [InlineData("a struct returned by value", null)]
    [InlineData("a struct returned by reference", "MoveNext")]
    [InlineData("a class", "MoveNext")]
    [InlineData("a struct whose MoveNext may write elsewhere", "MoveNext")]
    [InlineData("a struct whose Dispose may write elsewhere", "Dispose")]
    [InlineData("a struct whose Current may write elsewhere", "Current")]
    [InlineData("a struct from a GetEnumerator that writes the collection", "GetEnumerator")]
    public void ALoopOverAFieldIsReadonlyExactlyWhenItsCallsWriteOnlyTheEnumeratorItMade(string enumerator, string? refused)
    {
        var field = new Field("held", store, default, default) { DeclaringType = store };
        store.FieldsList.Add(field);
        var body = HandBuiltModel.Block(Loop(new FieldReferenceExpression(HandBuiltModel.Node(37), field), enumerator));

        Assert.Equal(refused is null, new ReadonlyInference(new FlowGraphs()).IsReadonly(Peek(body, default)));
        Assert.Equal(
            refused is null ? [] : [$"Cannot call '{refused}' from readonly method 'Peek': it is not readonly. A non-readonly call requires a local member on an owned receiver."],
            Judge(new ReadonlyAnalyzer(), body, new MemberModifiers { IsReadonly = true }).Select(finding => finding.Message));
    }

    [Theory]
    [InlineData("parameter")]
    [InlineData("field")]
    public void AnEnumeratorTheMethodDidNotMakeIsStillRefused(string held)
    {
        var walk = Cursor("a struct returned by value");
        var field = new Field("walk", walk, default, default) { DeclaringType = store };
        store.FieldsList.Add(field);
        Expression receiver = held == "field"
            ? new FieldReferenceExpression(HandBuiltModel.Node(), field)
            : new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("walk", walk) { Parameter = new Parameter("walk", walk) });
        var body = HandBuiltModel.Block(Run(Advance(walk, receiver)));

        Assert.False(new ReadonlyInference(new FlowGraphs()).IsReadonly(Peek(body, default)));
        Assert.Equal("MIST0257", Assert.Single(Judge(new ReadonlyAnalyzer(), body, new MemberModifiers { IsReadonly = true })).Number.Value);
    }

    [Theory]
    [InlineData("pure")]
    [InlineData("local")]
    [InlineData("local readonly")]
    public void NoLocalOrPureScopeReadsThatAMemberWritesOnlyItsInstance(string scope)
    {
        var modifiers = new MemberModifiers { IsPure = scope == "pure", IsLocal = scope != "pure", IsReadonly = scope != "local" };
        var made = new LocalVariable("made", store);
        var body = HandBuiltModel.Block(
            new LocalDeclarationStatement(made, new NewExpression(HandBuiltModel.Node(), store, [], null, [], [])),
            Loop(new LocalReferenceExpression(HandBuiltModel.Node(), made), "a struct returned by value", pureGetEnumerator: true));

        Assert.Contains(Judge(new PurityAnalyzer(), body, modifiers), finding => finding.Message.Contains("'MoveNext'", StringComparison.Ordinal));
    }

    private IReadOnlyList<Diagnostic> Judge(IProgramAnalyzer analyzer, Block body, MemberModifiers modifiers)
    {
        return model.Analyze(analyzer, body, [store], store, Peek(body, modifiers));
    }

    private Method Peek(Block body, MemberModifiers modifiers)
    {
        return new Method("Peek", integer, [], modifiers) { Body = body, DeclaringType = store };
    }

    private ForEachStatement Loop(Expression collection, string enumerator, bool pureGetEnumerator = false)
    {
        var cursor = Cursor(enumerator);
        var getEnumerator = new Method("GetEnumerator", cursor, [], new MemberModifiers
        {
            IsReadonly = enumerator != "a struct from a GetEnumerator that writes the collection",
            IsPure = pureGetEnumerator,
            WritesOnlyItsInstance = enumerator == "a struct from a GetEnumerator that writes the collection",
            IsRef = enumerator == "a struct returned by reference",
        })
        {
            DeclaringType = store,
        };

        return new ForEachStatement(new LocalVariable("item", integer), collection, HandBuiltModel.Block())
        {
            GetEnumerator = getEnumerator,
            MoveNext = cursor.MethodsList.Single(method => method.Name == "MoveNext"),
            Current = cursor.PropertiesList.Single(),
        };
    }

    private ConcreteType Cursor(string enumerator)
    {
        ConcreteType cursor = enumerator == "a class" ? HandBuiltModel.Class("Cursor") : HandBuiltModel.Struct("Cursor");
        cursor.BaseAbstractTypes.Add(new AbstractType("IDisposable", "System", new Scope(null), null, null));
        var position = new Field("position", integer, default, default) { DeclaringType = cursor };
        cursor.FieldsList.Add(position);

        foreach(var (name, returns) in new[] { ("MoveNext", boolean), ("Dispose", model.Type("Void")) })
        {
            cursor.MethodsList.Add(new Method(name, returns, [], States(name, enumerator)) { DeclaringType = cursor });
        }

        cursor.PropertiesList.Add(new Property("Current", integer, default)
        {
            Getter = new PropertyAccessor { Body = Moves(position), OwnModifiers = States("Current", enumerator) },
            DeclaringType = cursor,
        });

        return cursor;
    }

    private static MemberModifiers States(string member, string enumerator)
    {
        return new MemberModifiers { WritesOnlyItsInstance = enumerator != $"a struct whose {member} may write elsewhere" };
    }

    private Block Moves(Field position)
    {
        return HandBuiltModel.Block(Run(new AssignmentExpression(
            HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), position), HandBuiltModel.Literal(integer, 1L), integer)));
    }

    private InvocationExpression Advance(ConcreteType walk, Expression receiver)
    {
        var moveNext = walk.MethodsList.Single(method => method.Name == "MoveNext");
        return new InvocationExpression(
            HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), receiver, "MoveNext", boolean), [], boolean, moveNext, []);
    }

    private static ExpressionStatement Run(Expression expression)
    {
        return new ExpressionStatement(expression);
    }
}