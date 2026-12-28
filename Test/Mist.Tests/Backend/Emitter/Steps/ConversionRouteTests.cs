using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Steps;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Conversion = Mist.Backends.CSharpTranspiler.Emitter.Data.Convert;

namespace Mist.Tests.Backend.Emitter.Steps;

[Trait("Tier", "2")]
public sealed class ConversionRouteTests
{
    private readonly HandBuiltModel model = new();

    [Fact]
    public void AStaticMethodValueKeepsTheWrittenGenericOwner()
    {
        var integer = model.Type("Int32");
        var owner = HandBuiltModel.Class("Source<>");
        var element = new TypeParameter("T", 0, new(null), owner);
        owner.TypeParametersList.Add(element);
        var closing = new ConstructedType(owner, [integer]);
        var target = new Method("Read", element, [], new MemberModifiers { IsStatic = true }) { DeclaringType = owner };
        var type = new FunctionType([], integer);
        var receiver = new TypeReferenceExpression(HandBuiltModel.Node(), closing);
        var reference = new FunctionReferenceExpression(HandBuiltModel.Node(), receiver, target, type);
        var method = new Method("Make", type, [], new MemberModifiers { IsStatic = true }) { DeclaringType = HandBuiltModel.Class("Holder") };
        var body = HandBuiltModel.Block(new ReturnStatement(reference, type));
        var request = TestRequests.Create(method, body, TypeSubstitution.Empty, LifetimePlan.Empty, new CloneDerivation([]),
            model.Type("Boolean"), integer);

        var lowered = BodyLowering.Lower(request);

        Assert.Same(closing, Assert.Single(lowered.References.Calls).Owner);
    }

    [Fact]
    public void ALocalFunctionValueForwardsToItsOwnDeclarationInsideTheDelegate()
    {
        var integer = model.Type("Int32");
        var parameter = new Parameter("n", integer);
        var local = new Method("Read", integer, [parameter], default)
        {
            Body = HandBuiltModel.Block(new ReturnStatement(new LocalReferenceExpression(HandBuiltModel.Node(),
                new LocalVariable("n", integer) { Parameter = parameter }), integer)),
        };
        var type = new FunctionType([integer], integer);
        var reference = new FunctionReferenceExpression(HandBuiltModel.Node(), null, local, type);
        var method = new Method("Make", type, [], new MemberModifiers { IsStatic = true }) { DeclaringType = HandBuiltModel.Class("Holder") };
        var body = HandBuiltModel.Block(new ReturnStatement(reference, type));
        var request = TestRequests.Create(method, body, TypeSubstitution.Empty, LifetimePlan.Empty, new CloneDerivation([]),
            model.Type("Boolean"), integer);

        var steps = BodyLowering.Lower(request).Block.Statements;

        var made = Assert.IsType<MakeFunction>(Assert.Single(steps.OfType<Declare>()).Initial);
        Assert.Same(reference, made.Function.Origin);
        var call = Assert.IsType<Invoke>(Assert.Single(made.Function.Block.Statements.OfType<Declare>()).Initial);
        Assert.True(call.Function is Constant { Kind: ConstantKind.LocalFunction, Value: LoweredLocal name } && name.Origin == local);
        Assert.Same(Assert.Single(made.Function.Parameters), Assert.IsType<LocalValue>(Assert.Single(call.Arguments).Value).Local);
    }

    [Fact]
    public void WideningAnOptionalReadsAndConvertsOnlyInThePresentArm()
    {
        var unit = model.Type("Void");
        var body = Lower(new UnionType([model.Type("Int32"), unit]), new UnionType([model.Type("Int64"), unit]));

        var branch = Assert.Single(body.Statements.OfType<Branch>());
        Assert.Null(branch.Otherwise);
        Assert.Empty(body.Statements.OfType<Declare>().Select(step => step.Initial).OfType<Conversion>());
        Assert.Equal([ConvertKind.Unwrap, ConvertKind.Widen, ConvertKind.Present],
            branch.Then.Statements.OfType<Declare>().Select(step => step.Initial).OfType<Conversion>().Select(step => step.Kind));
    }

    [Fact]
    public void TupleElementsAreConvertedInOrderBeforeWrappingTheTuple()
    {
        var source = new TupleType([model.Type("Int32"), HandBuiltModel.Class("Item")]);
        var target = new TupleType([model.Type("Int64"), UnknownType.Instance]);
        var body = Lower(source, new UnionType([target, model.Type("Void")]));

        var steps = body.Statements.OfType<Declare>().Select(step => step.Initial).ToList();
        Assert.Equal([ConvertKind.Widen, ConvertKind.Upcast, ConvertKind.Present], steps.OfType<Conversion>().Select(step => step.Kind));
        Assert.True(steps is [.., Construct, Conversion { Kind: ConvertKind.Present }]);
    }

    private LoweredBlock Lower(IMistType input, IMistType output)
    {
        var parameter = new Parameter("item", input);
        var read = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("item", input) { Parameter = parameter });
        var method = new Method("Pass", output, [parameter], new MemberModifiers { IsStatic = true }) { DeclaringType = HandBuiltModel.Class("Holder") };
        var body = HandBuiltModel.Block(new ReturnStatement(read, output));
        var request = TestRequests.Create(method, body, TypeSubstitution.Empty, LifetimePlan.Empty, new CloneDerivation([]),
            model.Type("Boolean"), model.Type("Int32"));
        return BodyLowering.Lower(request).Block;
    }
}