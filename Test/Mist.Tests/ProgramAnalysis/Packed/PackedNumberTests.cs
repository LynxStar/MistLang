using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Packed;

public sealed class PackedNumberTests
{
    private readonly PackedFragments f = new();

    [Fact]
    [Trait("Tier", "1")]
    public void AStructThatStoresOneGroupAndNothingElseIsThatGroup()
    {
        var owner = PackedFragments.Holder();
        var group = f.Group(owner, "UInt16");
        _ = PackedFragments.Add(group, "Enabled", f.Bool);
        owner.FieldsList.Add(new Field("Shared", f.Int, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = owner });
        owner.PropertiesList.Add(new Property("Computed", f.Bool, default) { DeclaringType = owner, Getter = new PropertyAccessor() });
        owner.PropertiesList.Add(new Property("Preset", f.Int, new MemberModifiers { IsStatic = true }) { DeclaringType = owner, Getter = new PropertyAccessor { IsAuto = true } });

        Assert.Same(group, PackedGroups.OnlyGroup(owner));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("a second group")]
    [InlineData("a field beside the group")]
    [InlineData("a stored property beside the group")]
    [InlineData("a base struct")]
    [InlineData("a base that did not resolve")]
    [InlineData("a ref struct")]
    [InlineData("no group")]
    [InlineData("a class")]
    public void AStructThatStoresAnythingElseIsNotOneNumber(string what)
    {
        ConcreteType owner = what == "a class" ? HandBuiltModel.Class("Holder") : PackedFragments.Holder();
        if(what != "no group")
        {
            _ = PackedFragments.Add(PackedFragments.Group(owner, f.Of("UInt16")), "Enabled", f.Bool);
        }

        switch(what)
        {
            case "a second group": _ = PackedFragments.Add(PackedFragments.Group(owner, f.Of("Byte")), "Other", f.Bool); break;
            case "a field beside the group": owner.FieldsList.Add(new Field("Count", f.Int, OwnershipKind.Unrestricted, default) { DeclaringType = owner }); break;
            case "a stored property beside the group":
                owner.PropertiesList.Add(new Property("Kept", f.Int, default) { DeclaringType = owner, Getter = new PropertyAccessor { IsAuto = true } });
                break;
            case "a base struct": owner.BaseType = PackedFragments.Holder("Base"); break;
            case "a base that did not resolve": owner.BaseUnresolved = true; break;
            case "a ref struct": owner.Modifiers = owner.Modifiers with { IsRef = true }; break;
        }

        Assert.Null(PackedGroups.OnlyGroup(owner));
        Assert.False(PackedGroups.CompareAsNumbers(owner, owner));
        Assert.Null(PackedGroups.Conversion(owner, f.Of("UInt16")));
        Assert.Null(PackedGroups.Conversion(f.Of("UInt16"), owner));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void TwoValuesOfOneGroupOnlyStructCompareAndNoOtherPairDoes()
    {
        var header = OneGroup("Header", "UInt16");
        var other = OneGroup("Other", "UInt16");

        Assert.Same(f.Bool, OperatorAdmissibility.ResultType(BinaryOperatorKind.Equal, header, header, WellKnown));
        Assert.Same(f.Bool, OperatorAdmissibility.ResultType(BinaryOperatorKind.NotEqual, header, header, WellKnown));
        Assert.Null(OperatorAdmissibility.ResultType(BinaryOperatorKind.Equal, header, other, WellKnown));
        Assert.Null(OperatorAdmissibility.ResultType(BinaryOperatorKind.Equal, header, f.Of("UInt16"), WellKnown));
        Assert.Null(OperatorAdmissibility.ResultType(BinaryOperatorKind.LessThan, header, header, WellKnown));
        Assert.Null(OperatorAdmissibility.ResultType(BinaryOperatorKind.Add, header, header, WellKnown));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AStructWithAFieldBesideItsGroupKeepsNoComparison()
    {
        var mixed = OneGroup("Mixed", "UInt16");
        mixed.FieldsList.Add(new Field("Count", f.Int, OwnershipKind.Unrestricted, default) { DeclaringType = mixed });

        Assert.Null(OperatorAdmissibility.ResultType(BinaryOperatorKind.Equal, mixed, mixed, WellKnown));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("UInt16", "UInt16", true)]
    [InlineData("UInt16", "Int32", false)]
    [InlineData("UInt16", "Byte", false)]
    [InlineData("Int64", "Int64", true)]
    [InlineData("Int64", "UInt64", false)]
    [InlineData("UInt16", "String", false)]
    public void AGroupOnlyStructConvertsToItsStorageTypeAndToNoOther(string storage, string target, bool converts)
    {
        var header = OneGroup("Header", storage);

        Assert.Equal(converts ? PackedConversion.ToNumber : null, PackedGroups.Conversion(header, f.Of(target)));
        Assert.Equal(converts, CastAnalyzer.Judge(Cast(HandBuiltRefinements.Local(header), f.Of(target)), f.H.Built.Interner, CloneConversionRefusals.None) is null);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("UInt16", null, null)]
    [InlineData("Byte", null, null)]
    [InlineData("Int32", null, "MIST0743")]
    [InlineData("Int64", null, "MIST0743")]
    [InlineData("Int16", null, "MIST0743")]
    [InlineData("Int32", 10851L, null)]
    [InlineData("Int32", 65535L, null)]
    [InlineData("Int32", 65536L, "MIST0743")]
    [InlineData("Int32", -1L, "MIST0743")]
    [InlineData("String", null, "MIST0149")]
    [InlineData("Boolean", null, "MIST0149")]
    public void ANumberConvertsToAGroupOnlyStructWhenItsStorageTypeWouldTakeIt(string from, long? constant, string? refused)
    {
        var header = OneGroup("Header", "UInt16");
        var optional = f.H.Built.Interner.GetOrCreateUnionType([header, f.Of("Void")]);
        Expression operand = constant is { } value ? HandBuiltModel.Literal(f.Of(from), value) : HandBuiltRefinements.Local(f.Of(from));
        var cast = new CastExpression(HandBuiltModel.Node(), operand, header, [], optional);

        Assert.Equal(refused is null or "MIST0743" ? PackedConversion.FromNumber : null, PackedGroups.Conversion(f.Of(from), header));
        Assert.Equal(refused, CastAnalyzer.Judge(cast, f.H.Built.Interner, CloneConversionRefusals.None)?.Number.Value);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ARangedNumberConvertsAsTheNumberItNarrows()
    {
        var header = OneGroup("Header", "UInt16");

        Assert.Equal(PackedConversion.FromNumber, PackedGroups.Conversion(f.Range(0, 9, "Small", f.Of("UInt16")), header));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ANumberOfAWiderTypeIsRefusedAtTheCastWithTheStorageTypeNamed()
    {
        var header = OneGroup("Header", "UInt16");
        var cast = new CastExpression(HandBuiltModel.Node(41), HandBuiltRefinements.Local(f.Int), header, [], header);

        var finding = Assert.Single(f.H.Built.Analyze(new CastAnalyzer(), cast));

        Assert.Equal("MIST0743", finding.Number.Value);
        Assert.Equal(42, finding.Position().Start.Column);
        Assert.Equal(
            "Cannot cast 'int' to 'Header'. 'Header' is one packed group, so a cast to it takes a number of its storage type 'ushort', and 'int' does not convert to 'ushort' implicitly. Cast the number to 'ushort' first.",
            finding.Message);
    }

    private StructType OneGroup(string name, string storage)
    {
        var owner = PackedFragments.Holder(name);
        owner.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        var group = f.Group(owner, storage);
        _ = PackedFragments.Add(group, "Enabled", f.Bool);
        _ = PackedFragments.Add(group, "Length", f.Of("Byte"));
        return owner;
    }

    private IMistType WellKnown(WellKnownType known)
    {
        return f.H.Built.Type(known.Name);
    }

    private static CastExpression Cast(Expression operand, IMistType target)
    {
        return new CastExpression(HandBuiltModel.Node(), operand, target, [], target);
    }
}