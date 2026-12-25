using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ReadonlyCountedLoopRefusalTests
{
    private readonly HandBuiltModel model = new();
    private readonly ClassType strip = HandBuiltModel.Class("Strip");
    private readonly ClassType cursor = HandBuiltModel.Class("Cursor");
    private readonly ClassType integer;
    private readonly ClassType boolean;

    public ReadonlyCountedLoopRefusalTests()
    {
        integer = model.Type("Int32");
        boolean = model.Type("Boolean");
        strip.FieldsList.Add(new Field("version", integer, default, default) { DeclaringType = strip });
        cursor.FieldsList.Add(new Field("position", integer, default, default) { DeclaringType = cursor });
        cursor.BaseAbstractTypes.Add(new AbstractType("IDisposable", "System", new Scope(null), null, null));
    }

    [Theory]
    [InlineData("slice", "Count")]
    [InlineData("slice", "Slice")]
    [InlineData("list", "Count")]
    [InlineData("list", "this[]")]
    [InlineData("list slice indexer", "this[]")]
    [InlineData("list slice method", "Slice")]
    public void ACountedReadThroughAMutableMemberIsRefusedAtTheRead(string form, string mutable)
    {
        AssertRefused(Counted(form, mutable), mutable);
    }

    [Theory]
    [InlineData("slice")]
    [InlineData("list")]
    [InlineData("list slice indexer")]
    [InlineData("list slice method")]
    public void ACountedReadThroughReadonlyMembersIsAdmitted(string form)
    {
        Assert.Empty(Counted(form, mutable: null));
    }

    [Theory]
    [InlineData("slice", "Slice")]
    [InlineData("list", "Count")]
    public void ACountedReadOutsideAReadonlyContextIsNotJudged(string form, string mutable)
    {
        Assert.Empty(Counted(form, mutable, readonlyContext: false));
    }

    [Theory]
    [InlineData("GetEnumerator")]
    [InlineData("MoveNext")]
    [InlineData("Dispose")]
    [InlineData("Current")]
    public void ALoopCallingAMutableEnumeratorMemberIsRefusedAtItsCollection(string mutable)
    {
        AssertRefused(Loop(recorded: true, mutable, "mutable"), mutable);
    }

    [Fact]
    public void ALoopWhoseEnumeratorIsUnrecordedIsRefusedAsAGetEnumeratorCall()
    {
        AssertRefused(Loop(recorded: false, mutable: null, "mutable"), "GetEnumerator");
    }

    [Fact]
    public void ALoopWhoseEnumeratorMembersAreAllReadonlyIsAdmitted()
    {
        Assert.Empty(Loop(recorded: true, mutable: null, "mutable"));
    }

    [Theory]
    [InlineData("MoveNext")]
    [InlineData("Current")]
    public void ALocalEnumeratorMemberIsAdmittedOnlyOnAnOwnedCollection(string local)
    {
        Assert.Empty(Loop(recorded: true, local, "local", owned: true));
        AssertRefused(Loop(recorded: true, local, "local", owned: false), local);
    }

    [Fact]
    public void AnUnrecordedLoopOutsideAReadonlyContextIsNotJudged()
    {
        Assert.Empty(Loop(recorded: false, mutable: null, "mutable", readonlyContext: false));
    }

    private static void AssertRefused(IReadOnlyList<Diagnostic> findings, string member)
    {
        var refused = Assert.Single(findings);

        Assert.Equal("MIST0257", refused.Number.Value);
        Assert.Equal(("hand-built.mist", 38), (refused.Location.Path, refused.Position().Start.Column));
        Assert.Equal(
            $"Cannot call '{member}' from readonly method 'Peek': it is not readonly. A non-readonly call requires a local member on an owned receiver.",
            refused.Message);
    }

    private IReadOnlyList<Diagnostic> Counted(string form, string? mutable, bool readonlyContext = true)
    {
        var count = Getter("Count", strip, integer, mutable == "Count" ? "mutable" : "readonly");
        var element = new Indexer(integer, [new Parameter("index", integer)], Declared(mutable == "this[]" && form == "list" ? "mutable" : "readonly"))
        {
            Getter = new PropertyAccessor { Body = Body(strip, integer, mutable == "this[]" && form == "list" ? "mutable" : "readonly") },
            DeclaringType = strip,
        };
        var rangeKind = mutable == "this[]" && form == "list slice indexer" ? "mutable" : "readonly";
        var range = new Indexer(strip, [new Parameter("range", model.Type("Range"))], Declared(rangeKind))
        {
            Getter = new PropertyAccessor { Body = Body(strip, strip, rangeKind) },
            DeclaringType = strip,
        };
        var slice = Method("Slice", strip, strip, mutable == "Slice" ? "mutable" : "readonly", new Parameter("start", integer), new Parameter("length", integer));
        var reads = new CountedIndexer(element, integer, count);
        Expression read = form switch
        {
            "slice" => new IndexExpression(
                HandBuiltModel.Node(37), Handed(),
                new RangeExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(integer, 0L), HandBuiltModel.Literal(integer, 1L), model.Type("Range")), strip)
            {
                Slice = new CountedSlice(count, null, slice),
            },
            "list" => Matches(new ListPattern(HandBuiltModel.Node(37), [First()], strip) { Reads = reads }),
            "list slice indexer" => Matches(new ListPattern(HandBuiltModel.Node(37), [First(), Rest()], strip) { Reads = reads, Slice = new CountedSlice(count, range, null) }),
            "list slice method" => Matches(new ListPattern(HandBuiltModel.Node(37), [First(), Rest()], strip) { Reads = reads, Slice = new CountedSlice(count, null, slice) }),
            _ => throw new ArgumentOutOfRangeException(nameof(form)),
        };

        return Peek(readonlyContext, new LocalDeclarationStatement(new LocalVariable("result", read.Type), read));
    }

    private IReadOnlyList<Diagnostic> Loop(bool recorded, string? mutable, string kind, bool owned = false, bool readonlyContext = true)
    {
        var getEnumerator = Method("GetEnumerator", strip, cursor, mutable == "GetEnumerator" ? kind : "readonly");
        var moveNext = Method("MoveNext", cursor, boolean, mutable == "MoveNext" ? kind : "readonly");
        var current = Getter("Current", cursor, integer, mutable == "Current" ? kind : "readonly");
        _ = Method("Dispose", cursor, model.Type("Void"), mutable == "Dispose" ? kind : "readonly");
        var statements = new List<Statement>();
        var s = new LocalVariable("s", strip);
        Expression collection = Handed(37);

        if(owned)
        {
            statements.Add(new LocalDeclarationStatement(s, new NewExpression(HandBuiltModel.Node(), strip, [], null, [], [])));
            collection = new LocalReferenceExpression(HandBuiltModel.Node(37), s);
        }

        statements.Add(new ForEachStatement(new LocalVariable("item", integer), collection, HandBuiltModel.Block())
        {
            GetEnumerator = recorded ? getEnumerator : null,
            MoveNext = recorded ? moveNext : null,
            Current = recorded ? current : null,
        });

        return Peek(readonlyContext, [.. statements]);
    }

    private IReadOnlyList<Diagnostic> Peek(bool readonlyContext, params Statement[] statements)
    {
        var body = HandBuiltModel.Block(statements);
        var probe = HandBuiltModel.Class("Probe");
        var peek = new Method("Peek", integer, [], new MemberModifiers { IsStatic = true, IsReadonly = readonlyContext }) { Body = body, DeclaringType = probe };

        return model.Analyze(new ReadonlyAnalyzer(), body, [strip, cursor], probe, peek);
    }

    private Method Method(string name, ClassType owner, IMistType returns, string kind, params Parameter[] parameters)
    {
        var method = new Method(name, returns, [.. parameters], Declared(kind)) { Body = Body(owner, returns, kind), DeclaringType = owner };
        owner.MethodsList.Add(method);
        return method;
    }

    private Property Getter(string name, ClassType owner, IMistType type, string kind)
    {
        var property = new Property(name, type, Declared(kind)) { Getter = new PropertyAccessor { Body = Body(owner, type, kind) }, DeclaringType = owner };
        owner.PropertiesList.Add(property);
        return property;
    }

    private static MemberModifiers Declared(string kind)
    {
        return new MemberModifiers { IsReadonly = kind == "readonly", IsLocal = kind == "local" };
    }

    private Block Body(ClassType owner, IMistType returns, string kind)
    {
        var result = new ReturnStatement(HandBuiltModel.Literal(returns), returns);

        return kind == "readonly"
            ? HandBuiltModel.Block(result)
            : HandBuiltModel.Block(
                new ExpressionStatement(new AssignmentExpression(
                    HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), owner.FieldsList[0]), HandBuiltModel.Literal(integer, 1L), integer)),
                result);
    }

    private IsPatternExpression Matches(ListPattern list)
    {
        return new IsPatternExpression(HandBuiltModel.Node(), Handed(), list, boolean);
    }

    private ListPatternElement First()
    {
        return new ListPatternElement(new CatchAllPattern(HandBuiltModel.Node(), integer, new LocalVariable("first", integer)), IsSlice: false, integer);
    }

    private ListPatternElement Rest()
    {
        return new ListPatternElement(new CatchAllPattern(HandBuiltModel.Node(), strip, new LocalVariable("rest", strip)), IsSlice: true, strip);
    }

    private LocalReferenceExpression Handed(int offset = 0)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(offset), new LocalVariable("s", strip) { Parameter = new Parameter("s", strip) });
    }
}