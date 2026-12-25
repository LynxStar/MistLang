using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class CoincidingConversionEmissionTests
{
    private readonly HandBuiltModel model = new();

    private readonly ClassType held = HandBuiltModel.Class("GenOpt<>");

    private readonly CastOperator toHeld;

    private readonly CastOperator toText;

    public CoincidingConversionEmissionTests()
    {
        var parameter = new TypeParameter("T", 0, held.Scope, held);
        held.TypeParametersList.Add(parameter);
        var open = model.Interner.GetOrCreateConstructedType(held, [parameter]);
        toHeld = HandBuiltModel.Conversion(held, open, parameter);
        toText = HandBuiltModel.Conversion(held, open, Optional("String"));
    }

    [Fact]
    public void AClosingGivingTwoConversionsOneSignature_CallsTheSelectedOnesMethod()
    {
        Assert.Equal("Probe.GenOpt<string>.__mistConversion0(g)", Emit("String", model.Type("String")));
        Assert.Equal("Probe.GenOpt<string>.__mistConversion1(g)", Emit("String", Optional("String")));
    }

    [Fact]
    public void AClosingKeepingThemApart_UsesTheOperator()
    {
        Assert.Equal("((int)(g))", Emit("Int32", model.Type("Int32")));
    }

    [Fact]
    public void OnlyConversionsAClosingCanMakeAlike_GetAMethod()
    {
        var pair = HandBuiltModel.Class("Pair");
        var toNumber = HandBuiltModel.Conversion(pair, pair, model.Type("Int32"));
        _ = HandBuiltModel.Conversion(pair, pair, model.Type("String"));
        var box = HandBuiltModel.Class("Box<>");
        var parameter = new TypeParameter("T", 0, box.Scope, box);
        box.TypeParametersList.Add(parameter);
        var into = HandBuiltModel.Conversion(box, parameter, model.Interner.GetOrCreateConstructedType(box, [parameter]));

        Assert.True(CoincidingConversions.MayCoincide(toHeld));
        Assert.True(CoincidingConversions.MayCoincide(toText));
        Assert.False(CoincidingConversions.MayCoincide(toNumber));
        Assert.False(CoincidingConversions.MayCoincide(into));
    }

    private string Emit(string argument, IMistType target)
    {
        var closed = model.Interner.GetOrCreateConstructedType(held, [model.Type(argument)]);
        var value = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("g", closed));

        return BodyEmitter.Render(
            new ImplicitConversionExpression(value.Node, value, target, CastOperatorSelection.Implicit(closed, target, model.Interner)), new DiagnosticBag());
    }

    private IMistType Optional(string name)
    {
        return model.Interner.GetOrCreateUnionType([model.Type(name), model.Type("Void")]);
    }
}