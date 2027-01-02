using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class MethodGroupConversionContractTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SelectedReferencesKeepTheReceiverPathDeclarationCapturesAndClosedSignature(bool defaultClosing)
    {
        var built = new HandBuiltModel();
        var owner = HandBuiltModel.Class("Owner<>");
        var t = new TypeParameter("T", 0, owner.Scope, owner);
        owner.TypeParametersList.Add(t);
        var integer = built.Type("Int32");
        var closed = built.Interner.GetOrCreateConstructedType(owner, [integer]);
        var declaration = new Method("Identity", t, [new Parameter("value", t)], new MemberModifiers()) { DeclaringType = owner };
        var candidate = defaultClosing ? declaration.AtDefaultClosing(closed) : declaration.ForConstraintPath();
        var receiver = HandBuiltModel.Literal(closed);
        var closingCapture = new SlotCapture("closing", integer, integer, HandBuiltModel.Literal(integer, 1), 0);
        var statedCapture = new SlotCapture("stated", integer, integer, HandBuiltModel.Literal(integer, 2), 1);
        IReadOnlyList<ConstructedType> path = [closed];
        var group = new MethodGroupExpression(HandBuiltModel.Node(60), receiver, "Identity", [candidate], null)
        {
            Paths = new Dictionary<Method, IReadOnlyList<ConstructedType>> { [candidate] = path },
            ClosingCaptures = [closingCapture],
            StatedSharedCaptures = [statedCapture],
        };
        var target = new FunctionType([integer], integer);

        var reference = Assert.IsType<FunctionReferenceExpression>(MethodGroupConversion.Convert(group, target, built.Interner));

        Assert.Same(declaration, reference.Method);
        Assert.Same(receiver, reference.Receiver);
        Assert.Same(path, reference.ReceiverPath);
        Assert.Same(group.Node, reference.Node);
        Assert.Same(target, reference.Type);
        Assert.Equal(new[] { closingCapture, statedCapture }, reference.Captures);
        Assert.Same(integer, Assert.Single(reference.ClosedParameterTypes));
        Assert.Same(integer, reference.ClosedReturnType);
        Assert.Same(defaultClosing ? closed : null, reference.DefaultClosing);
    }

    [Theory]
    [InlineData("missing", null)]
    [InlineData("mismatch", "MIST0387")]
    [InlineData("ambiguous", "MIST0389")]
    public void SettlingDistinguishesPriorFailureNoMatchAndAmbiguity(string shape, string? expected)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var method = f.Function("M", integer, integer);
        var rival = f.Function("M", integer, integer);
        var group = new MethodGroupExpression(HandBuiltModel.Node(50), null, "M", shape == "ambiguous" ? [method, rival] : [method], null);
        IMistType? target = shape switch
        {
            "missing" => null,
            "mismatch" => new FunctionType([f.Built.Type("String")], integer),
            _ => new FunctionType([integer], integer),
        };

        var refused = Assert.IsType<ErrorExpression>(MethodGroupConversion.SettleArgument(group, target, f.Builder, null));

        Assert.Same(group.Node, refused.Node);
        var diagnostics = f.Diagnostics.ToImmutableArray();
        if(expected is null)
        {
            Assert.Empty(diagnostics);
        }
        else
        {
            Assert.Equal(expected, Assert.Single(diagnostics).Number.Value);
        }

        Assert.Empty(f.Built.Model.GenericCalls.All());
        Assert.Empty(f.Built.Model.VariadicUses.All());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FixedSignatureWinsAgainstAnInferredPackInEitherOrder(bool reversed)
    {
        var built = new HandBuiltModel();
        var variadic = VariadicMethodGroupClosingTests.Describe(built);
        var integer = built.Type("Int32");
        var fixedMethod = new Method("Describe", integer, [new Parameter("value", integer)], new MemberModifiers { IsStatic = true });
        var group = new MethodGroupExpression(HandBuiltModel.Node(), null, "Describe", reversed ? [variadic, fixedMethod] : [fixedMethod, variadic], null);

        var reference = Assert.IsType<FunctionReferenceExpression>(MethodGroupConversion.Convert(group, new FunctionType([integer], integer), built.Interner));

        Assert.Same(fixedMethod, reference.Method);
    }
}