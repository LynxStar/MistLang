using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ConvertedReceiverEmissionTests
{
    private readonly HandBuiltModel model = new();

    [Theory]
    [InlineData("Byte", "((int)n).Twice()")]
    [InlineData("Int32", "n.Twice()")]
    public void ACallWritesTheConversionOnItsReceiver(string given, string expected)
    {
        Assert.Equal(expected, Render(Call(Local(model.Type(given)), isConditional: false)));
    }

    [Theory]
    [InlineData("Byte", true)]
    [InlineData("Int32", false)]
    public void AConditionalCallThatConvertsItsReceiverIsWrittenAsABranch(string given, bool branches)
    {
        var optional = model.Interner.GetOrCreateUnionType([model.Type(given), model.Type("Void")]);

        Assert.Equal(branches, BodyEmitter.NeedsConditionalBranch(Call(Local(optional), isConditional: true)));
    }

    [Fact]
    public void AMethodGroupConvertsTheCapturedReceiver()
    {
        var twice = Twice();
        var group = new FunctionReferenceExpression(HandBuiltModel.Node(), Local(model.Type("Byte")), twice, new FunctionType([], twice.ReturnType));

        Assert.True(RespelledGroups.Applies(group));
        Assert.Equal("((System.Func<byte, System.Func<int>>)(__receiver => () => ((int)__receiver).Twice()))(n)", Render(group));
    }

    [Theory]
    [InlineData(true, "((int)view.Count).Twice((int)(view.Count))")]
    [InlineData(false, "view.Count.Twice(view.Count)")]
    public void AReceiverAndAnArgumentReadFromADynamicValueAreCastBecauseCSharpBindsNoExtensionAtRunTime(bool unknown, string expected)
    {
        var box = HandBuiltModel.Class("Box<>");
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));
        var integer = model.Type("Int32");
        var view = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("view", new ConstructedType(box, [unknown ? UnknownType.Instance : integer])));
        var count = new MemberAccessExpression(HandBuiltModel.Node(), view, "Count", integer);
        var twice = Twice();
        twice.ParametersList.Add(new Parameter("by", integer));
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), count, twice.Name, integer);

        Assert.Equal(expected, Render(new InvocationExpression(HandBuiltModel.Node(), callee, [count], integer, twice, [integer])));
    }

    [Theory]
    [InlineData("int", true)]
    [InlineData("optional int", true)]
    [InlineData("open T", true)]
    [InlineData("T closed at int", true)]
    [InlineData("T closed at a class", false)]
    [InlineData("open T of a class", false)]
    [InlineData("class", false)]
    public void AMethodGroupIsWrittenAsALambdaWhereTheExtensionTakesAValue(string shape, bool respelled)
    {
        var integer = model.Type("Int32");
        var text = HandBuiltModel.Class("Text");
        var declared = new TypeParameter("T", 0, new Scope(null), null);
        var open = new TypeParameter("U", 0, new Scope(null), null);
        if(shape == "open T of a class")
        {
            open.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Class));
        }

        var given = shape switch
        {
            "int" or "T closed at int" => integer,
            "optional int" => model.Interner.GetOrCreateUnionType([integer, model.Type("Void")]),
            "open T" or "open T of a class" => open,
            _ => text,
        };
        var generic = shape.Contains('T');
        var block = new ExtensionBlock("x", "Probe", new Scope(null), null) { ResolvedReceiverType = generic ? declared : given };
        var method = new Method("Twice", integer, [], new MemberModifiers { IsClrProjected = true })
        {
            ClrReceiver = new ParameterModifier(false, false, OwnershipKind.Unrestricted),
            ProjectedBlock = block,
            BlockClosing = generic ? TypeSubstitution.ForParameters([declared], [given]) : TypeSubstitution.Empty,
        };

        Assert.Equal(respelled, RespelledGroups.Applies(
            new FunctionReferenceExpression(HandBuiltModel.Node(), Local(given), method, new FunctionType([], integer))));
    }

    [Fact]
    public void AMethodGroupOverAValueCapturesItWhereTheGroupIsFormed()
    {
        var twice = Twice();
        var group = new FunctionReferenceExpression(HandBuiltModel.Node(), Local(twice.ReturnType), twice, new FunctionType([], twice.ReturnType));

        Assert.Equal("((System.Func<int, System.Func<int>>)(__receiver => () => __receiver.Twice()))(n)", Render(group));
    }

    private InvocationExpression Call(Expression receiver, bool isConditional)
    {
        var twice = Twice();
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, twice.Name, twice.ReturnType, isConditional: isConditional);
        return new InvocationExpression(HandBuiltModel.Node(), callee, [], twice.ReturnType, twice, []);
    }

    private Method Twice()
    {
        var integer = model.Type("Int32");
        return new Method("Twice", integer, [], new MemberModifiers { IsClrProjected = true })
        {
            ClrReceiver = new ParameterModifier(false, false, OwnershipKind.Unrestricted),
            ProjectedBlock = new ExtensionBlock("x", "Probe", new Scope(null), null) { ResolvedReceiverType = integer },
        };
    }

    private static LocalReferenceExpression Local(IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("n", type));
    }

    private static string Render(Expression expression)
    {
        var diagnostics = new DiagnosticBag();
        var rendered = BodyEmitter.Render(expression, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return rendered;
    }
}