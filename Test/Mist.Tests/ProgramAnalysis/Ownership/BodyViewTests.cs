using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using Holder = Mist.ProgramAnalysis.Ownership.Holder;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class BodyViewTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void ATupleElementIsTakenByItsTupleSoItsStatementAndRootAreTheTuples()
    {
        var named = new CatchAllPattern(Node(), f.Int32, f.Local("left", f.Int32));
        var pair = f.Model.Interner.GetOrCreateTupleType([f.Int32, f.Int32]);
        var tuple = new TuplePattern(Node(), [named, new CatchAllPattern(Node(), f.Int32, null)], pair, null, null);
        var statement = LifetimeFragments.Run(new IsPatternExpression(Node(), LifetimeFragments.Ref(f.Local("pair")), tuple, f.Boolean));
        var body = Block(statement);
        var view = Over(body);
        var element = new TupleElement(tuple, 1);

        Assert.Same(tuple, view.Taker(element));
        Assert.Same(statement, view.StatementOf(element));
        Assert.Same(body, view.RootOf(element));
        Assert.Equal(view.Order(tuple), view.Order(element));
    }

    [Fact]
    public void ARefinementsPredicateIsTakenByItsTypeTest()
    {
        var predicate = new CatchAllPattern(Node(), f.Int32, null);
        var typed = new TypeTestPattern(Node(), f.Int32, f.Local("n", f.Int32), refinement: predicate);
        var body = Block(LifetimeFragments.Run(new IsPatternExpression(Node(), LifetimeFragments.Ref(f.Local("x", f.Int32)), typed, f.Boolean)));
        var view = Over(body);

        Assert.Same(typed, view.Taker(predicate));
        Assert.Same(body, view.RootOf(predicate));
        Assert.True(view.Order(typed) < view.Order(predicate));
    }

    [Fact]
    public void ANodeOfNoRootHasNoTakerToAnswerFor()
    {
        var view = Over(Block(LifetimeFragments.Run(Literal(f.Int32, 1L))));

        Assert.Null(view.Taker(view.Body!));
        _ = Assert.Throws<InvalidOperationException>(() => view.Taker(Literal(f.Int32, 2L)));
    }

    [Fact]
    public void ALocalLeadsToTheStatementOrThePatternThatDeclaresIt()
    {
        var task = f.Local("t", f.Token);
        var declaration = LifetimeFragments.Declare(task, f.New(1));
        var bound = f.Local("n", f.Token);
        var typed = new TypeTestPattern(Node(), f.Token, bound);
        var test = LifetimeFragments.Run(new IsPatternExpression(Node(), LifetimeFragments.Ref(task), typed, f.Boolean));
        var view = Over(Block(declaration, test));

        Assert.Same(declaration, view.DeclarationOf(task));
        Assert.Same(typed, view.DeclarationOf(bound));
        Assert.Null(view.DeclarationOf(f.Local("parameter", f.Token)));
    }

    [Fact]
    public void OrderIsSourceOrderOverTheRootsAndANodeOfNoRootComesLast()
    {
        var first = LifetimeFragments.Run(Literal(f.Int32, 1L));
        var second = LifetimeFragments.Run(Literal(f.Int32, 2L));
        var view = Over(Block(first, second));

        Assert.True(view.Order(first) < view.Order(first.Expression));
        Assert.True(view.Order(first.Expression) < view.Order(second));
        Assert.Equal(int.MaxValue, view.Order(Literal(f.Int32, 3L)));
    }

    [Fact]
    public void APlaceIsHeldAsItsRootIs()
    {
        var lease = f.Local("lease", f.Token);
        var view = BodyView.Over(new FlowGraphs(), [], local => ReferenceEquals(local, lease) ? Holder.Frozen : Holder.Owner, Holder.Borrowed, Signatures.Empty, null!);

        Assert.Equal(Holder.Frozen, view.HolderOf(new Place(lease).Field(f.First)));
        Assert.Equal(Holder.Borrowed, view.HolderOf(BodyView.ThisPlace.Field(f.First)));
        Assert.Equal(Holder.ReadonlyRef, view.HolderOf(new Place(new Installed("with (h)", Holder.ReadonlyRef))));
        Assert.Equal(Holder.Owner, view.HolderOf(new Place(f.New(1))));
    }

    private static BodyView Over(Block body)
    {
        return BodyView.Over(new FlowGraphs(), [body], _ => Holder.Owner, Holder.Owner, Signatures.Empty, null!) with { Body = body };
    }
}