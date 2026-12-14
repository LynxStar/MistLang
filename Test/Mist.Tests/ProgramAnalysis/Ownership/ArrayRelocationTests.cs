using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.StatementUsesFragments;
using static Mist.Tests.Helpers.UsesFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class ArrayRelocationTests
{
    private readonly StatementUsesFragments body = new();
    private readonly Field backing;
    private readonly Field other;
    private readonly Method factory;
    private readonly LocalVariable alias;
    private readonly LocalVariable grown;
    private readonly TypeParameter length;

    public ArrayRelocationTests()
    {
        var u = body.U;
        var array = u.F.Model.Type("Array<,>");
        var element = u.F.Model.Interner.GetOrCreateUnionType([u.F.Ticket, u.F.Void]);
        var storage = new ConstructedType(array, [element, new LiftedType(u.F.Int32, 2)]);
        var larger = new ConstructedType(array, [element, new LiftedType(u.F.Int32, 4)]);
        backing = new Field("items", storage, default, default) { DeclaringType = u.F.Rig };
        other = new Field("other", storage, default, default) { DeclaringType = u.F.Rig };
        u.F.Rig.FieldsList.AddRange([backing, other]);
        alias = u.Local("alias", storage, Holder.Borrowed);
        grown = u.Local("grown", larger, Holder.Borrowed);
        factory = new Method("FromSource", larger, [Taking("borrowed", storage)], new MemberModifiers { IsStatic = true, IsIntrinsic = true })
        {
            DeclaringType = array,
            ReturnOwnership = OwnershipKind.Borrowed,
            ReturnedLoanParameter = 0,
        };
        length = new TypeParameter("Length", 1, new Scope(null), array) { Domain = u.F.Int32, IsDependent = true };
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADirectTransferMustInstallIntoItsSource(bool matches)
    {
        var resize = Call(factory, null, Access(backing));
        var result = body.Walk(Block(Store(matches ? backing : other, resize)));

        Assert.Empty(result.Uses);
        Assert.Equal(matches, result.Rows.Count == 0);
        Assert.All(result.Rows, row => Assert.Same(resize, row.At));
    }

    [Theory]
    [InlineData("same")]
    [InlineData("wrong")]
    [InlineData("abandoned")]
    [InlineData("one path")]
    public void AReplacementIsOwedOnEveryPathUntilItsFieldIsRestored(string destination)
    {
        var resize = Call(factory, null, Ref(alias));
        var restore = Store(destination == "wrong" ? other : backing, Ref(grown));
        Statement finish = destination switch
        {
            "abandoned" => Block(),
            "one path" => new IfStatement(Ref(body.U.Local("condition", body.U.F.Model.Type("Boolean"))), Block(restore), null),
            _ => restore,
        };
        var result = body.Walk(Block(Declare(alias, Access(backing)), Declare(grown, resize), finish));

        Assert.Empty(result.Uses);
        if(destination == "same")
        {
            Assert.Empty(result.Rows);
        }
        else
        {
            Assert.Contains(result.Rows, row => row.Reason == RowReason.RetainedArrayLease && ReferenceEquals(row.At, resize));
        }
    }

    [Theory]
    [InlineData("source")]
    [InlineData("alias")]
    [InlineData("result")]
    [InlineData("restored")]
    public void ReadingLengthRequiresALiveHolder(string read)
    {
        var source = Declare(alias, Access(backing));
        var result = Declare(grown, Call(factory, null, Ref(alias)));
        var restore = Store(backing, Ref(grown));
        Expression receiver = read switch
        {
            "alias" => Ref(alias),
            "result" => Ref(grown),
            _ => Access(backing),
        };
        var lengthRead = Run(SlotReads.Read(receiver, length));
        var test = read is "source" or "alias"
            ? Block(source, result, lengthRead, restore)
            : Block(source, result, restore, lengthRead);
        var walked = body.Walk(test);

        Assert.Empty(walked.Rows);
        if(read == "restored")
        {
            Assert.Empty(walked.Uses);
        }
        else
        {
            var refusal = Assert.Single(walked.Uses);
            Assert.Same(receiver, refusal.Use.At);
            Assert.Equal(read == "source", refusal.Lent is not null);
        }
    }

    private static FieldReferenceExpression Access(Field field)
    {
        return new FieldReferenceExpression(Node(), field);
    }

    private static ExpressionStatement Store(Field field, Expression value)
    {
        return Run(StoreFragments.Assign(Access(field), value));
    }
}