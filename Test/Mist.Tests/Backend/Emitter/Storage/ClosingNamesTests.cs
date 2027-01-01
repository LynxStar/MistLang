using System.Text;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Emitter.Storage;

[Trait("Tier", "1")]
public sealed class ClosingNamesTests
{
    [Fact]
    public void NamedRefinementsAndAliasesProduceTheSameNestedCopyName()
    {
        var box = HandBuiltModel.Class("Box<>");
        var item = HandBuiltModel.Class("Item");
        var alias = new TypeAlias("Alias", "Probe", null, null, new()) { AliasedType = HandBuiltModel.Refined(item, "Checked") };
        var closed = Copy(box, new TupleType([alias, item]));

        var names = new ClosingNames(new ClosedProgram(null, [closed], [], []));

        Assert.Equal("Box_Of_Tuple_Of_Probe_Item_And_Probe_Item", names.Declaration(closed, null).Name);
    }

    [Fact]
    public void ACopyIsIndependentOfEarlierRequests()
    {
        var box = HandBuiltModel.Class("Box<>");
        var number = new StructType("Int32", "Standard", null, null, null);
        var item = Copy(box, number);
        var other = Copy(box, HandBuiltModel.Class("Item"));
        var first = new ClosingNames(new ClosedProgram(null, [item], [], []));
        var second = new ClosingNames(new ClosedProgram(null, [other, item], [], []));

        _ = second.Declaration(other, null);

        Assert.Equal(new CsNamed("Probe", "Box_Of_Int32"), first.Declaration(item, null));
        Assert.Equal(new CsNamed("Probe", "Box_Of_Int32"), second.Declaration(item, null));
    }

    [Fact]
    public void ADeclaredNameWinsEvenWhenTheCopyIsReachedFirst()
    {
        var box = HandBuiltModel.Class("Box<>");
        var item = Copy(box, new StructType("Int32", "Standard", null, null, null));
        var user = HandBuiltModel.Class("Box_Of_Int32");
        var original = new ClosedType(user, user, new MemberTable(user, null, [], [], [], []), [], []);
        var names = new ClosingNames(new ClosedProgram(null, [item, original], [], []));

        var copy = names.Declaration(item, null);

        Assert.Matches("^Box_Of_Int32_[A-F0-9]{16}$", copy.Name);
        Assert.Equal("Box_Of_Int32", names.Declaration(original, null).Name);
    }

    [Fact]
    public void StructuralArgumentsPreserveTheirShapeAndOwnership()
    {
        var number = new StructType("Int32", "Standard", null, null, null);
        var text = new ClassType("String", "Standard", null, null, null);
        var unit = new StructType("Void", "Standard", null, null, null);
        var pair = new TupleType([new UnionType([number, text]), new UnionType([text, unit])]);
        var callback = new FunctionType([pair], new QualifiedType(text, OwnershipKind.Borrowed));
        var item = Copy(HandBuiltModel.Class("Box<>"), callback);
        var names = new ClosingNames(new ClosedProgram(null, [item], [], []));

        Assert.Equal("Box_Of_Func_Of_Tuple_Of_Union_Int32_Or_String_And_Optional_String_To_Borrowed_String", names.Declaration(item, null).Name);
    }

    [Fact]
    public void ALongNameKeepsItsPrefixAndDistinguishesTheTruncatedArguments()
    {
        var first = new ClosingNames(new ClosedProgram(null, [], [], []));
        var second = new ClosingNames(new ClosedProgram(null, [], [], []));
        var prefix = "Box_Of_" + new string('X', 160);

        var name = first.Claim("Probe", prefix + "A").Name;

        Assert.Equal(160, Encoding.UTF8.GetByteCount(name));
        Assert.StartsWith("Box_Of_", name);
        Assert.NotEqual(name, second.Claim("Probe", prefix + "B").Name);
        Assert.Equal(name, second.Claim("Probe", prefix + "A").Name);
    }

    private static ClosedType Copy(ClassType owner, IMistType argument)
    {
        var type = new ConstructedType(owner, [argument]);
        return new ClosedType(type, owner, new MemberTable(type, null, [], [], [], []), [], []);
    }
}