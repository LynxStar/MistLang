using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ConstraintClosingSiteTests
{
    [Theory]
    [InlineData("type")]
    [InlineData("method")]
    [InlineData("pack-element-against-a-constraint-naming-its-pack")]
    public void ClosingReportsItsOwnNode(string site)
    {
        var fragment = new DeclarationFragments();
        var owner = fragment.Class("Gate");
        var registry = fragment.Built.Model.ConstructorConstraintClosures;
        var node = HandBuiltModel.Node(55);

        if(site == "pack-element-against-a-constraint-naming-its-pack")
        {
            var ranked = fragment.Abstract("IRank");
            _ = DeclarationFragments.Parameter(ranked, ranked.Scope, "T");
            var pack = DeclarationFragments.Parameter(owner, owner.Scope, "Ts");
            pack.PackKind = TypePackKind.Unbracketed;
            pack.ConstraintsList.Add(new TypeConstraint(fragment.Built.Interner.GetOrCreateConstructedType(ranked, [pack])));
            var score = fragment.Class("Score");
            var grade = fragment.Class("Grade");
            var ranking = fragment.Built.Interner.GetOrCreateConstructedType(ranked, [score]);
            score.BaseAbstractTypes.Add(ranking);
            grade.BaseAbstractTypes.Add(ranking);
            var held = fragment.Built.Interner.LiftPack(fragment.Built.Type("Type"), new TypePackValue([score, grade]));
            registry.RecordType(owner, [held], node);
        }
        else if(site == "type")
        {
            var parameter = DeclarationFragments.Parameter(owner, owner.Scope, "T");
            parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Class));
            registry.RecordType(owner, [HandBuiltModel.Struct("SomeStruct")], node);
        }
        else
        {
            var method = DeclarationFragments.Method(owner, "Take", fragment.Built.Type("Int32"));
            var parameter = DeclarationFragments.Parameter(method, owner.Scope, "T");
            parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Class));
            var argument = HandBuiltModel.Struct("SomeStruct");
            registry.RecordMethod(method, [argument], TypeSubstitution.Empty.With(parameter, argument), node);
        }

        var finding = Assert.Single(fragment.Run(new ConstraintAnalyzer()));
        Assert.Equal("MIST0178", finding.Number.Value);
        Assert.Equal("hand-built.mist", finding.Location.Path);
        Assert.Equal(56, finding.Position().Start.Column);
    }

    [Fact]
    public void AClrExtensionCallIsJudgedByItsBlocksStructConstraint()
    {
        var built = new HandBuiltModel();
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Struct));
        var block = new ExtensionBlock("c", "Probe", new Scope(null), null) { ResolvedReceiverType = parameter };
        block.TypeParametersList.Add(parameter);
        var hue = HandBuiltModel.Enum("Hue", built.Type("Int32"));
        var size = new Method("Size", built.Type("Int32"), [], new MemberModifiers { IsClrProjected = true })
        {
            ClosedBlock = block,
            BlockClosing = TypeSubstitution.ForParameters([parameter], [hue]),
        };

        var finding = Assert.Single(built.Analyze(new ConstraintAnalyzer(), FrameFragments.Call(size, HandBuiltModel.Literal(hue), 55)));

        Assert.Equal("MIST0178", finding.Number.Value);
        Assert.Equal(56, finding.Position().Start.Column);
    }

    [Theory]
    [InlineData("a conformer", "Int32", true)]
    [InlineData("a conformer", "String", false)]
    [InlineData("a conformer", "Int32 or String", false)]
    [InlineData("a value held as the abstract", "Int32", false)]
    public void ADefaultsConstructorConstraintOverASlotWithTypeParametersIsClosedOnWhatTheReceiverFillsTheSlotWith(string receiver, string taken, bool admitted)
    {
        var fragment = new DeclarationFragments();
        var integer = fragment.Built.Type("Int32");
        var bound = fragment.Abstract("IHeld");
        var slotted = fragment.Abstract("ISlotted");
        var holding = new TypeSlot("Held<>", 0, slotted.Scope, slotted);
        _ = DeclarationFragments.Parameter(holding, slotted.Scope, "X");
        holding.ConstraintsList.Add(new TypeConstraint(bound));
        slotted.TypeSlotsList.Add(holding);
        var method = new Method("Make", integer, [], DeclarationFragments.Public) { DeclaringType = slotted, Scope = new MethodScope(slotted.Scope), Body = HandBuiltModel.Block() };
        var parameter = DeclarationFragments.Parameter(method, slotted.Scope, "U");
        parameter.ConstraintsList.Add(new ConstructorConstraint([new ConstructedType(holding, [integer])]));
        var box = fragment.Class("Box<>");
        _ = DeclarationFragments.Parameter(box, box.Scope, "V");
        box.BaseAbstractTypes.Add(bound);
        var conformer = fragment.Class("Thing");
        conformer.BaseAbstractTypes.Add(slotted);
        var alias = fragment.Alias("Held<>", box, conformer);
        alias.AliasedType = new ConstructedType(box, [DeclarationFragments.Parameter(alias, alias.Scope, "Y")]);
        var made = fragment.Class("Made");
        made.ConstructorsList.AddRange(taken.Split(" or ").Select(type =>
            new Constructor("Made", made, [new Parameter("held", new ConstructedType(box, [fragment.Built.Type(type)]))], DeclarationFragments.Public) { DeclaringType = made }));
        var registry = fragment.Built.Model.ConstructorConstraintClosures;

        registry.RecordMethod(method, [made], TypeSubstitution.Empty.With(parameter, made), HandBuiltModel.Node(55), source: receiver == "a conformer" ? conformer : slotted);

        Assert.Equal(admitted ? [] : ["MIST0179"], fragment.Run(new ConstraintAnalyzer()).Select(finding => finding.Number.Value));
        var closed = Assert.IsType<ConstructedType>(Assert.Single(Assert.Single(registry.Closures).Closed));
        Assert.Same(receiver == "a conformer" ? box : holding, closed.Definition);
    }
}