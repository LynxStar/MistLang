using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class PatternLeaseEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(SubstructuralDiscipline.Linear, "ref Gauge e = ref m;")]
    [InlineData(SubstructuralDiscipline.Affine, "ref Gauge e = ref m;")]
    [InlineData(SubstructuralDiscipline.None, "ref Gauge e = ref m;")]
    public void ABranchBorrowsOnlyLocatedStructs(SubstructuralDiscipline discipline, string expected)
    {
        var gauge = HandBuiltModel.Struct("Gauge");
        gauge.Modifiers = new MemberModifiers { Discipline = discipline, IsOwned = true };
        var binding = f.Local("e", gauge, OwnershipKind.Borrowed);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), gauge, binding);
        var test = new IsPatternExpression(HandBuiltModel.Node(), Ref(f.Local("m", gauge)), pattern, f.Boolean);
        var branch = new IfStatement(test, HandBuiltModel.Block(Return(Ref(binding))), null);

        using var active = LifetimeLowering.Enter(new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>()));
        var emitted = Emitted(HandBuiltModel.Block(branch));

        Assert.Contains(expected, emitted);
        Assert.Contains("return e;", emitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GuardAndResultUseTheSameFieldOrHeldTemporary(bool held)
    {
        var gauge = HandBuiltModel.Struct("Gauge");
        gauge.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        var binding = f.Local("e", gauge, held ? OwnershipKind.Owned : OwnershipKind.Borrowed);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), gauge, binding);
        var field = new Field("G", gauge, OwnershipKind.Unrestricted, default) { DeclaringType = f.Box };
        Expression source = held
            ? f.Call(new Method("Make", gauge, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink })
            : Ref(field);
        var guard = new MemberAccessExpression(HandBuiltModel.Node(), Ref(binding), "Ready", f.Boolean);
        var read = new MemberAccessExpression(HandBuiltModel.Node(), Ref(binding), "Rpm", f.Int32);
        var choice = new SwitchExpression(HandBuiltModel.Node(), source,
            [new SwitchArm(HandBuiltModel.Node(), pattern, guard, read)], f.Int32);
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>());
        if(held)
        {
            plan.HoldSwitch(choice);
        }

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(Return(choice)));
        var location = held ? Regex.Match(emitted, @"Gauge (?<slot>__e\d+) = default!;").Groups["slot"].Value : "this.G";

        Assert.NotEmpty(location);
        Assert.Contains("Gauge _", emitted);
        Assert.Contains(location + ".Ready", emitted);
        Assert.Contains(location + ".Rpm", emitted);
        if(held)
        {
            Assert.Contains("switch (" + location + ")", emitted);
        }
    }

    [Fact]
    public void AFieldPatternKeepsItsSelectedObjectAcrossTheGuard()
    {
        var plain = HandBuiltModel.OwnedStruct("Plain");
        var binding = f.Local("e", plain, OwnershipKind.Borrowed);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), plain, binding);
        var box = f.Local("box", f.Box);
        var field = OwnedSlotFragments.Hold(f.Box, "Slot", plain);
        var source = OwnedSlotFragments.Access(Ref(box), field);
        var guard = new MemberAccessExpression(HandBuiltModel.Node(), Ref(binding), "Ready", f.Boolean);
        var read = new MemberAccessExpression(HandBuiltModel.Node(), Ref(binding), "Value", f.Int32);
        var choice = new SwitchExpression(HandBuiltModel.Node(), source,
            [new SwitchArm(HandBuiltModel.Node(), pattern, guard, read)], f.Int32);
        using var active = LifetimeLowering.Enter(LifetimePlan.Empty);

        var emitted = Emitted(HandBuiltModel.Block(Return(choice)));

        var receiver = Regex.Match(emitted, @"box is var (__e\d+)").Groups[1].Value;
        Assert.NotEmpty(receiver);
        Assert.Contains(receiver + ".Slot.Ready", emitted);
        Assert.Contains(receiver + ".Slot.Value", emitted);
        Assert.DoesNotContain("box.Slot", emitted);
    }

    [Fact]
    public void AnArrayPatternEvaluatesTheIndexOnceAndBorrowsThatElement()
    {
        var array = Ref(f.Local("items", SizedSequenceTypes.ArrayOf(f.Lease, 2)));
        var source = new IndexExpression(HandBuiltModel.Node(), array, f.Call(f.Risky), f.Lease);
        var binding = f.Local("e", f.Lease, OwnershipKind.Borrowed);
        var branch = new IfStatement(f.Is(source, binding), HandBuiltModel.Block(Return(Ref(binding))), null);
        using var active = LifetimeLowering.Enter(new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>()));

        var emitted = Emitted(HandBuiltModel.Block(branch));

        _ = Assert.Single(Regex.Matches(emitted, @"Risky\(\)"));
        Assert.Matches(@"ref Lease e = ref (__e\d+)\.Item1\[\1\.Item2\];", emitted);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APatternSelectsTheFieldReceiverOnce(bool indexed)
    {
        var array = Ref(f.Local("items", SizedSequenceTypes.ArrayOf(f.Box, 2)));
        Expression receiver = indexed ? new IndexExpression(HandBuiltModel.Node(), array, f.Call(f.Risky), f.Box)
            : f.Call(new Method("Risky", f.Box, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink });
        var field = OwnedSlotFragments.Hold(f.Box, "Slot", f.Lease);
        var source = OwnedSlotFragments.Access(receiver, field);
        var binding = f.Local("e", f.Lease, OwnershipKind.Borrowed);
        var branch = new IfStatement(f.Is(source, binding), HandBuiltModel.Block(Return(Ref(binding))), null);
        using var active = LifetimeLowering.Enter(new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>()));

        var emitted = Emitted(HandBuiltModel.Block(branch));

        _ = Assert.Single(Regex.Matches(emitted, @"Risky\(\)"));
        Assert.Matches(@"ref Lease e = ref __e\d+\.Slot;", emitted);
    }

    [Fact]
    public void IdentityConversionKeepsTheLocalStorage()
    {
        var source = Ref(f.Local("m", f.Lease));
        var cast = new AsExpression(HandBuiltModel.Node(), source, f.Lease, AsConversionKind.Identity, null, f.Lease);
        var binding = f.Local("e", f.Lease, OwnershipKind.Borrowed);
        var branch = new IfStatement(f.Is(cast, binding), HandBuiltModel.Block(Return(Ref(binding))), null);

        using var active = LifetimeLowering.Enter(new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>()));

        Assert.Contains("ref Lease e = ref m;", Emitted(HandBuiltModel.Block(branch)));
    }

    [Theory]
    [InlineData(false, "Lease _")]
    [InlineData(true, "Lease { } _")]
    public void DeclaringConstructorCanLendItsReadonlyField(bool propertyPattern, string designation)
    {
        var field = new Field("G", f.Lease, OwnershipKind.Unrestricted, new MemberModifiers { IsReadonly = true }) { DeclaringType = f.Box };
        var binding = f.Local("e", f.Lease, OwnershipKind.Borrowed);
        var typeTest = new TypeTestPattern(HandBuiltModel.Node(), f.Lease, propertyPattern ? null : binding);
        Pattern pattern = propertyPattern ? new PropertyPattern(HandBuiltModel.Node(), f.Lease, [], binding, typeTest) : typeTest;
        var condition = new IsPatternExpression(HandBuiltModel.Node(), Ref(field), pattern, f.Boolean);
        var branch = new IfStatement(condition, HandBuiltModel.Block(Return(Ref(binding))), null);
        var constructor = new Constructor("Box", f.Box, [], default) { DeclaringType = f.Box, Body = HandBuiltModel.Block(branch) };
        var writer = new CSharpWriter();
        using var active = LifetimeLowering.Enter(new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>()));

        BodyEmitter.EmitConstructorBody(constructor, f.Box, writer, new DiagnosticBag());

        var emitted = writer.ToString();
        Assert.Contains($"if (this.G is {designation})", emitted);
        Assert.Contains("ref Lease e = ref this.G;", emitted);
        Assert.Contains("return e;", emitted);
    }

    [Fact]
    public void SelectedLenderRunsTheSelectorOnce()
    {
        var first = new ComparisonPattern(HandBuiltModel.Node(), f.Int32, ComparisonKind.Equal, HandBuiltModel.Literal(f.Int32, 0));
        var last = new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null);
        var source = new SwitchExpression(HandBuiltModel.Node(), f.Call(f.Risky),
            [new SwitchArm(HandBuiltModel.Node(), first, null, Ref(f.Local("left", f.Lease))),
             new SwitchArm(HandBuiltModel.Node(), last, null, Ref(f.Local("right", f.Lease)))], f.Lease);
        var binding = f.Local("e", f.Lease, OwnershipKind.Borrowed);
        var branch = new IfStatement(f.Is(source, binding), HandBuiltModel.Block(Return(Ref(binding))), null);
        using var active = LifetimeLowering.Enter(new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>()));

        var emitted = Emitted(HandBuiltModel.Block(branch));

        _ = Assert.Single(Regex.Matches(emitted, @"Risky\(\)"));
        Assert.Contains("? ref left : ref right)", emitted);
        Assert.Contains("return e;", emitted);
    }

    [Fact]
    public void ASelectedReceiverKeepsItsOwnerCellWhileAnArgumentAwaits()
    {
        var gauge = HandBuiltModel.Struct("Gauge");
        gauge.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        var left = f.Local("left", gauge, OwnershipKind.Owned);
        var right = f.Local("right", gauge, OwnershipKind.Owned);
        var binding = f.Local("e", gauge, OwnershipKind.Borrowed);
        var first = new ComparisonPattern(HandBuiltModel.Node(), f.Int32, ComparisonKind.Equal, HandBuiltModel.Literal(f.Int32, 0));
        var last = new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null);
        var source = new SwitchExpression(HandBuiltModel.Node(), f.Call(f.Risky),
            [new SwitchArm(HandBuiltModel.Node(), first, null, Ref(left)),
             new SwitchArm(HandBuiltModel.Node(), last, null, Ref(right))], gauge);
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), Ref(binding), "Bump", f.Int32);
        var awaited = Drop(f.Local("pending", f.Task));
        var call = new InvocationExpression(HandBuiltModel.Node(), callee, [awaited], f.Int32, null, [f.Int32]);
        var branch = new IfStatement(f.Is(source, binding), HandBuiltModel.Block(Return(call)), null);
        using var active = LifetimeLowering.Enter(new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>()));

        var emitted = Emitted(HandBuiltModel.Block(Declare(left, null), Declare(right, null), branch));

        Assert.Contains("StrongBox<Gauge>", emitted);
        Assert.Contains(".Value.Bump(await pending)", emitted);
        Assert.DoesNotContain("? ref", emitted);
    }

    [Fact]
    public void AnUnboundGuardStillRequiresALiveTestForTheNextLease()
    {
        var binding = f.Local("e", f.Lease, OwnershipKind.Borrowed);
        var source = Ref(f.Local("m", f.Lease));
        var first = new CatchAllPattern(HandBuiltModel.Node(), f.Lease, null);
        var last = new TypeTestPattern(HandBuiltModel.Node(), f.Lease, binding);
        var ready = new MemberAccessExpression(HandBuiltModel.Node(), Ref(binding), "Ready", f.Boolean);
        var choice = new SwitchExpression(HandBuiltModel.Node(), source,
            [new SwitchArm(HandBuiltModel.Node(), first, f.Condition(), f.Condition()),
             new SwitchArm(HandBuiltModel.Node(), last, null, ready)], f.Boolean);
        using var active = LifetimeLowering.Enter(new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>()));

        var emitted = Emitted(HandBuiltModel.Block(Return(choice)));

        Assert.Contains("when m is Lease _ => m.Ready", emitted);
    }
}