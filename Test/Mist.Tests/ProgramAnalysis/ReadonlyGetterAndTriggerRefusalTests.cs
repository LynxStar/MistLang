using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ReadonlyGetterAndTriggerRefusalTests
{
    private const string NotReadonly = "it is not readonly. A non-readonly call requires a local member on an owned receiver.";

    private readonly HandBuiltModel model = new();
    private readonly ClassType integer;
    private readonly ClassType boolean;
    private readonly ClassType gauge = HandBuiltModel.Class("Gauge");
    private readonly ClassType viewer = HandBuiltModel.Class("Viewer");
    private readonly Field hits;
    private readonly Property level;

    public ReadonlyGetterAndTriggerRefusalTests()
    {
        integer = model.Type("Int32");
        boolean = model.Type("Boolean");
        var ledger = HandBuiltModel.Class("Ledger");
        hits = new Field("Hits", integer, default, new MemberModifiers { IsStatic = true }) { DeclaringType = ledger };
        ledger.FieldsList.Add(hits);
        level = new Property("Level", integer, default)
        {
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(new ExpressionStatement(BumpHits()), new ReturnStatement(HitsRead(), integer)) },
            Setter = new PropertyAccessor { IsAuto = true },
            DeclaringType = gauge,
        };
        gauge.PropertiesList.Add(level);
    }

    [Theory]
    [InlineData("property-reference", "read", "MIST0257@38: Cannot call 'Level' from readonly method 'Peek': " + NotReadonly)]
    [InlineData("member-access", "read", "MIST0257@38: Cannot call 'Level' from readonly method 'Peek': " + NotReadonly)]
    [InlineData("extension-property", "read", "MIST0257@38: Cannot call 'Level' from readonly method 'Peek': " + NotReadonly)]
    [InlineData("property-reference", "write", "MIST0259@38: Cannot set 'Level' from readonly method 'Peek': a readonly context calls no setter.")]
    [InlineData("member-access", "write", "MIST0259@38: Cannot set 'Level' from readonly method 'Peek': a readonly context calls no setter.")]
    [InlineData("extension-property", "write", "MIST0259@38: Cannot set 'Level' from readonly method 'Peek': a readonly context calls no setter.")]
    public void AMutableGetterIsRefusedWhereAPropertyIsRead_AndNotWhereItIsOnlyWritten(string form, string direction, string expected)
    {
        var access = Access(form, 37);
        var used = direction == "write"
            ? new AssignmentExpression(HandBuiltModel.Node(11), access, HandBuiltModel.Literal(integer, 1L), integer)
            : access;

        Assert.Equal([expected], Reported(Peek(isReadonly: true, new ExpressionStatement(used))));
    }

    [Fact]
    public void AReadOfASetOnlyPropertyHasNoGetterToJudgeForReadonly()
    {
        var setOnly = new Property("Depth", integer, default)
        {
            Setter = new PropertyAccessor { IsAuto = true },
            DeclaringType = gauge,
        };
        gauge.PropertiesList.Add(setOnly);
        var read = new MemberAccessExpression(HandBuiltModel.Node(37), Gauge(), setOnly.Name, integer, member: new PropertyResult(setOnly, gauge, []));

        Assert.Empty(Reported(Peek(isReadonly: true, new ReturnStatement(read, integer))));
    }

    [Theory]
    [InlineData("property-reference")]
    [InlineData("member-access")]
    [InlineData("extension-property")]
    public void ACompoundTargetIsReadAsWellAsWritten_SoItsMutableGetterIsRefusedBesideItsSetter(string form)
    {
        var compound = new CompoundAssignmentExpression(
            HandBuiltModel.Node(11), Access(form, 37), BinaryOperatorKind.Add, HandBuiltModel.Literal(integer, 1L), integer, null, IncrementForm.None);

        var findings = Reported(Peek(isReadonly: true, new ExpressionStatement(compound)));

        Assert.Equal(
            [
                "MIST0257@38: Cannot call 'Level' from readonly method 'Peek': " + NotReadonly,
                "MIST0259@38: Cannot set 'Level' from readonly method 'Peek': a readonly context calls no setter.",
            ],
            findings.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(true, false, "MIST0257@38: Cannot call 'Level' from readonly method 'Peek': " + NotReadonly)]
    [InlineData(true, true, null)]
    [InlineData(false, false, null)]
    public void AMutableGetterTestedByAPropertySubpatternIsRefusedAtTheSubpattern_UnlessItsMemberFailedOrTheMethodIsNotReadonly(
        bool isReadonly, bool memberFailed, string? expected)
    {
        var subpattern = new PropertySubpattern(
            HandBuiltModel.Node(37), level.Name, new ComparisonPattern(HandBuiltModel.Node(), integer, ComparisonKind.Equal, HandBuiltModel.Literal(integer, 1L)),
            integer, new PropertyResult(level, gauge, []))
        { IsMemberFailed = memberFailed };
        var test = new IsPatternExpression(HandBuiltModel.Node(11), Gauge(), new PropertyPattern(HandBuiltModel.Node(5), gauge, [subpattern]), boolean);

        Assert.Equal(expected is null ? [] : [expected], Reported(Peek(isReadonly, new ExpressionStatement(test))));
    }

    [Theory]
    [InlineData(true, "MIST0257@38: Cannot call 'the static initializers of Noisy' from readonly method 'Look': " + NotReadonly)]
    [InlineData(false, null)]
    public void ReadingAStaticFieldRunsItsTypesStaticInitializers_SoAMutableOneIsRefusedAtTheRead(bool writingInitializer, string? expected)
    {
        var noisy = HandBuiltModel.Class("Noisy");
        var seed = Seeded(noisy, writingInitializer);
        var read = new MemberAccessExpression(HandBuiltModel.Node(37), Named(noisy), seed.Name, integer, member: new FieldResult(seed, noisy, []));

        Assert.Equal(expected is null ? [] : [expected], Reported(Look(viewer, read)));
    }

    [Theory]
    [InlineData("other-type", false, null)]
    [InlineData("other-type", true, "MIST0257@38: Cannot call 'the static initializers of Noisy' from readonly method 'Look': " + NotReadonly)]
    [InlineData("own-type", true, null)]
    public void AStaticCallRunsTheInitializersOnlyOnceAStaticConstructorIsDeclared_AndNotFromTheTypeItself(
        string caller, bool staticConstructor, string? expected)
    {
        var noisy = HandBuiltModel.Class("Noisy");
        _ = Seeded(noisy, writingInitializer: true);

        if(staticConstructor)
        {
            noisy.ConstructorsList.Add(new Constructor(noisy.Name, noisy, [], new MemberModifiers { IsStatic = true }) { Body = HandBuiltModel.Block(), DeclaringType = noisy });
        }

        var peek = new Method("Peek", integer, [], new MemberModifiers { IsStatic = true, IsReadonly = true })
        {
            Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(integer, 1L), integer)),
            DeclaringType = noisy,
        };
        noisy.MethodsList.Add(peek);
        var call = new InvocationExpression(HandBuiltModel.Node(37), new MemberAccessExpression(HandBuiltModel.Node(), Named(noisy), peek.Name, integer), [], integer, peek, []);

        Assert.Equal(expected is null ? [] : [expected], Reported(Look(caller == "own-type" ? noisy : viewer, call)));
    }

    [Fact]
    public void AnAllocationRunningSeveralMutableInitializersIsRefusedOnce_ForTheTypeItAllocates()
    {
        var bottom = Initialized("Bottom", baseType: null);
        var top = Initialized("Top", baseType: bottom);
        var make = new Constructor(top.Name, top, [], new MemberModifiers { IsReadonly = true }) { Body = HandBuiltModel.Block(), DeclaringType = top };
        top.ConstructorsList.Add(make);

        var findings = Reported(Look(viewer, new NewExpression(HandBuiltModel.Node(37), top, [], make, [], [])));

        Assert.Equal(["MIST0257@38: Cannot call 'the static initializers of Top' from readonly method 'Look': " + NotReadonly], findings);
    }

    [Theory]
    [InlineData(true, "MIST0257@38: Cannot call 'the static initializers of Program' from readonly method 'Look': " + NotReadonly)]
    [InlineData(false, "MIST0257@38: Cannot call 'ToString' from readonly method 'Look': " + NotReadonly)]
    public void ACallRefusedForTheInitializersItRunsIsNotAlsoJudgedForWhatItFormats(bool writingInitializer, string expected)
    {
        var f = new FormattingFragments();
        var show = f.Formats("Show", isReadonly: false);

        if(writingInitializer)
        {
            var tally = HandBuiltModel.Class("Tally");
            var count = new Field("Count", f.Integer, default, new MemberModifiers { IsStatic = true }) { DeclaringType = tally };
            tally.FieldsList.Add(count);
            var written = new MemberAccessExpression(HandBuiltModel.Node(), Named(tally), count.Name, f.Integer, member: new FieldResult(count, tally, []));
            var seed = new Field("Seed", f.Integer, default, new MemberModifiers { IsStatic = true })
            {
                Initializer = new AssignmentExpression(HandBuiltModel.Node(), written, HandBuiltModel.Literal(f.Integer, 1L), f.Integer),
                DeclaringType = f.Program,
            };
            f.Program.FieldsList.Add(seed);
            f.Program.ConstructorsList.Add(new Constructor(f.Program.Name, f.Program, [], new MemberModifiers { IsStatic = true }) { Body = HandBuiltModel.Block(), DeclaringType = f.Program });
        }

        var look = new Method("Look", f.Text, [], new MemberModifiers { IsReadonly = true })
        {
            Body = HandBuiltModel.Block(new ReturnStatement(f.Call(show, f.Box, FormattingFragments.Value(f.Box), 37), f.Text)),
            DeclaringType = viewer,
        };

        Assert.Equal([expected], f.Analyze(show, look).Select(finding => $"{finding.Number.Value}@{finding.Position().Start.Column}: {finding.Message}"));
    }

    private ClassType Initialized(string name, ClassType? baseType)
    {
        var type = HandBuiltModel.Class(name, baseType);
        _ = Seeded(type, writingInitializer: true);
        type.ConstructorsList.Add(new Constructor(name, type, [], new MemberModifiers { IsStatic = true }) { Body = HandBuiltModel.Block(), DeclaringType = type });
        return type;
    }

    private Field Seeded(ClassType holder, bool writingInitializer)
    {
        var seed = new Field("Seed", integer, default, new MemberModifiers { IsStatic = true, IsReadonly = true })
        {
            Initializer = writingInitializer ? BumpHits() : HandBuiltModel.Literal(integer, 1L),
            DeclaringType = holder,
        };
        holder.FieldsList.Add(seed);
        return seed;
    }

    private Expression Access(string form, int offset)
    {
        return form switch
        {
            "property-reference" => new PropertyReferenceExpression(HandBuiltModel.Node(offset), level),
            "member-access" => new MemberAccessExpression(HandBuiltModel.Node(offset), Gauge(), level.Name, integer, member: new PropertyResult(level, gauge, [])),
            _ => new ExtensionPropertyAccessExpression(HandBuiltModel.Node(offset), Gauge(), level, "GaugeExtensions", integer),
        };
    }

    private LocalReferenceExpression Gauge()
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("g", gauge) { Parameter = new Parameter("g", gauge) });
    }

    private AssignmentExpression BumpHits()
    {
        return new AssignmentExpression(HandBuiltModel.Node(), HitsRead(), HandBuiltModel.Literal(integer, 1L), integer);
    }

    private MemberAccessExpression HitsRead()
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), Named(hits.DeclaringType!), hits.Name, integer, member: new FieldResult(hits, hits.DeclaringType!, []));
    }

    private static TypeReferenceExpression Named(IMistType type)
    {
        return new TypeReferenceExpression(HandBuiltModel.Node(), type);
    }

    private Method Peek(bool isReadonly, params Statement[] statements)
    {
        return new Method("Peek", integer, [], new MemberModifiers { IsReadonly = isReadonly }) { Body = HandBuiltModel.Block(statements), DeclaringType = gauge };
    }

    private Method Look(ClassType owner, Expression used)
    {
        var look = new Method("Look", integer, [], new MemberModifiers { IsReadonly = true })
        {
            Body = HandBuiltModel.Block(new LocalDeclarationStatement(new LocalVariable("seen", used.Type), used)),
            DeclaringType = owner,
        };
        owner.MethodsList.Add(look);
        return look;
    }

    private List<string> Reported(Method method)
    {
        return model.Analyze(new ReadonlyAnalyzer(), method.Body, owner: method.DeclaringType, member: method)
            .Select(finding => $"{finding.Number.Value}@{finding.Position().Start.Column}: {finding.Message}")
            .ToList();
    }
}