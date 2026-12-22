using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class AnonymousTypeArgumentSiteTests
{
    private readonly DeclarationFragments f = new();
    private readonly AnonymousType anonymous;
    private readonly Method generic;

    public AnonymousTypeArgumentSiteTests()
    {
        anonymous = f.Built.Interner.GetOrCreateAnonymousType(["X"], [f.Built.Type("Int32")]);
        generic = new Method("Id", f.Built.Type("Int32"), [], DeclarationFragments.Public);
        generic.TypeParametersList.Add(new TypeParameter("T", 0, new Scope(null), null));
    }

    [Fact]
    public void ACallIsReportedAtItselfWithTheTypeAndTheParameter()
    {
        f.Root = Statements(Call(37, Value()));

        var finding = Assert.Single(Run());
        Assert.Equal("MIST0690", finding.Number.Value);
        Assert.Equal(38, finding.Position().Start.Column);
        Assert.StartsWith("Cannot close type parameter 'T' with '{ X: ", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ACallMadeOnARefusedOneIsTheSameMistake()
    {
        f.Root = Statements(Call(50, Call(43, Call(37, Value()))));

        Assert.Equal(38, Assert.Single(Run()).Position().Start.Column);
    }

    [Fact]
    public void ALocalKeptFromARefusedCallIsTheSameMistakeAndOneKeptFromTheValueIsNot()
    {
        var first = Call(37, Value());
        var kept = new LocalVariable("one", anonymous) { FailureSource = first };
        var plain = new LocalVariable("two", anonymous) { FailureSource = Value() };
        f.Root = HandBuiltModel.Block(
            new LocalDeclarationStatement(kept, first),
            new ExpressionStatement(Call(50, Read(kept))),
            new ExpressionStatement(Call(60, Read(plain))));

        Assert.Equal([38, 61], Run().Select(finding => finding.Position().Start.Column));
    }

    [Fact]
    public void AClosingNoCallCarriesIsReportedOnceFromTheRegistry()
    {
        f.Built.Model.ConstructorConstraintClosures.RecordMethod(generic, [anonymous], TypeSubstitution.Empty, HandBuiltModel.Node(37));
        f.Built.Model.ConstructorConstraintClosures.RecordMethod(generic, [f.Built.Type("Int32")], TypeSubstitution.Empty, HandBuiltModel.Node(45));
        f.Built.Model.ConstructorConstraintClosures.RecordMethod(generic, [anonymous], TypeSubstitution.Empty, HandBuiltModel.Node(50, "elsewhere.mist"));

        Assert.Equal(38, Assert.Single(Run()).Position().Start.Column);
    }

    [Fact]
    public void ACallTheRegistryAlsoHoldsIsReportedOnce()
    {
        var inner = Call(37, Value());
        var outer = Call(43, inner);
        f.Built.Model.ConstructorConstraintClosures.RecordMethod(generic, [anonymous], TypeSubstitution.Empty, inner.Node);
        f.Built.Model.ConstructorConstraintClosures.RecordMethod(generic, [anonymous], TypeSubstitution.Empty, outer.Node);
        f.Root = Statements(outer);

        Assert.Equal(38, Assert.Single(Run()).Position().Start.Column);
    }

    private InvocationExpression Call(int offset, Expression argument)
    {
        var at = HandBuiltModel.Node(offset);
        return new InvocationExpression(at, new MethodReferenceExpression(at, generic, [argument.Type]), [argument], argument.Type, generic, [argument.Type]);
    }

    private AnonymousObjectExpression Value()
    {
        return new AnonymousObjectExpression(HandBuiltModel.Node(30), [HandBuiltModel.Literal(f.Built.Type("Int32"), 1)], anonymous);
    }

    private static LocalReferenceExpression Read(LocalVariable local)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(30), local);
    }

    private static Block Statements(params Expression[] values)
    {
        return HandBuiltModel.Block([.. values.Select(value => new ExpressionStatement(value))]);
    }

    private IReadOnlyList<Diagnostic> Run()
    {
        return f.Run(new AnonymousTypeArgumentAnalyzer());
    }
}