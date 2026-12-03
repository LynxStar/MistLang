using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.SignatureFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class SignaturePassSlotAndChainTests
{
    private readonly SignatureFragments s = new();
    private readonly UsesFragments u;
    private readonly ContextRead[] reading;

    public SignaturePassSlotAndChainTests()
    {
        u = s.U;
        reading = [new ContextRead(s.N.Conn, Holder.Frozen)];
    }

    [Theory]
    [InlineData("auto-property")]
    [InlineData("result")]
    [InlineData("closed by the base clause")]
    public void ADerivedCloneReadsThroughEverySlotTheCopyCopiesAsTheCloneDerivationJudgesIt(string slot)
    {
        var part = s.Owned("Part");
        _ = s.Method(part, "Clone", part, Block(Calls(s.Fetch), new ReturnStatement(UsesFragments.New(part, null, []), part)));
        var crate = s.Owned("Crate<>");
        var item = DeclarationFragments.Parameter(crate, crate.Scope, "T");
        var box = s.Owned("Box", slot == "closed by the base clause" ? u.F.Model.Interner.GetOrCreateConstructedType(crate, [part]) : null);

        _ = slot switch
        {
            "auto-property" => (object)s.Property(box, "Held", getter: null, type: part),
            "result" => OwnedSlotFragments.Hold(box, "Tried", new ResultModel().Result(part, u.F.Int32)),
            _ => OwnedSlotFragments.Hold(crate, "Fitted", item),
        };

        box.DerivedClone = new Method("Clone", box, [], default) { DeclaringType = box, IsDerivedClone = true };

        Assert.Equal(reading, s.Solve().Signatures.Of(box.DerivedClone).Reads);
    }

    [Theory]
    [InlineData(ConstructorChainKind.Base, true)]
    [InlineData(ConstructorChainKind.None, true)]
    [InlineData(ConstructorChainKind.None, false)]
    public void AChainedConstructorsReadOfTheBasesTypeParameterIsAReadOfWhatTheDerivingTypeClosedItTo(ConstructorChainKind written, bool declared)
    {
        var item = u.F.Shelf.TypeParametersList[0];
        var made = s.Constructor(u.F.Shelf);
        made.ContextBindingsList.Add(new ContextBinding(item, "held"));
        var crate = s.Owned("Crate", u.F.Model.Interner.GetOrCreateConstructedType(u.F.Shelf, [s.N.Conn]));
        var chaining = new Constructor("Crate", crate, [], DeclarationFragments.Public)
        {
            DeclaringType = crate,
            Body = Block(),
            ChainKind = written,
            ChainedConstructor = written == ConstructorChainKind.Base ? made : null,
        };

        if(declared)
        {
            crate.ConstructorsList.Add(s.Bodied(chaining));
        }

        var signatures = s.Solve().Signatures;

        Assert.Equal<ContextRead>([new ContextRead(item, Holder.Frozen)], signatures.Of(made).Reads);
        Assert.Equal(reading, signatures.Of(declared ? chaining : crate).Reads);
    }
}