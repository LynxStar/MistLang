using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "3")]
public sealed class SlotArgumentBindingTests : ProgramModelProbe
{
    public SlotArgumentBindingTests()
        : base("MistSlotArguments_")
    {
    }

    protected override string Fixtures { get; } = "";

    protected override string Preamble { get; } = "";

    [Fact]
    public void ACaptureIsNamedByItsWholeSizeExpressionAndNoCommonTypeNamesItAsWritten()
    {
        var model = StandardModelProbe.Build(
            """
            ZeroOrPositiveInt n = 4;
            ZeroOrPositiveInt m = 5;
            int[] source = [1, 2];
            var read = new int[source.Length];
            var called = new int[Sizes.Next()];
            var stack = stackalloc int[source.Length];
            var a = new int[n];
            var c = new int[m];
            var jag = [a, c];
            var picked = n switch { 1 => a, _ => c };
            """,
            out var diagnostics,
            extraTypes: """
            public class Sizes
            {
                public static ZeroOrPositiveInt Next()
                {
                    return 3;
                }
            }
            """);
        var statements = Assert.IsType<ClassType>(model.TypesByFQN["Probe.Probe"]).MethodsList.Single(method => method.Name == "Run").Body!
            .Statements.OfType<LocalDeclarationStatement>().ToList();

        Assert.Equal("int[source.Length]", TypeDisplay.Mist(statements[3].Local.Type));
        Assert.Equal("int[Sizes.Next()]", TypeDisplay.Mist(statements[4].Local.Type));
        Assert.Equal("source.Length", Assert.Single(Assert.IsType<StackallocExpression>(statements[5].Initializer).Captures).Name);
        Assert.Contains("('int[n]' and 'int[m]')", Assert.Single(Errors(diagnostics, "MIST0376")).Message, StringComparison.Ordinal);
        Assert.Contains("('int[n]' and 'int[m]')", Assert.Single(Errors(diagnostics, "MIST0347")).Message, StringComparison.Ordinal);
    }
}

[Trait("Tier", "2")]
public sealed class SlotArgumentFragmentBindingTests
{
    private readonly RuntimeSlotFragments fixture = new();

    [Fact]
    public void ANameIsAValueInADependentSlotAndATypeInATypeSlot()
    {
        var width = fixture.Class("Width");
        var tagged = fixture.Class("Tagged<,>");
        _ = DeclarationFragments.Parameter(tagged, tagged.Scope, "T");
        _ = fixture.Slot(tagged, "Capacity");
        var probe = fixture.Class("Probe");
        probe.FieldsList.Add(new Field("Width", fixture.Int, OwnershipKind.Unrestricted,
            new MemberModifiers { IsStatic = true })
        {
            DeclaringType = probe,
        });

        var declaration = Assert.IsType<LocalDeclarationStatement>(Assert.Single(fixture.BindInStaticMember(
            probe, "Tagged<Width, Width> tagged = new Tagged<Width, Width>();").Statements));
        var written = Assert.IsType<ConstructedType>(declaration.Local.Type);
        var created = Assert.IsType<NewExpression>(declaration.Initializer);

        Assert.Same(width, written.TypeArguments[0]);
        var slot = Assert.IsType<CapturedValue>(written.TypeArguments[1]);
        Assert.Same(slot.Capture, Assert.Single(declaration.Captures));
        Assert.Equal("Width", Assert.IsType<FieldReferenceExpression>(slot.Capture.Initializer).Field.Name);
        Assert.True(slot.Capture.IsReadonly);
        Assert.Same(Assert.Single(created.Captures).Value, Assert.IsType<ConstructedType>(created.Type).TypeArguments[1]);
        Assert.NotSame(slot, created.Captures[0].Value);
    }

    [Fact]
    public void AValuesNameInAFieldTypesSlotIsRefused()
    {
        _ = fixture.Class("Width");
        var tagged = fixture.Class("Tagged<,>");
        _ = DeclarationFragments.Parameter(tagged, tagged.Scope, "T");
        _ = fixture.Slot(tagged, "Capacity");

        _ = fixture.Binding.BuildClass("Holder", "public class Holder { int n; Tagged<Width, n> held; }");

        Assert.Contains("cannot name the value 'n'", Assert.Single(fixture.Binding.Errors("MIST0487")).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ACreationSizedByAValueAndTheVarDeclaredFromItHoldTheCapture()
    {
        var (_, domain) = fixture.Array();
        _ = fixture.Binding.Local("n", domain);
        var statements = fixture.Binding.BindStatements("""
            var a = new int[n];
            var f = (int k) => new int[n];
            """).Statements.Cast<LocalDeclarationStatement>().ToList();
        var creation = Assert.IsType<ArrayCreationExpression>(statements[0].Initializer);
        var length = Assert.Single(creation.Captures);
        var lambda = Assert.IsAssignableFrom<IFunctionType>(statements[1].Local.Type);

        Assert.Empty(fixture.Binding.Errors());
        Assert.Same(creation.Size, length.Initializer);
        Assert.Same(length.Value, Assert.IsType<ConstructedType>(creation.Type).TypeArguments[1]);
        Assert.Same(creation.Type, statements[0].Local.Type);
        Assert.Equal("int[n]", TypeDisplay.Mist(statements[0].Local.Type));
        Assert.Equal("int[ZeroOrPositiveInt]", TypeDisplay.Mist(lambda.ReturnType));
        _ = Assert.IsType<RefinementArgument>(Assert.IsType<ConstructedType>(lambda.ReturnType).TypeArguments[1]);
    }

    [Fact]
    public void AnInferredParameterOverAnUnknownLengthReadsTheArgumentsSlotIntoACaptureOnTheCall()
    {
        var (array, domain) = fixture.Array();
        var unsized = fixture.Close(array, fixture.Int, new UnknownValueType(fixture.Int));
        _ = fixture.Binding.Local("a", unsized);
        var api = fixture.Class("Api");
        var len = RuntimeSlotFragments.Method(api, "Len", true, fixture.Int);
        var n = fixture.MethodSlot(len, domain);
        len.ParametersList.Add(new Parameter("a", fixture.Close(array, fixture.Int, n)));
        _ = RuntimeSlotFragments.Method(api, "Make", true, unsized);

        var call = Assert.IsType<InvocationExpression>(fixture.Binding.BindPostfix("Api.Len(a)"));
        var capture = Assert.Single(call.Captures);
        var read = Assert.IsType<MemberAccessExpression>(capture.Initializer);
        var made = Assert.Single(Assert.IsType<InvocationExpression>(fixture.Binding.BindPostfix("Api.Len(Api.Make())")).Captures);

        Assert.Empty(fixture.Binding.Errors());
        Assert.Equal("a.Length", capture.Name);
        Assert.Equal("a", Assert.IsType<LocalReferenceExpression>(read.Receiver).Local.Name);
        Assert.Equal("Length", Assert.IsType<TypeParameter>(Assert.IsType<TypeResult>(read.Member).Type).Name);
        Assert.Equal("Standard.ZeroOrPositiveInt", read.Type.FullyQualifiedName);
        Assert.Equal("ZeroOrPositiveInt", TypeDisplay.Mist(read.Type));
        Assert.Same(capture.Value, Assert.IsType<ConstructedType>(call.ParameterTypes![0]).TypeArguments[1]);
        Assert.Equal("Api.Make().Length", made.Name);
        _ = Assert.IsType<InvocationExpression>(Assert.IsType<MemberAccessExpression>(made.Initializer).Receiver);
    }
}