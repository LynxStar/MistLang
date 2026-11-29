using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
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
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirement 7.1 and invariant 1 for a declared lease local of a value type: a declared <c>borrowed</c> local of
/// a struct or tuple that holds an owned value is its lender's location, since a copy would be a second holder of every owned
/// field an exchange through it can reach, while a copyable struct, an inferred local and a declared <c>frozen</c> one stay
/// copies.
/// </summary>
[Trait("Tier", "2")]
public sealed class DeclaredStructLeaseTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly ClassType car = Class("Car", new MemberModifiers { IsOwned = true });
    private readonly StructType linear = Struct("Grip", new MemberModifiers { IsOwned = true, Discipline = SubstructuralDiscipline.Linear });
    private readonly StructType plain = Struct("Seat", new MemberModifiers { IsOwned = true });
    private readonly StructType copyable = Struct("Point", new MemberModifiers { IsOwned = true });

    public DeclaredStructLeaseTests()
    {
        _ = Hold(linear, "N", f.Int32);
        _ = Hold(plain, "E", f.Engine);
        _ = Hold(copyable, "X", f.Int32);
    }

    [Theory]
    [InlineData("a linear struct", OwnershipKind.Borrowed, "Location")]
    [InlineData("an owned struct holding an owned field", OwnershipKind.Borrowed, "Location")]
    [InlineData("an owned tuple", OwnershipKind.Borrowed, "Location")]
    [InlineData("an owned struct holding an owned field", OwnershipKind.Frozen, null)]
    [InlineData("a copyable struct", OwnershipKind.Borrowed, null)]
    public void ADeclaredBorrowedLocalOfAValueThatHoldsAnOwnedValueIsItsLendersLocation(string kind, OwnershipKind declared, string? expected)
    {
        IMistType type = kind switch
        {
            "a linear struct" => linear,
            "an owned struct holding an owned field" => plain,
            "an owned tuple" => Tuple(f.Engine, f.Int32),
            _ => copyable,
        };
        var held = Hold(car, "S", type);
        var s = Local("s", type, declared);
        var declaration = Declare(s, Access(This(car), held));
        var member = f.Body(car, "M", ThisTier.Borrowed, declaration);
        using var entered = Entered();

        Assert.Equal(expected is not null, StructLeases.IsDeclaredLease(s));
        Assert.Equal(expected, StructLeases.IsDeclaredLease(s) ? StructLeases.Of(declaration, LocalOwnership.For(member.Body!))?.ToString() : null);
    }

    [Theory]
    [InlineData("an inferred local")]
    [InlineData("a borrowed ref local")]
    [InlineData("a borrowed parameter")]
    public void OnlyADeclaredLocalIsADeclaredLease(string kind)
    {
        var s = kind switch
        {
            "an inferred local" => Local("s", plain, infers: true),
            "a borrowed ref local" => new LocalVariable("s", plain) { Ownership = OwnershipKind.Borrowed, IsRef = true },
            _ => Bound(Parameter("s", plain, OwnershipKind.Borrowed)),
        };
        using var entered = Entered();

        Assert.False(StructLeases.IsDeclaredLease(s));
    }

    [Theory]
    [InlineData("a local", 0)]
    [InlineData("a field of a local", 0)]
    [InlineData("a borrowed parameter", 0)]
    [InlineData("a pattern variable", 1)]
    [InlineData("a field of a pattern variable", 1)]
    [InlineData("a lease local of a pattern variable", 1)]
    [InlineData("a pattern variable that owns its value", 0)]
    public void ADeclaredBorrowedLocalOfAPatternVariablesCopyIsRefusedOnceAtItsDeclaration(string lender, int reports)
    {
        var holder = Struct("Bench", new MemberModifiers { IsOwned = true });
        var seat = Hold(holder, "S", plain);
        var optional = new UnionType([plain, f.Void]);
        var o = Local("o", lender == "a field of a local" ? holder : optional, OwnershipKind.Owned);
        var p = Bound(Parameter("p", plain, OwnershipKind.Borrowed));
        var st = Local("st", lender == "a field of a pattern variable" ? holder : plain, lender == "a pattern variable that owns its value" ? OwnershipKind.Owned : OwnershipKind.Unrestricted);
        var b = Local("b", plain, OwnershipKind.Borrowed);
        var b2 = Local("b2", plain, OwnershipKind.Borrowed);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), st.Type, st) { MovesScrutinee = lender == "a pattern variable that owns its value" };
        List<Statement> statements = [Declare(o, New(o.Type is UnionType ? plain : holder))];
        if(lender.Contains("pattern variable", StringComparison.Ordinal))
        {
            if(lender == "a field of a pattern variable")
            {
                statements[0] = Declare(o, New(holder));
            }

            statements.Add(Run(new IsPatternExpression(HandBuiltModel.Node(), Ref(o), pattern, f.Int32)));
        }

        statements.Add(Declare(b, lender switch
        {
            "a local" => Ref(o),
            "a field of a local" => Access(Ref(o), seat),
            "a borrowed parameter" => Ref(p),
            "a field of a pattern variable" => Access(Ref(st), seat),
            _ => Ref(st),
        }));
        if(lender == "a lease local of a pattern variable")
        {
            statements.Add(Declare(b2, Ref(b)));
        }

        var body = HandBuiltModel.Block([.. statements]);
        using var entered = Entered(holder);

        Assert.Equal(reports, f.Model.Analyze(new Mist.ProgramAnalysis.Rules.SlotBorrowAnalyzer(), body).Count(diagnostic => diagnostic.Number.Value == "MIST0582"));
    }

    [Fact]
    public void ADeclaredBorrowedLocalCapturedByALambdaIsReportedByTheCaptureAndTheBackend()
    {
        var o = Local("o", plain, OwnershipKind.Owned);
        var b = Local("b", plain, OwnershipKind.Borrowed);
        var lambda = new LambdaExpression(HandBuiltModel.Node(37), [], null, HandBuiltModel.Block(Run(Ref(b))), false, f.Model.Interner.GetOrCreateFunctionType([], f.Int32));
        var body = HandBuiltModel.Block(Declare(o, New(plain)), Declare(b, Ref(o)), Run(lambda));
        using var entered = Entered();

        var found = new IProgramAnalyzer[] { new Mist.ProgramAnalysis.Rules.SlotBorrowAnalyzer(), new Mist.ProgramAnalysis.Rules.EscapeAnalyzer() }
            .SelectMany(analyzer => f.Model.Analyze(analyzer, body)).Select(diagnostic => diagnostic.Number.Value);
        Assert.Equal(["MIST0269", "MIST0582"], found.Order());
    }

    private IDisposable Entered(params MistType[] more)
    {
        IReadOnlyList<MistType> types = [car, linear, plain, copyable, .. more, .. f.Types];
        f.Model.Model.Clones = new CloneDerivation(types);
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.AddRange(types.OfType<DeclaredType>());
        f.Model.Model.AddSelfAssembly("Probe", isLibrary: true).CompilationUnits.Add(unit);
        return FlowGraphs.Enter(f.Model.Model);
    }

    private static StructType Struct(string name, MemberModifiers modifiers)
    {
        return new StructType(name, "Probe", new Scope(null), null, DeclarationFragments.At<Generated.BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public with { IsOwned = modifiers.IsOwned, Discipline = modifiers.Discipline },
        };
    }
}