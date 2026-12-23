using System.Text.RegularExpressions;
using Mist.ProgramAnalysis.Ownership;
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
using static Mist.Tests.Helpers.CloneFragments;

namespace Mist.Tests.Backend;

public sealed partial class StructLeaseEmissionTests
{
    [Theory]
    [InlineData(false, false, "ref Chit lease = ref (source switch { { Next: 2 } => 0, { Next: 1 } => 1, var _ => 2 } is var __e1 && __e1 == 0 ? ref left : ref (__e1 == 1 ? ref right : ref (__e1 == 2 ? ref left : ref MistOwnership.NoMatchingLocation<Chit>())));\n")]
    [InlineData(true, false, "Bump(ref (source switch { { Next: 2 } => 0, { Next: 1 } => 1, var _ => 2 } is var __e1 && __e1 == 0 ? ref left : ref (__e1 == 1 ? ref right : ref (__e1 == 2 ? ref left : ref MistOwnership.NoMatchingLocation<Chit>()))));\n")]
    [InlineData(true, true, "Bump(ref (source switch { { Next: 2 } when new bool?(true).GetValueOrDefault() && ready => 0, { Next: 1 } => 1, var _ => 2 } is var __e1 && __e1 == 0 ? ref left : ref (__e1 == 1 ? ref right : ref (__e1 == 2 ? ref left : ref MistOwnership.NoMatchingLocation<Chit>()))));\n")]
    public void ASwitchThatLendsALocationTestsItsPropertiesInOneNativeSwitch(bool argument, bool guarded, string expected)
    {
        var source = HandBuiltModel.Class("Source");
        var structure = Affine();
        var (left, right) = (Ref(new LocalVariable("left", structure)), Ref(new LocalVariable("right", structure)));
        var next = Next(source);
        var ready = guarded ? Ref(new LocalVariable("ready", model.Type("Boolean"))) : null;
        var choice = Choose(Ref(new LocalVariable("source", source)),
            Arm(Tests(source, next, Equal(2)), left, ready), Arm(Tests(source, next, Equal(1)), right), Fallback(source, left));
        var lease = Binding(structure);
        Statement statement = argument
            ? new ExpressionStatement(Call(Bump(structure), null, 0, choice))
            : new LocalDeclarationStatement(lease, choice);

        var (code, diagnostics) = Emit(HandBuiltModel.Block(statement), Tiers(lease, Holder.Borrowed));

        Assert.Empty(diagnostics);
        Assert.Equal(expected, code);
    }

    [Fact]
    public void AnArmThatReadsItsBindingKeepsTheValueTheNativeSwitchObserved()
    {
        var source = HandBuiltModel.Class("Source");
        var next = Next(source);
        var index = new LocalVariable("index", model.Type("Int32"));
        var structure = Affine();
        var pick = new Method("Pick", structure, [new Parameter("index", index.Type)], Public with { IsStatic = true, IsRef = true }) { DeclaringType = HandBuiltModel.Class("Program") };
        var fallback = Ref(new LocalVariable("fallback", structure));
        var choice = Choose(Ref(new LocalVariable("source", source)),
            Arm(Tests(source, next, Equal(2)), fallback),
            Arm(Tests(source, next, new CatchAllPattern(HandBuiltModel.Node(), index.Type, index)), Call(pick, null, 0, Ref(index))),
            Fallback(source, fallback));

        var (code, diagnostics) = Emit(HandBuiltModel.Block(new ExpressionStatement(Call(Bump(structure), null, 0, choice))), LocalTiers.Declared);

        Assert.Empty(diagnostics);
        var carried = Regex.Match(code, @"default\(int\) is var (__e\d+) && source switch").Groups[1].Value;
        Assert.Matches($@"\{{ Next: var (__e\d+) \}} when \({carried} = \1\) is var _ => 1", code);
        Assert.Contains($"ref Pick({carried})", code, StringComparison.Ordinal);
    }

    [Fact]
    public void AnArmThatLendsItsScrutineeReusesTheReadOfAnArmWhoseGuardFailed()
    {
        var structure = Affine();
        var source = HandBuiltModel.Class("Source");
        var held = new Property("Held", source, Public) { DeclaringType = structure };
        var next = Next(source);
        var (lender, other) = (Ref(new LocalVariable("lender", structure)), Ref(new LocalVariable("other", structure)));
        var whole = new LocalVariable("whole", structure) { Ownership = OwnershipKind.Borrowed };
        var choice = Choose(lender,
            Arm(path(null), other, Ref(new LocalVariable("ready", model.Type("Boolean")))), Arm(path(whole), Ref(whole)), Fallback(structure, other));

        var (code, diagnostics) = Emit(HandBuiltModel.Block(new ExpressionStatement(Call(Bump(structure), null, 0, choice))), LocalTiers.Declared);

        Assert.Empty(diagnostics);
        var reads = Regex.Matches(code, @"__e\d+ \|\| \(\(__e\d+ = \w+\.(?<member>Held|Next)\)");
        Assert.Equal(["Held", "Next", "Held", "Next"], reads.Select(read => read.Groups["member"].Value));
        Assert.Equal(reads.Take(2).Select(read => read.Value), reads.Skip(2).Select(read => read.Value));
        Assert.Contains("&& ready ? ref other : ref (", code, StringComparison.Ordinal);
        Assert.Contains(" ? ref lender : ref (", code, StringComparison.Ordinal);

        PropertyPattern path(LocalVariable? binding)
        {
            return Tests(structure, held, Tests(source, next, Equal(1)), binding);
        }
    }

    private Property Next(ClassType source)
    {
        return new Property("Next", model.Type("Int32"), Public) { DeclaringType = source };
    }

    private ComparisonPattern Equal(int value)
    {
        var integer = model.Type("Int32");
        return new ComparisonPattern(HandBuiltModel.Node(), integer, ComparisonKind.Equal, HandBuiltModel.Literal(integer, value));
    }

    private static PropertyPattern Tests(IMistType receiver, Property property, Pattern test, LocalVariable? binding = null)
    {
        return new PropertyPattern(HandBuiltModel.Node(), receiver,
            [new PropertySubpattern(HandBuiltModel.Node(), property.Name, test, property.Type, new PropertyResult(property, receiver, []))], binding);
    }

    private static SwitchArm Arm(Pattern pattern, Expression result, Expression? guard = null)
    {
        return new SwitchArm(HandBuiltModel.Node(), pattern, guard, result);
    }

    private static SwitchArm Fallback(IMistType type, Expression result)
    {
        return Arm(new CatchAllPattern(HandBuiltModel.Node(), type, null), result);
    }

    private static SwitchExpression Choose(Expression scrutinee, params SwitchArm[] arms)
    {
        return new SwitchExpression(HandBuiltModel.Node(), scrutinee, arms, arms[0].Result.Type);
    }
}