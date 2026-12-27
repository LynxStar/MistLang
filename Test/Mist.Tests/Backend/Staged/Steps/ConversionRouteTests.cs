using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Steps;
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
using Conversion = Mist.Backends.CSharpTranspiler.Staged.Data.Convert;

namespace Mist.Tests.Backend.Staged.Steps;

[Trait("Tier", "2")]
public sealed class ConversionRouteTests
{
    private readonly HandBuiltModel model = new();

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