using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

// Tier 2: PurityJudge's element read over an intrinsic indexer, judged through PurityAnalyzer on hand-built bodies.
// The binder records no indexer on such an index, so the promise is the one the receiver's type declares (purity
// Requirements 9.1 to 9.3): `String` declares its indexer pure, and an indexer that does not leaves the element read
// to the storage rule and MIST0138.
[Trait("Tier", "2")]
public sealed class PurityIntrinsicIndexerTests
{
    private const string ReadsMutable = "MIST0138";

    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };
    private static readonly MemberModifiers Pure = Public with { IsPure = true, IsReadonly = true };

    private readonly HandBuiltModel model = new();
    private readonly ClassType integer;
    private readonly ClassType character;
    private readonly ClassType text;
    private readonly ClassType host = HandBuiltModel.Class("Host");

    public PurityIntrinsicIndexerTests()
    {
        integer = Immutable("Int32");
        character = Immutable("Char");
        text = Immutable("String");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AParameterIndexIsAdmittedOnlyThroughAPureIntrinsicIndexer(bool pure)
    {
        Declare(pure);

        AssertJudged(pure, Analyze(Parameter("s", text)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AReadonlyFieldIndexIsAdmittedOnlyThroughAPureIntrinsicIndexer(bool pure)
    {
        Declare(pure);
        var word = HandBuiltModel.Class("Word");
        var field = new Field("Text", text, OwnershipKind.Unrestricted, Public with { IsReadonly = true }) { DeclaringType = word };
        word.FieldsList.Add(field);
        var receiver = new MemberAccessExpression(
            HandBuiltModel.Node(), Parameter("w", word), field.Name, text, member: new FieldResult(field, word, []));

        AssertJudged(pure, Analyze(receiver));
    }

    [Fact]
    public void AMutableFieldOfAnArgumentIsRefusedForTheFieldReadItself()
    {
        Declare(pure: true);
        var word = HandBuiltModel.Class("Word");
        var field = new Field("Text", text, OwnershipKind.Unrestricted, Public) { DeclaringType = word };
        word.FieldsList.Add(field);
        var receiver = new MemberAccessExpression(
            HandBuiltModel.Node(), Parameter("w", word), field.Name, text, member: new FieldResult(field, word, []));

        AssertJudged(admitted: false, Analyze(receiver));
    }

    private static void AssertJudged(bool admitted, IReadOnlyList<Diagnostic> findings)
    {
        if(admitted)
        {
            Assert.True(findings.Count == 0, string.Join("; ", findings.Select(finding => finding.Message)));
            return;
        }

        Assert.Equal(ReadsMutable, Assert.Single(findings).Number.Value);
    }

    private void Declare(bool pure)
    {
        var modifiers = (pure ? Pure : Public) with { IsIntrinsic = true };
        text.IndexersList.Add(new Indexer(character, [new Parameter("index", integer)], modifiers)
        {
            DeclaringType = text,
            Getter = new PropertyAccessor(),
        });
    }

    private IReadOnlyList<Diagnostic> Analyze(Expression receiver)
    {
        var read = new IndexExpression(HandBuiltModel.Node(37), receiver, HandBuiltModel.Literal(integer, 0L), character);
        var method = new Method("First", character, [], Pure with { IsStatic = true })
        {
            DeclaringType = host,
            Body = HandBuiltModel.Block(new ReturnStatement(read, character)),
        };
        host.MethodsList.Add(method);

        return model.Analyze(new PurityAnalyzer(), method.Body, [], host, method);
    }

    private static LocalReferenceExpression Parameter(string name, ClassType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type) { Parameter = new Parameter(name, type) });
    }

    private ClassType Immutable(string name)
    {
        var type = model.Type(name);
        type.Modifiers = Public with { IsReadonly = true, IsIntrinsic = true };
        return type;
    }
}