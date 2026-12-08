using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using D = Mist.Common.Diagnostics.ProgramAnalysisDiagnostics;

namespace Mist.Tests.ProgramAnalysis.Ownership;

public sealed class ImplicitConstructionReadTests
{
    [Fact]
    [Trait("Tier", "2")]
    public void AConstructionThatNamesNoConstructorReadsContextThroughTheTypeItConstructs()
    {
        var n = new NestedFragments();
        var u = n.U;
        var tray = n.Signed(OwnedSlotFragments.Class("Tray", new MemberModifiers { IsOwned = true }), NestedFragments.Reading(n.Conn, Holder.Frozen));
        var made = UsesFragments.New(tray, null, []);
        var lifted = new AsyncExpression(HandBuiltModel.Node(), made, u.Pending, isLift: true);
        var returned = new ReturnStatement(lifted, u.Pending);
        _ = n.Signed(u.F.Shelf, NestedFragments.Reading(n.Conn, Holder.Borrowed));
        var closed = UsesFragments.New(u.F.Model.Interner.GetOrCreateConstructedType(u.F.Shelf, [u.F.Engine]), null, []);

        var read = Assert.Single(n.At(made, returned).SelectMany(call => call.Uses));

        Assert.Equal(new ReadThrough(n.Conn, tray), read.For);
        Assert.Equal(new Lending(read.Place, new ReadThrough(n.Conn, tray)), ReportFactFragments.Subject(n.At(lifted, returned)));
        Assert.Equal(new ReadThrough(n.Conn, u.F.Shelf), Assert.Single(n.At(closed).SelectMany(call => call.Uses)).For);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ATaskOfAContextReadATypesInitializersMakeNamesTheTypeAsADeclaredConstructorIsNamed()
    {
        var r = new ReportFragments();
        var conn = r.Local("conn", Holder.Borrowed);
        var shelf = OwnedSlotFragments.Class("Shelf<>", new MemberModifiers { IsOwned = true });
        var made = UsesFragments.New(shelf, null, []);
        var lifted = new AsyncExpression(HandBuiltModel.Node(22), made, r.Gauge, isLift: true);
        r.Takes(lifted, made);
        r.Takes(new ReturnStatement(lifted, r.Gauge), lifted);

        var found = ReportFragments.Single(new RowRefusal(RowReason.PendingTaskEscapes, lifted, new Lending(new Place(conn), new ReadThrough(r.Engine, shelf)), Escape: new TaskEscape("return", "this task")), r.View());

        Assert.Same(D.PendingTaskEscapes, found.Descriptor);
        Assert.Same(lifted.Node, found.At);
        Assert.Equal(["return", "this task", "conn", "The call reads 'Engine' from context through 'Shelf'"], ReportFragments.Args(found));
    }
}