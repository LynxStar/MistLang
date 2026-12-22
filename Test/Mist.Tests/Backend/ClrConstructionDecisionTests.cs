using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// Which types a program hands CLR code as values to construct: the one a type literal names, or any at all when the
/// value was made elsewhere.
/// </summary>
[Trait("Tier", "1")]
public sealed class ClrConstructionDecisionTests
{
    private const string Annotation = "DynamicallyAccessedMembersAttribute";

    private readonly ClassType typeValue = new("Type", "System", null, null, null);
    private readonly ClassType built = HandBuiltModel.Class("Built");

    [Theory]
    [InlineData(1, true)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    [InlineData(-1, true)]
    [InlineData(8, false)]
    [InlineData(512, false)]
    public void OnlyAnAnnotationThatNamesConstructorsConstructs(int members, bool constructs)
    {
        Assert.Equal(constructs, ClrConstruction.NamesConstructors($"System.Diagnostics.CodeAnalysis.{Annotation}", members));
        Assert.False(ClrConstruction.NamesConstructors("System.ObsoleteAttribute", members));
    }

    [Fact]
    public void ATypeLiteralNamesWhatIsConstructedAndAnyOtherTypeValueStandsForEveryType()
    {
        var method = Taking(Attribute(Annotation, 1));

        Assert.Equal([built], ClrConstruction.ByTypeValue([Call(method, Literal())]));
        Assert.Equal([UnknownType.Instance], ClrConstruction.ByTypeValue([Call(method, new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("t", typeValue)))]));
        Assert.Equal([UnknownType.Instance], ClrConstruction.ByTypeValue([new FunctionReferenceExpression(HandBuiltModel.Node(), null, method, UnknownType.Instance)]));
    }

    [Fact]
    public void AMemberThatReachesUnreferencedCodeConstructsTheTypeItTakes()
    {
        var method = Taking();
        method.AttributesList.Add(Attribute("RequiresUnreferencedCodeAttribute", "reflects"));

        Assert.Equal([built], ClrConstruction.ByTypeValue([Call(method, Literal())]));
    }

    [Fact]
    public void AMemberWithoutTheAnnotationOrDeclaredInMistConstructsNothing()
    {
        Assert.Empty(ClrConstruction.ByTypeValue([Call(Taking(), Literal())]));
        Assert.Empty(ClrConstruction.ByTypeValue([Call(Taking(isClr: false, Attribute(Annotation, 1)), Literal())]));
    }

    private Method Taking(params AttributeData[] attributes)
    {
        return Taking(isClr: true, attributes);
    }

    private Method Taking(bool isClr, params AttributeData[] attributes)
    {
        var parameter = new Parameter("type", typeValue, new ParameterModifier());
        parameter.AttributesList.AddRange(attributes);
        return new Method("Make", UnknownType.Instance, [parameter], new MemberModifiers { IsStatic = true, IsClrProjected = isClr });
    }

    private TypeLiteralExpression Literal()
    {
        return new TypeLiteralExpression(HandBuiltModel.Node(), built, typeValue);
    }

    private static InvocationExpression Call(Method method, Expression argument)
    {
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method),
            [argument], UnknownType.Instance, method, null);
    }

    private static AttributeData Attribute(string name, object argument)
    {
        return new AttributeData(new ClassType(name, "System.Diagnostics.CodeAnalysis", null, null, null), [argument], []);
    }
}