using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class SpecializedAccessorTargetTests : IDisposable
{
    private readonly InPlaceUnionCopies copies = new();
    private readonly DiagnosticBag diagnostics = new();
    private readonly UnsafeAccessors accessors;
    private readonly ClassType kin;
    private readonly ClassType box;
    private readonly IDisposable specialization;

    // Holder<T> is emitted per instantiation and holds class Kin { private T held; } and class Box<U> { private T held; private U own; }.
    public SpecializedAccessorTargetTests()
    {
        accessors = new UnsafeAccessors(HandBuiltModel.Class("Copy"), "Out", diagnostics);
        kin = Nested("Kin");
        box = Nested("Box<>");
        var own = DeclarationFragments.Parameter(box, box.Scope, "U");
        InPlaceUnionCopies.AddField(kin, "held", copies.Holder.TypeParametersList[0], Accessibility.Private);
        InPlaceUnionCopies.AddField(box, "held", copies.Holder.TypeParametersList[0], Accessibility.Private);
        InPlaceUnionCopies.AddField(box, "own", own, Accessibility.Private);
        copies.Close(copies.Holder, Integer);
        copies.Close(copies.Holder, Boolean);
        specialization = UnionSpecialization.Enter(copies.Built.Model, diagnostics);
    }

    private ClassType Integer => copies.Built.Type("Int32");

    private ClassType Boolean => copies.Built.Type("Boolean");

    public void Dispose()
    {
        specialization.Dispose();
    }

    [Fact]
    public void AMemberOfATypeNestedInASpecializedGeneric_IsDeclaredOnTheClosedTypeOfEachClosing()
    {
        var names = new[] { Integer, Boolean }.Select(argument => accessors.Field(kin.FieldsList[0], new ConstructedType(kin, [], Around(argument)))).ToList();

        Assert.Empty(accessors.Holders);
        Assert.Equal(
            [
                $"private static extern ref int {names[0]}(Probe.Holder__Standard_Int32.Kin __target);",
                $"private static extern ref bool {names[1]}(Probe.Holder__Standard_Boolean.Kin __target);",
            ],
            accessors.Declarations.Select(declaration => declaration[1]));
        Assert.NotEqual(names[0], names[1]);
    }

    [Fact]
    public void AMemberOfAGenericNestedInASpecializedGeneric_IsHeldOverItsOwnParametersAlone()
    {
        var owner = new ConstructedType(box, [Boolean], Around(Integer));

        Assert.EndsWith("_Access<bool>.__held", accessors.Field(box.FieldsList[0], owner), StringComparison.Ordinal);
        Assert.EndsWith("_Access<bool>.__own", accessors.Field(box.FieldsList[1], owner), StringComparison.Ordinal);

        var holder = Assert.Single(accessors.Holders);
        Assert.Equal(box.TypeParametersList, holder.Parameters);
        Assert.Equal("public static extern ref int __held(Probe.Holder__Standard_Int32.Box<U> __target);", holder.Members[1]);
        Assert.Equal("public static extern ref U __own(Probe.Holder__Standard_Int32.Box<U> __target);", holder.Members[3]);
        Assert.Empty(accessors.Declarations);
    }

    [Theory]
    [InlineData(false, "private static extern ref int ", "Probe.Holder__Standard_Int32.Kin target);")]
    [InlineData(true, "_Access<U>", "public static extern ref int __held(Probe.Holder__Standard_Int32.Box<U> target);")]
    public void ACopyOfATypeNestedInASpecializedGeneric_ReachesItsStorageOnTheClosedType(bool isGeneric, string declared, string target)
    {
        var source = isGeneric ? box : kin;
        var clone = copies.Declare("Mine", null, Accessibility.Public);
        clone.CloneSource = source;
        clone.CloneSourceType = new ConstructedType(source, isGeneric ? [Boolean] : [], Around(Integer));
        var writer = new CSharpWriter();

        CloneCopyEmitter.EmitAccessors(clone, writer, diagnostics);

        Assert.Contains(declared, writer.ToString(), StringComparison.Ordinal);
        Assert.Contains(target, writer.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Holder<", writer.ToString(), StringComparison.Ordinal);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    private ClassType Nested(string name)
    {
        var nested = new ClassType(name, "Probe", copies.Holder.Scope, copies.Holder, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Assembly = copies.Holder.Assembly,
            Modifiers = copies.Holder.Modifiers,
        };
        copies.Holder.NestedTypes.Add(nested);
        _ = copies.Built.Model.RegisterType(nested);
        return nested;
    }

    private ConstructedType Around(IMistType argument)
    {
        return new ConstructedType(copies.Holder, [argument]);
    }
}