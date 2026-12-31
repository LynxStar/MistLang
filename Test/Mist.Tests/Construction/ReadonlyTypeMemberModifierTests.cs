using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class ReadonlyTypeMemberModifierTests
{
    [Theory]
    [InlineData("class", true)]
    [InlineData("struct", true)]
    [InlineData("class", false)]
    public void APropertyRecordsTheReadonlyOfItsDeclaringType(string kind, bool readonlyType)
    {
        var type = kind == "class" ? HandBuiltModel.Class("Money") : (MemberType)HandBuiltModel.Struct("Money");
        type.Modifiers = new MemberModifiers { IsReadonly = readonlyType };
        var node = (BlockPropertyPropertyDeclarationNode)ParsedSyntax.Parse("public Int32 Value { get; }", MistParser.WithPositions.ParsePropertyDeclaration);
        var diagnostics = new DiagnosticBag();

        var modifiers = ModifierBuilder.ForMember(node, diagnostics, type);

        Assert.Equal(readonlyType, modifiers.IsReadonly);
        Assert.Empty(diagnostics.ToImmutableArray());
    }
}