using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.FieldLeaseFragments;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// How a body lends by location once the backend has its lowering plan (ownership-v3 Requirement 7.1): a lease of a
/// <c>linear</c> struct is a <c>ref</c> local of its lender, a value made for a lend by location is held in a temporary the
/// callee changes in place, and an open <c>owned</c> argument of an object borrow is copied for its closing.
/// </summary>
[Trait("Tier", "3")]
public sealed class LentLocationBodyEmissionTests
{
    private readonly FieldLeaseFragments g = new();

    private readonly StructType ticket;

    private readonly Field t;

    private readonly Method punch;

    public LentLocationBodyEmissionTests()
    {
        ticket = new StructType("Ticket", "Probe", new Scope(null), null, DeclarationFragments.At<Generated.BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public with { IsOwned = true, Discipline = SubstructuralDiscipline.Linear },
        };
        _ = Hold(ticket, "N", g.F.Int32);
        t = Hold(g.Car, "T", ticket);
        punch = g.F.Method(ticket, "Punch", ThisTier.Borrowed);
        g.F.Model.Model.Clones = new CloneDerivation([.. g.F.Types, g.Car, ticket]);
    }

    [Theory]
    [InlineData("an inferred lease", "ref ")]
    [InlineData("a declared lease", "ref ")]
    [InlineData("a read whose lender changes", "ref readonly ")]
    public void ALeaseOfALinearStructFieldIsARefLocalOfTheField(string lease, string keyword)
    {
        var s = lease == "a declared lease" ? Local("s", ticket, OwnershipKind.Borrowed) : Local("s", ticket, infers: true);
        var peek = Static("Peek", g.F.Void, Tiered("t", ticket, OwnershipKind.Unrestricted, isRef: true, isReadonly: true));
        var member = lease == "a read whose lender changes"
            ? g.F.Body(g.Car, "M", ThisTier.Borrowed, Declare(s, Access(This(g.Car), t)), Run(CallOn(Access(This(g.Car), t), punch)), Run(Pass(peek, Ref(s))))
            : g.F.Body(g.Car, "M", ThisTier.Borrowed, Declare(s, Access(This(g.Car), t)), Run(CallOn(Ref(s), punch)));

        Assert.Contains($"{keyword}Ticket s = ref this.T;", Emit(member), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AValueMadeForALendByLocationIsHeldInATemporaryTheCalleeChanges(bool dropped)
    {
        if(dropped)
        {
            ticket.MethodsList.Add(new Method("Drop", g.F.Void, [], DeclarationFragments.Public) { DeclaringType = ticket, Body = HandBuiltModel.Block() });
        }

        var stamp = Static("Stamp", g.F.Void, Tiered("t", ticket, OwnershipKind.Borrowed));
        var member = g.F.Body(g.Car, "M", ThisTier.Borrowed, Run(Pass(stamp, New(ticket))));

        var held = dropped
            ? @"^Ticket (__e\d+) = default!;\nvar (__e\d+) = false;\ntry\n\{\n    Stamp\(ref MistOwnership\.Lent\(ref \1, new Ticket\(\), ref \2\)\);\n\}\nfinally\n\{\n    if \(\2\)\n    \{\n        \2 = false; \1\.Drop\(\);\n    \}\n\}\n$"
            : @"^Ticket (__e\d+) = default!;\nStamp\(ref MistOwnership\.Lent\(ref \1, new Ticket\(\)\)\);\n$";
        Assert.Matches(held, Emit(member));
    }

    [Fact]
    public void AnOpenOwnedArgumentOfAnObjectBorrowIsLentThroughACopyOfItsClosing()
    {
        var open = new TypeParameter("T", 0, new Scope(null), null);
        open.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        var y = Tiered("y", open, OwnershipKind.Borrowed);
        var inner = Static("G", g.F.Void, Tiered("x", open, OwnershipKind.Borrowed));
        var member = new Method("F", g.F.Void, [y], DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = g.Car,
            Body = HandBuiltModel.Block(Run(Pass(inner, Ref(Bound(y))))),
            DeclarationNode = HandBuiltModel.Node(),
        };
        member.TypeParametersList.Add(open);
        g.Car.MethodsList.Add(member);

        Assert.Contains("(MistOwnership.LendCopy(y))", Emit(member), StringComparison.Ordinal);
    }

    private string Emit(Method member)
    {
        using var entered = g.Entered();
        var writer = new CSharpWriter();
        BodyEmitter.EmitMethodBody(member, member.Body!, writer, new DiagnosticBag(), owner: g.Car);
        return writer.ToString();
    }
}