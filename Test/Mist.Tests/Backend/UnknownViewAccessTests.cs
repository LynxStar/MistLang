using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed class UnknownViewAccessTests
{
    private readonly InPlaceUnionCopies program = new();

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(Accessibility.Private, "internal class Hid")]
    [InlineData(Accessibility.Protected, "protected internal class Hid")]
    public void ANestedTypeThatClosesAViewedClassIsDeclaredWhereTheRuntimeBinderCanNameIt(Accessibility access, string expected)
    {
        var hidden = program.Declare("Hid", program.Outer, access);
        var box = Box();
        program.Close(box, hidden);
        program.Close(box, UnknownType.Instance);

        Assert.Contains(expected, Emit(hidden), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ATypeTheWidenedOneExposesIsWidenedWithIt()
    {
        var hidden = program.Declare("Hid", program.Outer, Accessibility.Private);
        var exposed = program.Declare("Exposed", program.Outer, Accessibility.Private);
        InPlaceUnionCopies.AddField(hidden, "Value", exposed, Accessibility.Public);
        var box = Box();
        program.Close(box, hidden);
        program.Close(box, UnknownType.Instance);

        Assert.Contains("internal class Exposed", Emit(exposed), StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ANestedTypeKeepsItsAccessibilityWithoutAViewOrAClosingThatNamesIt(bool closed, bool viewed)
    {
        var hidden = program.Declare("Hid", program.Outer, Accessibility.Private);
        var box = Box();
        program.Close(box, closed ? hidden : program.Built.Type("Int32"));
        if(viewed)
        {
            program.Close(box, UnknownType.Instance);
        }

        Assert.Contains("private class Hid", Emit(hidden), StringComparison.Ordinal);
    }

    private ClassType Box()
    {
        var box = program.Declare("Box", null, Accessibility.Public);
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));
        return box;
    }

    private string Emit(MemberType type)
    {
        var writer = new CSharpWriter();
        var anyEmitted = false;
        using var access = UnknownViewAccess.Enter(program.Built.Model);
        TypeEmitter.Emit(type, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, new DiagnosticBag(), ref anyEmitted);
        return writer.ToString();
    }
}