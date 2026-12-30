// Tuple deconstruction declarations: where each target's type comes from, and what is refused.
// Asserted on the model because the two Mist forms lower to ONE C# shape, so output cannot
// distinguish a target typed by the element from one C# inferred for itself -- and the difference is
// what makes a target over an unknown element narrowable.

using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class TupleDeconstructionResolutionTests
{
    private readonly BindingFragments f = new();

    public TupleDeconstructionResolutionTests()
    {
        var integer = f.Built.Type("Int32");
        var text = f.Built.Type("String");
        _ = f.Local("pair", f.Built.Interner.GetOrCreateTupleType([integer, text]));
        _ = f.Local("opaque", f.Built.Interner.GetOrCreateTupleType([integer, UnknownType.Instance]));
        var greeter = HandBuiltModel.Class("Greeter");
        greeter.ConstructorsList.Add(new Constructor("Greeter", greeter, [], DeclarationFragments.Public) { DeclaringType = greeter });
        f.Register(greeter);
        _ = f.Local("g", greeter);
    }

    [Fact]
    public void TheVarFormTypesEachTargetByTheElementItReads()
    {
        var targets = TargetsOf("var (n, s) = pair;");

        Assert.Equal(["n", "s"], targets.Select(target => target.Name));
        Assert.Equal(
            ["Standard.Int32", "Standard.String"],
            targets.Select(target => target.Type.FullyQualifiedName));
    }

    [Fact]
    public void TheVarFormOverAnUnknownElement_TypesThatTargetUnknown()
    {
        var targets = TargetsOf("var (n, data) = opaque;");

        Assert.Equal("unknown", targets[1].Type.Name);
        BindsCleanly("var (n, data) = opaque; if (data is string ds) { var probe = ds; }");
    }

    [Fact]
    public void TheTypedFormTypesEachTargetByWhatItDeclares()
    {
        var targets = TargetsOf("(long u, string v) = pair;");

        Assert.Equal(["u", "v"], targets.Select(target => target.Name));
        Assert.Equal("Standard.Int64", targets[0].Type.FullyQualifiedName);
    }

    /// <summary>
    /// A target-typed <c>new()</c> has no type of its own, so the initializer binds ONLY if the DECLARED
    /// targets were assembled into a tuple and pushed as its target type.
    /// </summary>
    [Fact]
    public void TheTypedFormPushesItsDeclaredTargetsOntoTheInitializer()
    {
        var statement = DeconstructionOf("(int a, Greeter b) = (1, new());");
        var literal = Assert.IsType<TupleLiteralExpression>(statement.Initializer);

        Assert.Equal("Probe.Greeter", literal.Elements[1].Type.FullyQualifiedName);
    }

    [Fact]
    public void ATargetCountOtherThanTheSourcesArityIsRefused()
    {
        _ = f.BindStatement("var (n, s, extra) = pair;");

        _ = Assert.Single(f.Errors("MIST0365"));
    }

    /// <summary>
    /// The var form's repetition is <c>*</c> where its typed sibling's is a required second element, so a
    /// ONE-target deconstruction parses. Nothing can satisfy it: a tuple needs two elements, so the arity
    /// it asks for is unreachable rather than merely unmatched.
    /// </summary>
    [Fact]
    public void ASingleTargetVarFormParsesAndIsRefusedOnArity()
    {
        _ = f.BindStatement("var (only) = pair;");

        _ = Assert.Single(f.Errors("MIST0365"));
    }

    [Fact]
    public void ASourceThatIsNotATupleIsRefused()
    {
        _ = f.BindStatement("var (n, s) = g;");

        _ = Assert.Single(f.Errors("MIST0366"));
    }

    [Fact]
    public void EveryTargetIsReadableAfterTheDeclaration()
    {
        BindsCleanly("var (n, s) = pair; var probe = $\"{n}{s}\";");
    }

    private TupleDeconstructionStatement DeconstructionOf(string statement)
    {
        return Assert.IsType<TupleDeconstructionStatement>(f.BindStatement(statement));
    }

    private IReadOnlyList<LocalVariable> TargetsOf(string statement)
    {
        return DeconstructionOf(statement).Targets;
    }

    private void BindsCleanly(string statement)
    {
        _ = f.BindStatements(statement);
        Assert.Empty(f.Errors());
    }
}