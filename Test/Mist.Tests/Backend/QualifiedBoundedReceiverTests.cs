using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class QualifiedBoundedReceiverTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACallOnAParameterBoundedByTheClassNamesItsQualifiedMember(bool nested)
    {
        var shape = Shape();
        var qualified = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);
        var bound = Bounded("W", shape.Concrete);
        var sink = Local(nested ? Bounded("X", bound) : bound);
        var node = HandBuiltModel.Node();
        var call = new InvocationExpression(node, new MemberAccessExpression(node, sink, "Pick", shape.Integer), [], shape.Integer, shape.Slot, []);
        var group = new FunctionReferenceExpression(node, sink, shape.Slot, new FunctionType([], shape.Integer));
        var diagnostics = new DiagnosticBag();

        Assert.Equal($"sink.{QualifiedCall.HiddenName(qualified)}()", BodyEmitter.Render(call, diagnostics));
        Assert.Equal($"sink.{QualifiedCall.HiddenName(qualified)}", BodyEmitter.Render(group, diagnostics));
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Fact]
    public void APropertyOfAParameterBoundedByTheClassNamesItsQualifiedMember()
    {
        var shape = Shape();
        var slot = new Property("Count", shape.Integer, DeclarationFragments.Public) { DeclaringType = shape.Contract, Getter = new PropertyAccessor() };
        shape.Contract.PropertiesList.Add(slot);
        var qualified = QualifiedFixture.QualifiedProperty(shape.Concrete, shape.OfInt, "Count", shape.Integer);
        var read = new MemberAccessExpression(HandBuiltModel.Node(), Local(Bounded("W", shape.Concrete)), "Count", shape.Integer,
            member: new PropertyResult(slot, shape.OfInt, []));

        Assert.Equal($"sink.{QualifiedCall.HiddenName(qualified)}", BodyEmitter.Render(read, new DiagnosticBag()));
    }

    [Fact]
    public void AParameterAlsoBoundedByTheAbstractDispatchesThroughIt()
    {
        var shape = Shape();
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);
        var child = shape.Fragment.Abstract("IChild");
        child.BaseAbstractTypes.Add(shape.OfInt);

        Assert.Null(QualifiedCall.Name(Bounded("W", shape.Concrete, shape.OfInt), shape.Slot));
        Assert.Null(QualifiedCall.Name(Bounded("W", shape.Concrete, child), shape.Slot));
        Assert.NotNull(QualifiedCall.Name(Bounded("W", shape.Concrete, shape.Fragment.Abstract("IOther")), shape.Slot));
    }

    private static QualifiedFixture Shape()
    {
        var shape = new QualifiedFixture(withDefault: true);
        _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfText);
        return shape;
    }

    private static TypeParameter Bounded(string name, params IMistType[] bounds)
    {
        var parameter = new TypeParameter(name, 0, new Scope(null), null);
        parameter.ConstraintsList.AddRange(bounds.Select(bound => new TypeConstraint(bound)));
        return parameter;
    }

    private static LocalReferenceExpression Local(IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("sink", type));
    }
}