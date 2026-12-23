using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class RefStructHoleEmissionTests
{
    private readonly HandBuiltModel model = new();

    private readonly StructType name = new("Name", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsRef = true } };

    [Fact]
    public void BesideAHoleNeedingAProvider_ItsConversionIsWritten()
    {
        _ = HandBuiltModel.Conversion(name, name, model.Type("String"));
        _ = HandBuiltModel.Conversion(name, name, model.Type("Int32"));

        Assert.Equal("System.FormattableString.Invariant($\"{((string)p)}{d}\")", Emit(Read("p", name), Read("d", model.Type("Double"))));
        Assert.Equal("$\"{p}\"", Emit(Read("p", name)));
    }

    [Fact]
    public void BesideAHoleNeedingAProvider_ASpanConversionIsReadIntoAString()
    {
        var span = new StructType("ReadOnlySpan<,>", "Standard", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsRef = true } };
        _ = HandBuiltModel.Conversion(name, name, new ConstructedType(span, [model.Type("Char"), UnknownType.Instance]));

        var emitted = Emit(Read("p", name), Read("d", model.Type("Double")));

        Assert.Contains("{new string(((", emitted, StringComparison.Ordinal);
        Assert.Contains(")p))}{d}", emitted, StringComparison.Ordinal);
    }

    private string Emit(params LocalReferenceExpression[] holes)
    {
        var interpolated = new InterpolatedStringExpression(
            HandBuiltModel.Node(), [.. holes.Select(hole => new InterpolatedStringHole(hole))], model.Type("String"));

        return InterpolationEmitter.Emit(interpolated, hole => ((LocalReferenceExpression)hole).Local.Name);
    }

    private static LocalReferenceExpression Read(string local, IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(local, type));
    }
}