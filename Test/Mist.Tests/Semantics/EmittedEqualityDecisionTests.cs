using Mist.Backends.CSharpTranspiler.AmbientProvider.Conversions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class EmittedEqualityDecisionTests
{
    private static readonly MistAssembly Source = new("Probe", MistAssemblyKind.Self);
    private readonly HandBuiltModel built = new();

    [Theory]
    [InlineData("Int32", "Byte", true)]
    [InlineData("Int32,Int64,Double,Decimal", "Int32", true)]
    [InlineData("Int64,Single,Double,Decimal", "Byte", true)]
    [InlineData("Char", "Byte", true)]
    [InlineData("String", "String", true)]
    [InlineData("Boolean", "Boolean", true)]
    [InlineData("Int32,UInt32", "UInt32", true)]
    [InlineData("String", "Int32", false)]
    [InlineData("Boolean", "Int32", false)]
    [InlineData("Decimal", "Double", false)]
    [InlineData("Int32", "UInt64", false)]
    [InlineData("Single,Double,Decimal", "Int32", false)]
    [InlineData("Int32,UInt32", "Int64", false)]
    public void ANewtypeMeetsAVariantOnlyWhereOneBuiltInOperatorIsBest(string conversions, string underlying, bool exists)
    {
        var newtype = Class("Wrapped");
        foreach(var target in conversions.Split(','))
        {
            _ = HandBuiltModel.Conversion(newtype, newtype, built.Type(target));
        }

        Assert.Equal(exists, EmittedEquality.Exists(newtype, Enum("Color", built.Type(underlying)), built.Interner));
    }

    [Theory]
    [InlineData("itself", true)]
    [InlineData("the-variants-enum", true)]
    [InlineData("a-type-the-variant-converts-to", true)]
    [InlineData("a-type-it-does-not-convert-to", false)]
    [InlineData("nothing", false)]
    public void ADeclaredEqualityCountsWhereTheVariantConvertsToItsParameter(string compared, bool exists)
    {
        var newtype = Class("Wrapped");
        var color = Enum("Color", compared == "itself" ? newtype : built.Type("Int32"));
        IMistType? right = compared switch
        {
            "itself" => newtype,
            "the-variants-enum" => color,
            "a-type-the-variant-converts-to" => built.Type("Int32"),
            "a-type-it-does-not-convert-to" => built.Type("String"),
            _ => null,
        };
        if(right is not null)
        {
            DeclareEquality(newtype, right);
        }

        Assert.Equal(exists, EmittedEquality.Exists(newtype, color, built.Interner));
    }

    [Theory]
    [InlineData(MistAssemblyKind.Self)]
    [InlineData(MistAssemblyKind.Ambient)]
    public void ANewtypeThatConvertsToTheEnumMeetsItsVariant(MistAssemblyKind assembly)
    {
        var newtype = Class("Wrapped");
        var color = Enum("Color", built.Type("Int32"));
        color.Assembly = new MistAssembly("Other", assembly);
        _ = HandBuiltModel.Conversion(newtype, newtype, color);

        Assert.True(EmittedEquality.Exists(newtype, color, built.Interner));
    }

    [Theory]
    [InlineData("Int32", "Int32", true)]
    [InlineData("Int64", "Int32", true)]
    [InlineData("Boolean", "Boolean", true)]
    [InlineData("Boolean", "Int32", false)]
    public void AConversionToAnOptionalNumberReachesTheLiftedOperator(string target, string underlying, bool exists)
    {
        var (reference, value) = (Class("Wrapped"), Struct("Packed"));
        _ = HandBuiltModel.Conversion(reference, reference, Optional(built.Type(target)));
        _ = HandBuiltModel.Conversion(value, value, Optional(built.Type(target)));
        var color = Enum("Color", built.Type(underlying));

        Assert.Equal(exists, EmittedEquality.Exists(reference, color, built.Interner));
        Assert.Equal(exists, EmittedEquality.Exists(Optional(reference), color, built.Interner));
        Assert.Equal(exists, EmittedEquality.Exists(value, color, built.Interner));
        Assert.Equal(exists, EmittedEquality.Exists(Optional(value), color, built.Interner));
    }

    [Fact]
    public void AConversionToAnOptionalClrEnumMeetsItsVariant()
    {
        var newtype = Class("Wrapped");
        var color = Enum("Color", built.Type("Int32"));
        color.Assembly = MistAssembly.Ambient;
        _ = HandBuiltModel.Conversion(newtype, newtype, Optional(color));

        Assert.True(EmittedEquality.Exists(newtype, color, built.Interner));
    }

    [Theory]
    [InlineData("self,number", false)]
    [InlineData("self,enum", false)]
    [InlineData("self,text", false)]
    [InlineData("self,enum self,number", false)]
    [InlineData("self,self", true)]
    [InlineData("self?,number", true)]
    [InlineData("self?,number?", true)]
    [InlineData("self?,self? self,self", true)]
    public void AStructsOptionalMeetsAVariantOnlyWhereItsEqualityIsLiftedOrTakesTheOptional(string declared, bool optional)
    {
        var newtype = Struct("Wrapped");
        var color = Enum("Color", declared.Contains("text", StringComparison.Ordinal) ? built.Type("String")
            : declared.EndsWith("self", StringComparison.Ordinal) ? newtype : built.Type("Int32"));

        foreach(var pair in declared.Split(' '))
        {
            var sides = pair.Split(',');
            DeclareEquality(newtype, side(sides[1]), side(sides[0]));
        }

        Assert.True(EmittedEquality.Exists(newtype, color, built.Interner));
        Assert.Equal(optional, EmittedEquality.Exists(Optional(newtype), color, built.Interner));

        IMistType side(string name)
        {
            IMistType type = name.TrimEnd('?') switch
            {
                "self" => newtype,
                "enum" => color,
                "text" => built.Type("String"),
                _ => built.Type("Int32"),
            };

            return name.EndsWith('?') ? Optional(type) : type;
        }
    }

    [Fact]
    public void AStructThatAlsoConvertsToTheEnumMeetsItsVariantInBothForms()
    {
        var newtype = Struct("Wrapped");
        var color = Enum("Color", built.Type("Int32"));
        _ = HandBuiltModel.Conversion(newtype, newtype, color);
        DeclareEquality(newtype, color);

        Assert.True(EmittedEquality.Exists(newtype, color, built.Interner));
        Assert.True(EmittedEquality.Exists(Optional(newtype), color, built.Interner));
    }

    private UnionType Optional(IMistType type)
    {
        return new UnionType([type, built.Type("Void")]);
    }

    private static StructType Struct(string name)
    {
        var type = HandBuiltModel.Struct(name);
        type.Assembly = Source;
        return type;
    }

    private static ClassType Class(string name)
    {
        var type = HandBuiltModel.Class(name);
        type.Assembly = Source;
        return type;
    }

    private static EnumType Enum(string name, IMistType underlying)
    {
        var type = HandBuiltModel.Enum(name, underlying);
        type.Assembly = Source;
        return type;
    }

    private void DeclareEquality(ConcreteType owner, IMistType right, IMistType? left = null)
    {
        owner.OperatorsList.Add(new Operator(
            OperatorKind.EqualEqual, built.Type("Boolean"), [new Parameter("left", left ?? owner), new Parameter("right", right)], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = owner,
        });
    }
}