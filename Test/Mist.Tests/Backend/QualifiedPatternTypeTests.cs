using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Backend.SizedSequenceTypes;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class QualifiedPatternTypeTests
{
    private static readonly HandBuiltModel Model = new();

    [Fact]
    public void AQualifiedTuple_IsNamedInAPatternAsTheTupleItQualifies()
    {
        var tuple = TupleOf(HandBuiltModel.OwnedClass("Page"), Model.Type("Int32"));
        var borrowed = QualifiedType.Create(tuple, OwnershipKind.Borrowed);

        Assert.Equal("System.ValueTuple<Page, int>", TypeNameEmitter.EmitAsPatternType(tuple));
        Assert.Equal("System.ValueTuple<Page, int>", TypeNameEmitter.EmitAsPatternType(borrowed));
        Assert.Equal("System.ValueTuple<Page, int>", TypeNameEmitter.EmitAsPatternType(QualifiedType.Create(AliasOf("Slot", tuple), OwnershipKind.Borrowed)));
    }

    [Fact]
    public void AQualifiedClass_KeepsItsName()
    {
        Assert.Equal("Page", TypeNameEmitter.EmitAsPatternType(QualifiedType.Create(HandBuiltModel.OwnedClass("Page"), OwnershipKind.Borrowed)));
    }
}