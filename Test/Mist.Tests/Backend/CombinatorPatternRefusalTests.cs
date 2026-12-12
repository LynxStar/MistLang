using System.Collections.Immutable;
using Mist.Backends.Contracts;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.Driver.Contracts;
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

using CompilationUnit = Mist.ProgramModel.Model.CompilationUnit;

namespace Mist.Tests.Backend;

/// <summary>
/// The models are the ones <c>d is Direction.North or Direction.South</c>, <c>d is not Direction.North</c>,
/// <c>d is Direction.South and var x</c>, <c>u is { X: 1 } or string</c> and <c>u is not { X: 1 }</c> bind to, each of
/// which the CLI refuses from source. The combinator, the refused operand and anything inside it sit at different
/// offsets, so a refusal reported at the wrong node lands at the wrong offset.
/// </summary>
public sealed class CombinatorPatternRefusalTests : IDisposable
{
    private const int CombinatorOffset = 10;
    private const int FirstOperandOffset = 20;
    private const int SecondOperandOffset = 30;
    private const int MemberOffset = 40;

    private const string UnknownPropertyRefusal =
        "A property pattern on an 'unknown' value cannot be combined with 'or' or 'not' yet, "
        + "because its members are read through a binding of the value that neither establishes.";

    private readonly string outputDir = Path.Combine(Path.GetTempPath(), "mist-combinator-refusal-" + Guid.NewGuid().ToString("N"));
    private readonly HandBuiltModel built = new();
    private readonly DiagnosticBag diagnostics = new(PipelineStage.Backend);
    private readonly EnumType direction;

    public CombinatorPatternRefusalTests()
    {
        direction = new EnumType("Direction", "Probe", null, null, null) { UnderlyingType = built.Type("Int32"), Assembly = new MistAssembly("Probe", MistAssemblyKind.Self) };
        direction.MembersList.Add(new EnumMember("North", true, HandBuiltModel.Literal(built.Type("Int32"), 0L)));
        direction.MembersList.Add(new EnumMember("South", true, HandBuiltModel.Literal(built.Type("Int32"), 1L)));
    }

    public void Dispose()
    {
        if(Directory.Exists(outputDir))
        {
            Directory.Delete(outputDir, recursive: true);
        }
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("and")]
    [InlineData("or")]
    [InlineData("not")]
    public void AnEnumVariantUnderACombinator_IsAnErrorAtTheVariantNamingIt(string combinator)
    {
        var expected = combinator switch
        {
            "and" => new[] { ("South", FirstOperandOffset) },
            "or" => [("North", FirstOperandOffset), ("South", SecondOperandOffset)],
            _ => [("North", FirstOperandOffset)],
        };
        Pattern pattern = combinator switch
        {
            "and" => new ConjunctionPattern(HandBuiltModel.Node(CombinatorOffset, "Program.mist"), direction,
                [Variant("South", FirstOperandOffset), new CatchAllPattern(HandBuiltModel.Node(SecondOperandOffset, "Program.mist"), direction, new LocalVariable("x", direction))]),
            "or" => new DisjunctionPattern(HandBuiltModel.Node(CombinatorOffset, "Program.mist"), direction,
                [Variant("North", FirstOperandOffset), Variant("South", SecondOperandOffset)]),
            _ => new NegatedPattern(HandBuiltModel.Node(CombinatorOffset, "Program.mist"), direction, Variant("North", FirstOperandOffset)),
        };
        var writer = new CSharpWriter();

        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitExpression(Is(Reference("d", direction), pattern), writer, diagnostics);

        var refusals = diagnostics.ToImmutableArray();
        Assert.Equal(expected.Length, refusals.Length);
        foreach(var (refusal, (variant, offset)) in refusals.Zip(expected))
        {
            Assert.Equal("MIST0011", refusal.Number.Value);
            Assert.Equal(DiagnosticSeverity.Error, refusal.Severity);
            var at = Assert.IsType<SourceRange>(refusal.Location);
            Assert.Equal(("Program.mist", offset), (at.Path, at.Offset));
            Assert.Equal($"Direction.{variant}", Assert.IsType<SymbolValue>(Assert.Single(refusal.Arguments)).Spelling);
            Assert.Equal(
                $"The enum variant 'Direction.{variant}' cannot be combined with 'and', 'or' or 'not' yet, "
                + "because matching one is an equality comparison rather than a C# pattern.",
                refusal.Message);
        }

        Assert.DoesNotContain("== Probe.Direction", writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void AnUnknownPropertyPatternUnderNotOrOr_IsAnErrorAtThePropertyPattern(bool disjunction)
    {
        var members = Members(FirstOperandOffset);
        Pattern pattern = disjunction
            ? new DisjunctionPattern(HandBuiltModel.Node(CombinatorOffset, "Program.mist"), UnknownType.Instance,
                [members, new TypeTestPattern(HandBuiltModel.Node(SecondOperandOffset, "Program.mist"), built.Type("String"), null)])
            : new NegatedPattern(HandBuiltModel.Node(CombinatorOffset, "Program.mist"), UnknownType.Instance, members);

        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitExpression(Is(Reference("u", UnknownType.Instance), pattern), new CSharpWriter(), diagnostics);

        var refusal = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal("MIST0012", refusal.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, refusal.Severity);
        var at = Assert.IsType<SourceRange>(refusal.Location);
        Assert.Equal(("Program.mist", FirstOperandOffset), (at.Path, at.Offset));
        Assert.Empty(refusal.Arguments);
        Assert.Equal(UnknownPropertyRefusal, refusal.Message);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnUnknownPropertyPatternUnderAConjunction_IsReadThroughTheBindingItEstablishes()
    {
        var pattern = new ConjunctionPattern(HandBuiltModel.Node(CombinatorOffset, "Program.mist"), UnknownType.Instance,
        [
            Members(FirstOperandOffset),
            new NegatedPattern(HandBuiltModel.Node(SecondOperandOffset, "Program.mist"), UnknownType.Instance,
                new TypeTestPattern(HandBuiltModel.Node(SecondOperandOffset, "Program.mist"), built.Type("String"), null)),
        ]);
        var writer = new CSharpWriter();

        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitExpression(Is(Reference("u", UnknownType.Instance), pattern), writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Equal("(u is not null and var __e1 and not string && ((dynamic)__e1).X is 1)", writer.ToString());
    }

    [Fact]
    [Trait("Tier", "3")]
    public void BothRefusalsInAMethodBody_LeaveTranspilationNothingToHandToRoslyn()
    {
        var self = built.Model.AddSelfAssembly("Probe", isLibrary: true);
        var unit = new CompilationUnit { SourcePath = "Program.mist", RelativePath = "" };
        self.CompilationUnits.Add(unit);
        var holder = new ClassType("Holder", "Probe", new Scope(null), null, null)
        {
            Assembly = self,
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Public },
        };
        var variant = new NegatedPattern(HandBuiltModel.Node(CombinatorOffset, "Program.mist"), direction, Variant("North", FirstOperandOffset));
        var property = new NegatedPattern(HandBuiltModel.Node(CombinatorOffset, "Program.mist"), UnknownType.Instance, Members(SecondOperandOffset));
        holder.MethodsList.Add(new Method("Check", UnknownType.Instance,
            [new Parameter("d", direction), new Parameter("u", UnknownType.Instance)],
            new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = holder,
            Body = HandBuiltModel.Block(
                new IfStatement(Is(Reference("d", direction), variant), HandBuiltModel.Block(), null),
                new IfStatement(Is(Reference("u", UnknownType.Instance), property), HandBuiltModel.Block(), null)),
        });
        _ = built.Model.RegisterType(holder);
        unit.Types.Add(holder);

        Assert.Null(Transpile());

        var refusals = diagnostics.ToImmutableArray();
        Assert.Equal(
            [("MIST0011", FirstOperandOffset), ("MIST0012", SecondOperandOffset)],
            refusals.Select(refusal => (refusal.Number.Value, Assert.IsType<SourceRange>(refusal.Location).Offset)));
        Assert.All(refusals, refusal => Assert.Equal(DiagnosticSeverity.Error, refusal.Severity));
    }

    private ComparisonPattern Variant(string name, int offset)
    {
        var member = direction.MembersList.Single(variant => variant.Name == name);
        var access = new MemberAccessExpression(HandBuiltModel.Node(offset + 1, "Program.mist"),
            new TypeReferenceExpression(HandBuiltModel.Node(offset + 2, "Program.mist"), direction), name, direction, member: new EnumMemberResult(member, direction));

        return new ComparisonPattern(HandBuiltModel.Node(offset, "Program.mist"), direction, ComparisonKind.Equal, access);
    }

    private PropertyPattern Members(int offset)
    {
        var member = new PropertySubpattern(HandBuiltModel.Node(MemberOffset, "Program.mist"), "X",
            new ComparisonPattern(HandBuiltModel.Node(MemberOffset + 1, "Program.mist"), UnknownType.Instance, ComparisonKind.Equal, HandBuiltModel.Literal(built.Type("Int32"), 1)),
            UnknownType.Instance, new NotFoundResult());

        return new PropertyPattern(HandBuiltModel.Node(offset, "Program.mist"), UnknownType.Instance, [member], null);
    }

    private IsPatternExpression Is(Expression scrutinee, Pattern pattern)
    {
        return new IsPatternExpression(HandBuiltModel.Node(), scrutinee, pattern, built.Type("Boolean"));
    }

    private static LocalReferenceExpression Reference(string name, IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type));
    }

    private Startup? Transpile()
    {
        var options = new CompilerOptions(
            ProjectFolder: outputDir,
            SourcePaths: ImmutableArray.Create("Program.mist"),
            Backend: new BackendId("csharp"),
            OutputDirectory: outputDir,
            BinDirectory: Path.Combine(outputDir, "bin"),
            ProjectName: "Probe",
            NamespaceRoot: "Probe",
            OutputType: ProjectOutputType.Library);

        return new CSharpEmitterV2(built.Model, options, [], diagnostics, _ => null).Transpile();
    }
}