using System.Text.RegularExpressions;
using Mist.Common.Diagnostics;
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
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ASwitchThatLendsALocationTestsItsPropertiesInOneNativeSwitch(bool argument, bool guarded)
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
        var value = SharedNext(code);
        Assert.StartsWith(argument ? "Bump(ref ((source is var " : "ref Chit lease = ref ((source is var ", code, StringComparison.Ordinal);
        Assert.Contains($"{value} is 2))){(guarded ? " && ready" : "")} => 0", code, StringComparison.Ordinal);
        Assert.Contains($"{value} is 1))) => 1", code, StringComparison.Ordinal);
        Assert.Contains("=> 2, _ => -1 } is var __e1 && __e1 == 0 ? ref left : ref (__e1 == 1 ? ref right : ref (__e1 == 2 ? ref left : ref MistOwnership.NoMatchingLocation<Chit>()))", code, StringComparison.Ordinal);
    }

    private static string SharedNext(string code)
    {
        var reads = Regex.Matches(code, @"(?<cell>__e\d+ \|\| \(\((?<value>__e\d+)) = __e\d+(?:\.GetValueOrDefault\(\))?\.Next\)");
        Assert.True(reads.Count == 2, code);
        Assert.Equal(reads[0].Groups["cell"].Value, reads[1].Groups["cell"].Value);
        return reads[0].Groups["value"].Value;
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
        var value = SharedNext(code);
        var carried = Regex.Match(code, @"default\(int\) is var (__e\d+) && \(source is var").Groups[1].Value;
        Assert.Matches($@"{value} is var (__e\d+)\)\)\) && \({carried} = \1\) is var _ => 1", code);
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

    [Fact]
    public void AnArmLendsTheLocalItsGuardTestedFromOneNativeSwitch()
    {
        var structure = Affine();
        var (tested, other) = (Ref(new LocalVariable("tested", structure)), Ref(new LocalVariable("other", structure)));

        var (code, diagnostics) = EmitGuardLoan(tested, other);

        Assert.Empty(diagnostics);
        var value = SharedNext(code);
        Assert.Contains(" as Kind)", code, StringComparison.Ordinal);
        Assert.Matches($@"{value} is 1\)+ && tested is var _ => 1", code);
        Assert.EndsWith("} is var __e1 && __e1 == 0 ? ref other : ref (__e1 == 1 ? ref tested : ref (__e1 == 2 ? ref other : ref MistOwnership.NoMatchingLocation<Chit>()))));\n", code, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "default(Holder) is var __e2 && (source is var ", "((__e2 = holder) is var _ && (__e2.Held is var _))", "__e2.Held")]
    [InlineData(true, "default((Chit[], int)) is var __e2 && (source is var ", "((__e2 = (held, 1)) is var _ && (__e2.Item1[__e2.Item2] is var _))", "__e2.Item1[__e2.Item2]")]
    public void AnArmLendsTheStorageItsGuardReachedFromOneNativeSwitchWhateverTheScrutineeIs(bool element, string subject, string guard, string location)
    {
        var structure = Affine();
        var holder = HandBuiltModel.Class("Holder");
        var integer = model.Type("Int32");
        Expression tested = element
            ? new IndexExpression(HandBuiltModel.Node(), Ref(new LocalVariable("held", SizedSequenceTypes.ArrayOf(structure, 2))), HandBuiltModel.Literal(integer, 1), structure)
            : Access(Ref(new LocalVariable("holder", holder)), new Field("Held", structure, default, Public) { DeclaringType = holder });
        var reading = HandBuiltModel.Struct("Reading");

        var (code, diagnostics) = EmitGuardLoan(tested, Ref(new LocalVariable("other", structure)), reading, new UnionType([reading, model.Type("Void")]), reading);

        Assert.Empty(diagnostics);
        var value = SharedNext(code);
        Assert.StartsWith($"Bump(ref ({subject}", code, StringComparison.Ordinal);
        Assert.Contains($"{value} is 1))) && {guard} => 1", code, StringComparison.Ordinal);
        Assert.EndsWith($"}} is var __e1 && __e1 == 0 ? ref other : ref (__e1 == 1 ? ref {location} : ref (__e1 == 2 ? ref other : ref MistOwnership.NoMatchingLocation<Chit>()))));\n", code, StringComparison.Ordinal);
    }

    [Fact]
    public void AnArmThatReadsAStackOnlyBindingSharesTheReadThatChoseIt()
    {
        var structure = Affine();
        var span = HandBuiltModel.Struct("View");
        var source = HandBuiltModel.Struct("Source");
        span.Modifiers = span.Modifiers with { IsRef = true };
        source.Modifiers = source.Modifiers with { IsRef = true };
        var next = new Property("Next", model.Type("Int32"), Public) { DeclaringType = source };
        var items = new Property("Items", span, Public) { DeclaringType = source };
        var view = new LocalVariable("view", span);
        var pick = new Method("Pick", structure, [new Parameter("view", span)], Public with { IsStatic = true, IsRef = true }) { DeclaringType = HandBuiltModel.Class("Program") };
        var fallback = Ref(new LocalVariable("fallback", structure));
        var binds = new PropertyPattern(HandBuiltModel.Node(), source,
            [.. Tests(source, next, Equal(1)).Subpatterns, .. Tests(source, items, new CatchAllPattern(HandBuiltModel.Node(), span, view)).Subpatterns], null);
        var choice = Choose(Ref(new LocalVariable("source", source)),
            Arm(Tests(source, next, Equal(2)), fallback), Arm(binds, Call(pick, null, 0, Ref(view))), Fallback(source, fallback));

        var (code, diagnostics) = Emit(HandBuiltModel.Block(new ExpressionStatement(Call(Bump(structure), null, 0, choice))), LocalTiers.Declared);

        Assert.Empty(diagnostics);
        var reads = Regex.Matches(code, @"__e\d+ \|\| \(\(__e\d+ = __e1\.Next\)").Select(read => read.Value).ToList();
        Assert.Equal(2, reads.Count);
        _ = Assert.Single(reads.Distinct());
        Assert.Matches(@"\(false \? __e1\.Items : default!\) is var (__e\d+) && .*\(\1 = __e1\.Items\).*\(\1 is var (__e\d+)\).* \? ref Pick\(\2\) : ref \(", code);
    }

    [Fact]
    public void AnArmThatTestsItsTypeSharesTheReadAnUntypedArmMade()
    {
        var structure = Affine();
        var view = HandBuiltModel.Struct("View");
        view.Modifiers = view.Modifiers with { IsRef = true };
        var source = HandBuiltModel.Class("Source");
        var next = Next(source);
        var items = new Property("Items", view, Public) { DeclaringType = source };
        var bound = new LocalVariable("view", view);
        var pick = new Method("Pick", structure, [new Parameter("view", view)], Public with { IsStatic = true, IsRef = true }) { DeclaringType = HandBuiltModel.Class("Program") };
        var fallback = Ref(new LocalVariable("fallback", structure));
        var typed = Typed(HandBuiltModel.Class("Kind", source),
            Tests(source, next, Equal(1)), Tests(source, items, new CatchAllPattern(HandBuiltModel.Node(), view, bound)));
        var choice = Choose(Ref(new LocalVariable("source", source)),
            Arm(Tests(source, next, Equal(2)), fallback), Arm(typed, Call(pick, null, 0, Ref(bound))), Fallback(source, fallback));

        var (code, diagnostics) = Emit(HandBuiltModel.Block(new ExpressionStatement(Call(Bump(structure), null, 0, choice))), LocalTiers.Declared);

        Assert.Empty(diagnostics);
        var reads = Regex.Matches(code, @"(?<slot>__e\d+ \|\| \(\(__e\d+) = (?<from>__e\d+)\.Next\)");
        Assert.Equal(2, reads.Count);
        Assert.Equal(reads[0].Groups["slot"].Value, reads[1].Groups["slot"].Value);
        Assert.Equal("__e1", reads[0].Groups["from"].Value);
        Assert.Contains($"({reads[1].Groups["from"].Value} = __e1 as Kind)", code, StringComparison.Ordinal);
    }

    private (string Code, IReadOnlyList<Diagnostic> Diagnostics) EmitGuardLoan(Expression tested, Expression other)
    {
        var source = HandBuiltModel.Class("Source");
        return EmitGuardLoan(tested, other, source, source, HandBuiltModel.Class("Kind", source));
    }

    private (string Code, IReadOnlyList<Diagnostic> Diagnostics) EmitGuardLoan(
        Expression tested, Expression other, MemberType declaring, IMistType scrutinee, IMistType kind)
    {
        var next = new Property("Next", model.Type("Int32"), Public) { DeclaringType = declaring };
        var lent = new LocalVariable("lent", tested.Type) { Ownership = OwnershipKind.Borrowed };
        var guard = new IsPatternExpression(HandBuiltModel.Node(), tested, new CatchAllPattern(HandBuiltModel.Node(), tested.Type, lent), model.Type("Boolean"));
        var choice = Choose(Ref(new LocalVariable("source", scrutinee)),
            Arm(Tests(declaring, next, Equal(2)), other), Arm(Typed(kind, Tests(declaring, next, Equal(1))), Ref(lent), guard), Fallback(scrutinee, other));

        return Emit(HandBuiltModel.Block(new ExpressionStatement(Call(Bump(tested.Type), null, 0, choice))), LocalTiers.Declared);
    }

    private static PropertyPattern Typed(IMistType kind, params PropertyPattern[] members)
    {
        return new PropertyPattern(HandBuiltModel.Node(), kind, [.. members.SelectMany(member => member.Subpatterns)], null,
            new TypeTestPattern(HandBuiltModel.Node(), kind, null));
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