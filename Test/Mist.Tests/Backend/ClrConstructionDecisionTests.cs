using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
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

    [Theory]
    [InlineData(1, false)]
    [InlineData(3, false)]
    [InlineData(7, true)]
    public void AMemberThatNamesHiddenConstructorsMaySkipThem(int members, bool maySkip)
    {
        Assert.Equal(new ClrConstructed(built, maySkip), Assert.Single(ClrConstruction.ByTypeValue([Call(Taking(Attribute(Annotation, members)), Literal())])));
    }

    [Fact]
    public void AConstructorThatKeepsATypeForAMemberReachingUnreferencedCodeConstructsIt()
    {
        var root = HandBuiltModel.Class("Reader");
        var reader = HandBuiltModel.Class("Typed");
        reader.BaseType = root;
        reader.Assembly = new MistAssembly("Probe", MistAssemblyKind.Ambient);
        var constructor = new Constructor("Typed", reader, [new Parameter("type", typeValue, new ParameterModifier())], new MemberModifiers()) { DeclaringType = reader };
        var creation = new NewExpression(HandBuiltModel.Node(), reader, [Literal()], constructor, [], [typeValue]);

        Assert.Empty(ClrConstruction.ByTypeValue([creation]));

        var read = new Method("Read", UnknownType.Instance, [], new MemberModifiers { IsClrProjected = true }) { DeclaringType = root };
        read.AttributesList.Add(Attribute("RequiresUnreferencedCodeAttribute", "reflects"));
        root.MethodsList.Add(read);

        Assert.Equal([new ClrConstructed(built, true)], ClrConstruction.ByTypeValue([creation]));
    }

    [Fact]
    public void ATypeLiteralNamesWhatIsConstructedAndAnyOtherTypeValueStandsForEveryType()
    {
        var method = Taking(Attribute(Annotation, 1));

        Assert.Equal([new ClrConstructed(built, false)], ClrConstruction.ByTypeValue([Call(method, Literal())]));
        Assert.Equal([new ClrConstructed(UnknownType.Instance, false)], ClrConstruction.ByTypeValue([Call(method, new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("t", typeValue)))]));
        Assert.Equal([new ClrConstructed(UnknownType.Instance, false)], ClrConstruction.ByTypeValue([new FunctionReferenceExpression(HandBuiltModel.Node(), null, method, UnknownType.Instance)]));
    }

    [Fact]
    public void AMemberThatReachesUnreferencedCodeConstructsTheTypeItTakes()
    {
        var method = Taking();
        method.AttributesList.Add(Attribute("RequiresUnreferencedCodeAttribute", "reflects"));

        Assert.Equal([new ClrConstructed(built, true)], ClrConstruction.ByTypeValue([Call(method, Literal())]));
    }

    [Fact]
    public void AnAttributeWithNoNameToReadStandsForEveryAnnotation()
    {
        var hidden = new Parameter("type", typeValue, new ParameterModifier()) { ClrHidesAttribute = true };
        var plain = new Parameter("type", typeValue, new ParameterModifier());
        var clr = new MemberModifiers { IsStatic = true, IsClrProjected = true };

        Assert.Equal([new ClrConstructed(built, true)], ClrConstruction.ByTypeValue([Call(new Method("Make", UnknownType.Instance, [hidden], clr), Literal())]));
        Assert.Equal([new ClrConstructed(built, true)], ClrConstruction.ByTypeValue([Call(new Method("Make", UnknownType.Instance, [plain], clr) { ClrHidesAttribute = true }, Literal())]));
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