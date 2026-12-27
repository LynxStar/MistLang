using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// A getter a nested property pattern runs on an owned struct runs on the struct the matched value holds, however wide the type
/// the value is matched from (ownership-v3 Requirements 7.2 and 10.1).
/// </summary>
[Trait("Tier", "2")]
public sealed class NarrowedPropertyPatternEmissionTests
{
    private readonly CheckFragments c = new();
    private readonly Property up;
    private readonly Field edge;

    public NarrowedPropertyPatternEmissionTests()
    {
        var count = OwnedSlotFragments.Hold(c.U.Blade, "Count", Integer);
        var raised = new AssignmentExpression(HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), count), HandBuiltModel.Literal(Integer, 1L), Integer);
        up = new Property("Up", Integer, default)
        {
            DeclaringType = c.U.Blade,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(new ReturnStatement(raised, Integer)) },
        };
        c.U.Blade.PropertiesList.Add(up);
        edge = OwnedSlotFragments.Hold(c.U.Gauge, "Edge", c.U.Blade);
    }

    [Theory]
    [InlineData("class")]
    [InlineData("optional")]
    [InlineData("union")]
    public void AGetterRunsOnTheStructTheMatchedClassHolds(string shape)
    {
        IMistType matched = shape switch
        {
            "class" => c.U.Gauge,
            "optional" => new UnionType([c.U.Gauge, c.U.F.Model.Type("Void")]),
            _ => new UnionType([c.U.Gauge, c.U.Text]),
        };

        var emitted = Emit(matched, Clause(c.U.Gauge, new PropertySubpattern(HandBuiltModel.Node(), edge.Name, Ups(), c.U.Blade, new FieldResult(edge, c.U.Gauge, []))));

        Assert.Matches(@" (__e\d+) && .*\b\1\.Edge\.Up is 1", emitted);
        Assert.DoesNotContain("Edge: {", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AGetterRunsOnTheStructAnOptionalHolds()
    {
        var emitted = Emit(new UnionType([c.U.Blade, c.U.F.Model.Type("Void")]), Ups());

        Assert.Matches(@"MistOwnership\.NarrowedPayload\(in held\)\)*\.Up is 1", emitted);
    }

    [Theory]
    [InlineData("optional", "arms")]
    [InlineData("union", "arms")]
    [InlineData("optional", "alternatives")]
    [InlineData("union", "alternatives")]
    [InlineData("optional", "a test")]
    [InlineData("optional", "members")]
    [InlineData("union", "members")]
    public void AGetterTwoTestsRepeatIsReadOnceWhereTheStructIsHeld(string shape, string form)
    {
        IMistType matched = new UnionType([c.U.Blade, shape == "optional" ? c.U.F.Model.Type("Void") : c.U.Text]);
        Pattern first = Ups(9, shape == "union"), second = Ups(1, shape == "union");
        if(form == "members")
        {
            var slot = OwnedSlotFragments.Hold(c.U.Gauge, "Slot", matched);
            (first, second) = (holding(slot, first), holding(slot, second));
            matched = c.U.Gauge;
        }

        var either = new DisjunctionPattern(HandBuiltModel.Node(), matched, [first, second]);

        var emitted = form == "a test" ? Emit(matched, either) : EmitSwitch(matched, form == "alternatives" ? [either] : [first, second]);

        var reads = Regex.Matches(emitted, @"(__e\d+) \|\| \(\(__e\d+ = (?<read>[^=]*)\.Up\) is var _ && \(\1 = true\)\)");
        Assert.True(reads.Count == 2, emitted);
        _ = Assert.Single(reads.Select(found => found.Value).Distinct());
        Assert.EndsWith(shape == "optional" ? ")" : ".StoredBlade", reads[0].Groups["read"].Value, StringComparison.Ordinal);
        Assert.DoesNotContain("GetValueOrDefault", emitted, StringComparison.Ordinal);

        PropertyPattern holding(Field slot, Pattern part)
        {
            return Clause(c.U.Gauge, new PropertySubpattern(HandBuiltModel.Node(), slot.Name, part, slot.Type, new FieldResult(slot, c.U.Gauge, [])), constituent: false);
        }
    }

    private IMistType Integer => c.U.F.Int32;

    private PropertyPattern Ups(long value = 1, bool constituent = true)
    {
        var equal = new ComparisonPattern(HandBuiltModel.Node(), Integer, ComparisonKind.Equal, HandBuiltModel.Literal(Integer, value));
        return Clause(c.U.Blade, new PropertySubpattern(HandBuiltModel.Node(), up.Name, equal, Integer, new PropertyResult(up, c.U.Blade, [])), constituent);
    }

    private static PropertyPattern Clause(IMistType narrowed, PropertySubpattern part, bool constituent = true)
    {
        return new PropertyPattern(HandBuiltModel.Node(), narrowed, [part], null, new TypeTestPattern(HandBuiltModel.Node(), narrowed, null, constituent ? narrowed : null));
    }

    private string Emit(IMistType matched, Pattern pattern)
    {
        return Emit(matched, held => new IsPatternExpression(HandBuiltModel.Node(), held, pattern, c.U.F.Model.Type("Boolean")));
    }

    private string EmitSwitch(IMistType matched, IEnumerable<Pattern> patterns)
    {
        return Emit(matched, held => new SwitchExpression(HandBuiltModel.Node(), held,
            [.. patterns.Append(new CatchAllPattern(HandBuiltModel.Node(), matched, null)).Select((pattern, i) => new SwitchArm(HandBuiltModel.Node(), pattern, null, HandBuiltModel.Literal(Integer, (long)i)))], Integer));
    }

    private string Emit(IMistType matched, Func<Expression, Expression> tested)
    {
        var held = new LocalVariable("held", matched) { Ownership = OwnershipKind.Owned };
        var test = tested(UsesFragments.Ref(held));
        _ = c.Static("Probe", [], new LocalDeclarationStatement(held, null), CheckFragments.Run(test));
        using var graphs = EmissionFlow.Enter(new FlowGraphs(c.U.F.Model.Model));
        var program = c.Program with { Bodies = [.. c.Program.Bodies, new SourceRoot(up.Getter!.Body!, c.U.Blade, MistAssembly.Synthetic, up)] };
        _ = OwnershipResults.Of(EmissionFlow.Graphs, program, c.U.F.Model.Interner, new CloneDerivation(program.Types), _ => Promise.None);
        BodyEmitter.ResetTemporaries();
        return PropertyPatternEmissionTests.Emit(test);
    }
}