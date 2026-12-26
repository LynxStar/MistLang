using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed partial class UnionSpecializationGrowthTests
{
    [Fact]
    public void AChainEndsWhereAConstraintBetweenItsArgumentsStopsHolding()
    {
        var marker = new AbstractType("Marker<>", "Probe", new Scope(null), null, null);
        marker.TypeParametersList.Add(new TypeParameter("M", 0, marker.Scope, marker));
        wrapper.BaseAbstractTypes.Add(built.Interner.GetOrCreateConstructedType(marker, [wrapper.TypeParametersList[0]]));
        _ = built.Model.RegisterType(marker);
        var grow = Generic("Grow", 3);
        var (t, u, v) = (grow.TypeParametersList[0], grow.TypeParametersList[1], grow.TypeParametersList[2]);
        var condition = Condition(grow, t, new TypeConstraint(built.Interner.GetOrCreateConstructedType(marker, [u])));
        var once = Wrap(built.Type("Int32"));
        var twice = Wrap(once);
        _ = built.Interner.GetOrCreateConstructedType(grow, [twice, once, twice]);
        _ = built.Interner.GetOrCreateConstructedType(grow, [Wrap(condition), v, v]);

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Empty(diagnostics.Admitted);
        Assert.Equal([twice, Wrap(twice), Wrap(Wrap(twice))], UnionSpecialization.InstancesOf(grow).Select(instance => instance.TypeArguments[0]));
    }

    [Fact]
    public void ALoopThatStopsForOneClosing_CanContinueForAnotherWithTheSameOuterNames()
    {
        var marker = new AbstractType("Marker<>", "Probe", new Scope(null), null, null);
        marker.TypeParametersList.Add(new TypeParameter("M", 0, marker.Scope, marker));
        _ = built.Model.RegisterType(marker);
        var tag = HandBuiltModel.Class("Tag<,>");
        tag.TypeParametersList.AddRange([new TypeParameter("A", 0, tag.Scope, tag), new TypeParameter("B", 1, tag.Scope, tag)]);
        _ = built.Model.RegisterType(tag);
        var text = built.Type("String");
        var always = built.Interner.GetOrCreateConstructedType(tag, [text, text]);
        ConstructedType tagged(IMistType argument)
        {
            return built.Interner.GetOrCreateConstructedType(tag, [argument, built.Type("Int32")]);
        }

        wrapper.BaseAbstractTypes.Add(built.Interner.GetOrCreateConstructedType(marker, [tagged(wrapper.TypeParametersList[0])]));
        wrapper.BaseAbstractTypes.Add(built.Interner.GetOrCreateConstructedType(marker, [always]));
        var grow = Generic("Grow", 3);
        var (t, u, v) = (grow.TypeParametersList[0], grow.TypeParametersList[1], grow.TypeParametersList[2]);
        var condition = Condition(grow, t, new TypeConstraint(built.Interner.GetOrCreateConstructedType(marker, [u])));
        var once = Wrap(built.Type("Int32"));
        var twice = Wrap(once);
        _ = built.Interner.GetOrCreateConstructedType(grow, [twice, tagged(once), tagged(twice)]);
        _ = built.Interner.GetOrCreateConstructedType(grow, [twice, tagged(once), always]);
        var sibling = Generic("Sibling", 1);
        _ = built.Interner.GetOrCreateConstructedType(sibling, [t]);
        _ = built.Interner.GetOrCreateConstructedType(grow, [Wrap(condition), v, v]);

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Equal(BackendDiagnostics.UnboundedSpecialization.Number, Assert.Single(diagnostics.Admitted).Number);
        _ = Assert.Single(UnionSpecialization.InstancesOf(sibling));
        Assert.Contains(UnionSpecialization.InstancesOf(grow), copy => ReferenceEquals(copy.TypeArguments[2], always)
            && UnionSpecialization.Name(copy).Length > LongestName - 20);
    }

    [Fact]
    public void AGrowingChainOfTwentyAdmittedSteps_Closes()
    {
        const int steps = 20;
        var grow = Generic("Grow", steps + 3);
        IReadOnlyList<TypeParameter> parameters = grow.TypeParametersList;
        var condition = Condition(grow, parameters[0], new KeywordConstraint(TypeParameterConstraintKind.Struct));
        var text = built.Type("String");
        var seed = HandBuiltModel.Struct("Seed");
        _ = built.Interner.GetOrCreateConstructedType(grow, [.. Enumerable.Repeat(seed, steps), text, text, seed]);
        _ = built.Interner.GetOrCreateConstructedType(grow, [.. parameters.Skip(1).Take(steps), text, Wrap(parameters[^2]), condition]);

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Empty(diagnostics.Admitted);
        Assert.Equal(steps + 1, UnionSpecialization.InstancesOf(grow).Count);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(8, false)]
    [InlineData(1, true)]
    public void AnEndlessChain_IsFollowedToTheLongestNameWithoutFollowingEverySibling(int growing, bool reordering)
    {
        var grow = Generic("Grow", 8);
        IReadOnlyList<TypeParameter> parameters = grow.TypeParametersList;
        _ = built.Interner.GetOrCreateConstructedType(grow, [.. parameters.Select(parameter => built.Type($"Type{parameter.Ordinal}"))]);
        if(reordering)
        {
            _ = built.Interner.GetOrCreateConstructedType(grow, [parameters[1], parameters[0], .. parameters.Skip(2)]);
            _ = built.Interner.GetOrCreateConstructedType(grow, [.. parameters.Skip(1), parameters[0]]);
        }

        foreach(var wrapped in parameters.Take(growing))
        {
            _ = built.Interner.GetOrCreateConstructedType(grow, [.. parameters.Select(parameter => ReferenceEquals(parameter, wrapped) ? Wrap(parameter) : parameter)]);
        }

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Equal(BackendDiagnostics.UnboundedSpecialization.Number, Assert.Single(diagnostics.Admitted).Number);
        var names = UnionSpecialization.InstancesOf(grow).Select(copy => $"{grow.NamespaceName}.{UnionSpecialization.Name(copy)}".Length).ToList();
        Assert.InRange(names.Max(), LongestName - "Wrap<>".Length + 1, LongestName);
        Assert.InRange(names.Count, 1, parameters.Count * LongestName / "Wrap<>".Length);
    }

    [Theory]
    [InlineData("B")]
    [InlineData("Bridge")]
    [InlineData("TheDeclarationBetween")]
    public void AnEndlessChainThatGrowsThroughAnotherDeclaration_IsNotHeldUpByTheOrdersOfItsArguments(string between)
    {
        var grow = Generic("Grow", 8);
        var bridge = Generic(between, 8);
        IReadOnlyList<TypeParameter> parameters = grow.TypeParametersList;
        IReadOnlyList<TypeParameter> forwarded = bridge.TypeParametersList;
        _ = built.Interner.GetOrCreateConstructedType(grow, [.. parameters.Select(parameter => built.Type($"Type{parameter.Ordinal}"))]);
        _ = built.Interner.GetOrCreateConstructedType(grow, [parameters[1], parameters[0], .. parameters.Skip(2)]);
        _ = built.Interner.GetOrCreateConstructedType(grow, [.. parameters.Skip(1), parameters[0]]);
        _ = built.Interner.GetOrCreateConstructedType(bridge, [.. parameters]);
        _ = built.Interner.GetOrCreateConstructedType(grow, [Wrap(forwarded[0]), .. forwarded.Skip(1)]);

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Equal(BackendDiagnostics.UnboundedSpecialization.Number, Assert.Single(diagnostics.Admitted).Number);
        var names = UnionSpecialization.InstancesOf(grow).Concat(UnionSpecialization.InstancesOf(bridge))
            .Select(copy => $"{grow.NamespaceName}.{UnionSpecialization.Name(copy)}".Length).ToList();
        Assert.InRange(names.Max(), LongestName - "Wrap<>".Length + 1, LongestName);
        Assert.InRange(names.Count, 1, parameters.Count * LongestName / "Wrap<>".Length);
    }

    // The wrapped argument is moved to the end, and Grow is admitted again only when eight rotations have brought it back.
    [Theory]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    public void AnEndlessChainThatGrowsOnlyAfterSeveralStepsOfTheSameSize_FindsItsWayOnceAndRepeatsIt(int reordering, bool deadEnd)
    {
        var marker = new AbstractType("Marker", "Probe", new Scope(null), null, null);
        wrapper.BaseAbstractTypes.Add(marker);
        _ = built.Model.RegisterType(marker);
        var grow = Generic("Grow", 9);
        IReadOnlyList<TypeParameter> parameters = grow.TypeParametersList;
        _ = built.Interner.GetOrCreateConstructedType(grow, [Wrap(built.Type("Type0")), .. parameters.Skip(1).Select(parameter => built.Type($"Type{parameter.Ordinal}"))]);
        _ = built.Interner.GetOrCreateConstructedType(grow, [.. parameters.Skip(1), parameters[0]]);
        _ = built.Interner.GetOrCreateConstructedType(grow, [parameters[1], parameters[0], .. parameters.Skip(2)]);
        if(reordering == 3)
        {
            _ = built.Interner.GetOrCreateConstructedType(grow, [parameters[0], parameters[2], parameters[1], .. parameters.Skip(3)]);
        }

        var admitted = Condition(grow, parameters[0], new TypeConstraint(marker));
        _ = built.Interner.GetOrCreateConstructedType(grow, [.. parameters.Skip(1), Wrap(admitted)]);
        if(deadEnd)
        {
            var solo = Generic("Solo", 1);
            _ = built.Interner.GetOrCreateConstructedType(grow, [built.Interner.GetOrCreateConstructedType(solo, [admitted]), .. parameters.Skip(1)]);
        }

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Equal(BackendDiagnostics.UnboundedSpecialization.Number, Assert.Single(diagnostics.Admitted).Number);
        var names = UnionSpecialization.InstancesOf(grow).Select(copy => $"{grow.NamespaceName}.{UnionSpecialization.Name(copy)}".Length).ToList();
        Assert.InRange(names.Max(), LongestName - "Wrap<>".Length + 1, LongestName);
        Assert.InRange(names.Count, 1, LongestName / "Wrap<>".Length * parameters.Count * (reordering + 2));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void TwoGrowingStepsSeparatedByReorderings_RepeatTheWholeRound(int reordering)
    {
        var first = new AbstractType("First", "Probe", new Scope(null), null, null);
        var second = new AbstractType("Second", "Probe", new Scope(null), null, null);
        _ = built.Model.RegisterType(first);
        _ = built.Model.RegisterType(second);
        wrapper.BaseAbstractTypes.Add(first);
        var other = HandBuiltModel.Class("Other<>");
        other.TypeParametersList.Add(new TypeParameter("T", 0, other.Scope, other));
        other.BaseAbstractTypes.Add(second);
        _ = built.Model.RegisterType(other);
        var grow = Generic("Grow", 7);
        IReadOnlyList<TypeParameter> p = grow.TypeParametersList;
        _ = built.Interner.GetOrCreateConstructedType(grow, [Wrap(built.Type("Seed")), .. p.Skip(1).Select(t => built.Type($"Type{t.Ordinal}"))]);
        _ = built.Interner.GetOrCreateConstructedType(grow, [.. p.Skip(1), p[0]]);
        _ = built.Interner.GetOrCreateConstructedType(grow, [p[1], p[0], .. p.Skip(2)]);
        if(reordering == 3)
        {
            _ = built.Interner.GetOrCreateConstructedType(grow, [p[0], p[2], p[1], .. p.Skip(3)]);
        }

        var a = Condition(grow, p[0], new TypeConstraint(first));
        var b = Condition(grow, p[0], new TypeConstraint(second));
        _ = built.Interner.GetOrCreateConstructedType(grow, [.. p.Skip(1).Take(5), built.Interner.GetOrCreateConstructedType(other, [a]), p[6]]);
        _ = built.Interner.GetOrCreateConstructedType(grow, [Wrap(b), .. p.Skip(1)]);

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Equal(BackendDiagnostics.UnboundedSpecialization.Number, Assert.Single(diagnostics.Admitted).Number);
        var afterDiscovery = UnionSpecialization.InstancesOf(grow).Count(copy => UnionSpecialization.Name(copy).Length > LongestName / 2);
        var rounds = LongestName / ("Wrap<>".Length + "Other<>".Length);
        Assert.InRange(afterDiscovery, 1, rounds * p.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMethodLoopReplaysOnTheReceiverThatAdmitsIt_InEitherOrder(bool admittedFirst)
    {
        var box = Generic("Box", 1);
        var unit = new CompilationUnit { SourcePath = "box.mist" };
        unit.Types.Add(box);
        built.Model.AddSelfAssembly("Probe").CompilationUnits.Add(unit);
        IMistType seed = HandBuiltModel.Struct("Seed");
        var text = built.Type("String");
        _ = built.Interner.GetOrCreateConstructedType(box, [admittedFirst ? seed : text]);
        _ = built.Interner.GetOrCreateConstructedType(box, [admittedFirst ? text : seed]);

        var body = HandBuiltModel.Block();
        var grow = new Method("Grow", built.Type("Void"), [], new MemberModifiers())
        {
            DeclaringType = box,
            Scope = new Scope(box.Scope),
            DeclarationNode = DeclarationFragments.At<MethodDeclarationNode>(25),
            Body = body,
        };
        box.MethodsList.Add(grow);
        grow.EnclosingConditions.Add(RequireStructForCheck(box, box.TypeParametersList[0]));
        var a = new TypeParameter("A", 0, grow.Scope, null) { DeclaringMethod = grow };
        var b = new TypeParameter("B", 1, grow.Scope, null) { DeclaringMethod = grow };
        grow.TypeParametersList.AddRange([a, b]);
        _ = Union(a, text);
        Call(grow, HandBuiltModel.Class(new string('X', LongestName - 120)), text);
        body.Statements = [recur(b, a), recur(Wrap(a), b)];

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Equal(BackendDiagnostics.UnboundedSpecialization.Number, Assert.Single(diagnostics.Admitted).Number);
        Assert.DoesNotContain(UnionSpecialization.InstancesOf(grow), arguments => arguments[1] is ConstructedType);

        ExpressionStatement recur(params IMistType[] arguments)
        {
            Call(grow, arguments);
            return new ExpressionStatement(new InvocationExpression(HandBuiltModel.Node(),
                new MethodReferenceExpression(HandBuiltModel.Node(), grow, arguments), [], grow.ReturnType, grow, null));
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void CreatingAReceiver_ReplaysTheNextCallWithItsMethodArguments(bool reorder, bool guarded)
    {
        var box = Generic("Box", 1);
        var t = box.TypeParametersList[0];
        var seed = HandBuiltModel.Struct("Seed");
        _ = built.Interner.GetOrCreateConstructedType(box, [seed]);
        var sibling = Generic("Sibling", 1);
        _ = built.Interner.GetOrCreateConstructedType(sibling, [t]);
        var grow = new Method("Grow", built.Type("Void"), [], new MemberModifiers())
        {
            DeclaringType = box,
            Scope = new Scope(box.Scope),
            DeclarationNode = DeclarationFragments.At<MethodDeclarationNode>(25),
        };
        box.MethodsList.Add(grow);
        var a = new TypeParameter("A", 0, grow.Scope, null) { DeclaringMethod = grow };
        var b = new TypeParameter("B", 1, grow.Scope, null) { DeclaringMethod = grow };
        grow.TypeParametersList.AddRange([a, b]);
        _ = Union(a, built.Type("String"));
        Call(grow, seed, built.Type("String"));
        if(reorder)
        {
            Call(grow, b, a);
        }

        var wrap = HandBuiltModel.Class(new string('W', 100) + "<>");
        wrap.TypeParametersList.Add(new TypeParameter("K", 0, wrap.Scope, wrap));
        _ = built.Model.RegisterType(wrap);
        _ = built.Interner.GetOrCreateConstructedType(box, [built.Interner.GetOrCreateConstructedType(wrap, [a])]);
        Call(grow, guarded ? RequireStructForCheck(box, t) : t, b);

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        if(guarded)
        {
            Assert.Empty(diagnostics.Admitted);
            Assert.Equal(3, UnionSpecialization.InstancesOf(box).Count);
        }
        else
        {
            Assert.Equal(BackendDiagnostics.UnboundedSpecialization.Number, Assert.Single(diagnostics.Admitted).Number);
            _ = Assert.Single(UnionSpecialization.InstancesOf(sibling));
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void TwoStepsWithAlternativeUses_ReplayEveryAdmittedCombination(bool admittedFirst, bool finite)
    {
        var box = Generic("Box", 3);
        var first = Generic("First", 2);
        var second = Generic("Second", 3);
        var guard = Generic("Guard", 3);
        var sibling = Generic("Sibling", 1);
        var seed = HandBuiltModel.Struct("Seed");
        var text = HandBuiltModel.Class("Text");
        var t = box.TypeParametersList[0];
        _ = built.Interner.GetOrCreateConstructedType(box, [HandBuiltModel.Class(new string('X', 930)), seed, seed]);
        _ = built.Interner.GetOrCreateConstructedType(sibling, [t]);
        IMistType alternative = finite ? HandBuiltModel.Class("Other") : seed;
        IMistType[] choices = admittedFirst ? [alternative, text] : [text, alternative];
        foreach(var choice in choices)
        {
            _ = built.Interner.GetOrCreateConstructedType(first, [t, choice]);
            _ = built.Interner.GetOrCreateConstructedType(second, [.. first.TypeParametersList, choice]);
        }

        _ = built.Interner.GetOrCreateConstructedType(guard, [.. second.TypeParametersList]);
        var c = RequireStructForCheck(guard, guard.TypeParametersList[1]);
        var d = RequireStructForCheck(guard, guard.TypeParametersList[2]);
        _ = built.Interner.GetOrCreateConstructedType(box, [Wrap(guard.TypeParametersList[0]), c, d]);

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        if(finite)
        {
            Assert.Empty(diagnostics.Admitted);
            _ = Assert.Single(UnionSpecialization.InstancesOf(box));
        }
        else
        {
            Assert.Equal(BackendDiagnostics.UnboundedSpecialization.Number, Assert.Single(diagnostics.Admitted).Number);
            _ = Assert.Single(UnionSpecialization.InstancesOf(sibling));
        }
    }

    [Theory]
    [InlineData("never", false)]
    [InlineData("before the walk", true)]
    [InlineData("during the walk", true)]
    public void AMethodOfACopiedType_HasItsNameMeasuredOnlyOnceTheTypeHasACopy(string copied, bool refused)
    {
        var grow = Generic("Grow", 1);
        var oversized = OversizedMethod(grow);
        if(copied == "before the walk")
        {
            _ = built.Interner.GetOrCreateConstructedType(grow, [built.Type("Int32")]);
        }
        else if(copied == "during the walk")
        {
            var maker = Generic("Maker", 1);
            _ = built.Interner.GetOrCreateConstructedType(maker, [built.Type("Int32")]);
            _ = built.Interner.GetOrCreateConstructedType(grow, [maker.TypeParametersList[0]]);
        }

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Empty(UnionSpecialization.InstancesOf(oversized));
        Assert.Equal(refused, UnionSpecialization.InstancesOf(grow).Count > 0);
        Assert.Equal(refused ? [BackendDiagnostics.UnboundedSpecialization.Number] : [], diagnostics.Admitted.Select(error => error.Number));
        Assert.True(refused || !UnionSpecialization.RefusesNames(built.Model, diagnostics));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMethodNameCountsOnlyWhenAReceiverAdmitsItsCondition(bool admittedLater)
    {
        var grow = Generic("Grow", 1);
        var empty = OversizedMethod(grow);
        empty.EnclosingConditions.Add(RequireStructForCheck(grow, grow.TypeParametersList[0]));
        _ = built.Interner.GetOrCreateConstructedType(grow, [HandBuiltModel.Class("Text")]);
        if(admittedLater)
        {
            var maker = Generic("Maker", 1);
            _ = built.Interner.GetOrCreateConstructedType(maker, [HandBuiltModel.Struct("Seed")]);
            _ = built.Interner.GetOrCreateConstructedType(grow, [maker.TypeParametersList[0]]);
        }

        AssertNameLimit(admittedLater);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ANestedNameCountsOnlyWhenItsEnclosingCopyIsWritten(bool typeCopy, bool outerCopied)
    {
        var outer = Generic("Outer", 1);
        var inner = new ClassType(typeCopy ? "Inner<>" : "Inner", "Probe", new Scope(outer.Scope), outer, null);
        outer.NestedTypes.Add(inner);
        _ = built.Model.RegisterType(inner);
        if(typeCopy)
        {
            var parameter = new TypeParameter("U", 0, inner.Scope, inner);
            inner.TypeParametersList.Add(parameter);
            _ = Union(parameter, built.Type("String"));
            _ = built.Interner.GetOrCreateConstructedType(inner, [HandBuiltModel.Class(new string('A', LongestName + 1))]);
        }
        else
        {
            _ = OversizedMethod(inner);
        }

        if(outerCopied)
        {
            var maker = Generic("Maker", 1);
            _ = built.Interner.GetOrCreateConstructedType(maker, [built.Type("Int32")]);
            _ = built.Interner.GetOrCreateConstructedType(outer, [maker.TypeParametersList[0]]);
        }

        AssertNameLimit(outerCopied);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AnEndlessNestedChain_StopsAtTheNameLimitEvenBeforeItsOuterCopyExists(bool typeCopy, bool outerCopied)
    {
        var outer = Generic("Outer", 1);
        var inner = new ClassType(typeCopy ? "Inner<>" : "Inner", "Probe", new Scope(outer.Scope), outer, null);
        outer.NestedTypes.Add(inner);
        _ = built.Model.RegisterType(inner);
        if(outerCopied)
        {
            _ = built.Interner.GetOrCreateConstructedType(outer, [built.Type("Int32")]);
        }

        var seed = built.Type("Int32");
        if(typeCopy)
        {
            var parameter = new TypeParameter("U", 0, inner.Scope, inner);
            inner.TypeParametersList.Add(parameter);
            _ = Union(parameter, built.Type("String"));
            _ = built.Interner.GetOrCreateConstructedType(inner, [seed]);
            _ = built.Interner.GetOrCreateConstructedType(inner, [Wrap(parameter)]);
        }
        else
        {
            var grow = CopiedMethod(inner, seed);
            Call(grow, Wrap(grow.TypeParametersList[0]));
        }

        AssertNameLimit(true);
    }

    private void AssertNameLimit(bool refused)
    {
        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Equal(refused ? [BackendDiagnostics.UnboundedSpecialization.Number] : [], diagnostics.Admitted.Select(error => error.Number));
        Assert.True(refused || !UnionSpecialization.RefusesNames(built.Model, diagnostics));
    }

    private Method OversizedMethod(ClassType declaring)
    {
        return CopiedMethod(declaring, HandBuiltModel.Class(new string('A', LongestName + 1)));
    }

    private Method CopiedMethod(ClassType declaring, IMistType seed)
    {
        var empty = new Method("Empty", built.Type("Int32"), [], new MemberModifiers())
        {
            DeclaringType = declaring,
            Scope = new Scope(declaring.Scope),
            DeclarationNode = DeclarationFragments.At<MethodDeclarationNode>(25),
        };
        empty.TypeParametersList.Add(new TypeParameter("K", 0, empty.Scope, null) { DeclaringMethod = empty });
        declaring.MethodsList.Add(empty);
        _ = Union(empty.TypeParametersList[0], built.Type("String"));
        Call(empty, seed);
        return empty;
    }
}