using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed partial class PartlyUnknownClosingEmissionTests
{
    [Theory]
    [InlineData(ByRefDirection.Ref, "Lend(ref t)")]
    [InlineData(ByRefDirection.Out, "Lend(out t)")]
    public void AStructBindingLentWholeKeepsItsNominalBaseStorage(ByRefDirection direction, string invocation)
    {
        var unknown = slots.Closed(tag, UnknownType.Instance);
        var t = new LocalVariable("t", unknown);
        var binding = Read(t);
        var test = new TypeTestPattern(HandBuiltModel.Node(), unknown, t);
        var match = new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(UnknownType.Instance, "x"), test, slots.Refinements.Bool);
        var parameter = new Parameter("slot", unknown, new ParameterModifier(false, true, OwnershipKind.Unrestricted, direction));
        var method = new Method("Lend", slots.Int, [parameter], new MemberModifiers { IsClrProjected = direction == ByRefDirection.Out });
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), [binding], slots.Int, method, [unknown]);
        var built = slots.Refinements.Built;
        built.Model.AddSelfAssembly("Probe").CompilationUnits.Add(new CompilationUnit
        {
            SourcePath = "hand-built.mist",
            HasTopLevelStatements = true,
            TopLevelMethod = new Method("Run", slots.Int, [], default)
            {
                Body = HandBuiltModel.Block(new ExpressionStatement(match), new ExpressionStatement(call)),
            },
        });
        using var routes = Routed([], []);
        using var bases = SlotBases.Enter(built.Model);

        Assert.Equal("x is object and Probe.Tagǀ1ǀAny and Probe.Tagǀ1ǀAny { ǀCopy: var t }", PropertyPatternEmissionTests.Emit(match));
        Assert.Equal(invocation, Emitted(call));
        Assert.Equal("t.ǀCopy", Lent(binding, ByRefDirection.None));
    }

    [Fact]
    public void ARefLocalAliasesThePatternBindingStorage()
    {
        var unknown = slots.Closed(tag, UnknownType.Instance);
        var binding = new LocalVariable("t", unknown);
        var alias = new LocalVariable("alias", unknown) { IsRef = true };
        using var routes = Routed([], []);
        using var bases = SlotBases.Enter([tag], [], copied: [binding]);

        Assert.Equal("ref Probe.Tagǀ1ǀAny alias = ref t;\n", Emitted(new LocalDeclarationStatement(alias, Read(binding))));
    }
}