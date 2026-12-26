using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class UnionSpecializationGrowthTests
{
    private const int LongestName = 1023;

    private readonly HandBuiltModel built = new();
    private readonly ClassType owner = HandBuiltModel.Class("Program");
    private readonly ClassType wrapper = HandBuiltModel.Class("Wrap<>");
    private readonly DiagnosticBag diagnostics = new(PipelineStage.Backend);

    public UnionSpecializationGrowthTests()
    {
        wrapper.TypeParametersList.Add(new TypeParameter("T", 0, wrapper.Scope, wrapper));
        _ = built.Model.RegisterType(owner);
        _ = built.Model.RegisterType(wrapper);
    }

    [Fact]
    public void DirectRecursionWithNestedUnion_ReportsTheGrowingCall()
    {
        var grow = Method("Grow", 1);
        var parameter = grow.TypeParametersList[0];
        Call(grow, built.Type("Int32"));
        var argument = Union(Wrap(parameter), built.Type("String"));
        Call(grow, argument);
        var site = HandBuiltModel.Node(17);
        built.Model.ConstructorConstraintClosures.RecordMethod(grow, [argument], TypeSubstitution.ForMethod(grow, [argument]), site);

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        var error = Assert.Single(diagnostics.Admitted);
        Assert.Equal(BackendDiagnostics.UnboundedSpecialization.Number, error.Number);
        Assert.Equal(17, Assert.IsType<SourceRange>(error.Location).Offset);
        Assert.Equal(PipelineStage.Backend, error.Stage);
        Assert.Contains("Grow<", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnInstantiationOfASpecializedTypeNeedingALargerOneOfItself_IsReported()
    {
        var grow = HandBuiltModel.Class("Grow<>");
        var parameter = new TypeParameter("T", 0, grow.Scope, grow);
        grow.TypeParametersList.Add(parameter);
        _ = built.Model.RegisterType(grow);
        _ = Union(parameter, built.Type("String"));
        _ = built.Interner.GetOrCreateConstructedType(grow, [built.Type("Int32")]);
        _ = built.Interner.GetOrCreateConstructedType(grow, [Wrap(parameter)]);

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Equal(BackendDiagnostics.UnboundedSpecialization.Number, Assert.Single(diagnostics.Admitted).Number);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GrowthThroughAConditionedMember_ReportsOnlyIfTheNewArgumentStillAdmitsIt(bool valueWrapper)
    {
        var grow = HandBuiltModel.Class("Grow<>");
        var parameter = new TypeParameter("T", 0, grow.Scope, grow);
        grow.TypeParametersList.Add(parameter);
        _ = built.Model.RegisterType(grow);
        _ = Union(parameter, built.Type("String"));
        var seed = HandBuiltModel.Struct("Seed");
        _ = built.Interner.GetOrCreateConstructedType(grow, [seed]);

        var condition = RequireStructForCheck(grow, parameter);
        MemberType container = valueWrapper ? HandBuiltModel.Struct("ValueWrap<>") : wrapper;
        if(valueWrapper)
        {
            container.TypeParametersList.Add(new TypeParameter("K", 0, container.Scope, container));
            _ = built.Model.RegisterType(container);
        }

        var nested = built.Interner.GetOrCreateConstructedType(container, [condition]);
        _ = built.Interner.GetOrCreateConstructedType(grow, [nested]);

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Equal(valueWrapper ? [BackendDiagnostics.UnboundedSpecialization.Number] : [], diagnostics.Admitted.Select(error => error.Number));
        if(!valueWrapper)
        {
            var closed = built.Interner.GetOrCreateConstructedType(container, [seed]);
            Assert.Collection(UnionSpecialization.InstancesOf(grow),
                instance => Assert.Same(seed, Assert.Single(instance.TypeArguments)),
                instance => Assert.Same(closed, Assert.Single(instance.TypeArguments)));
        }
    }

    [Fact]
    public void AForwardedArgumentCanEndGrowthAfterSeveralAdmittedClosings()
    {
        var grow = HandBuiltModel.Class("Grow<,,,>");
        var t = new TypeParameter("T", 0, grow.Scope, grow);
        var u = new TypeParameter("U", 1, grow.Scope, grow);
        var v = new TypeParameter("V", 2, grow.Scope, grow);
        var previous = new TypeParameter("Previous", 3, grow.Scope, grow);
        grow.TypeParametersList.AddRange([t, u, v, previous]);
        _ = built.Model.RegisterType(grow);
        _ = Union(v, built.Type("String"));

        var seed = HandBuiltModel.Struct("Seed");
        var text = built.Type("String");
        var condition = RequireStructForCheck(grow, t);
        _ = built.Interner.GetOrCreateConstructedType(grow, [seed, seed, text, seed]);
        _ = built.Interner.GetOrCreateConstructedType(grow, [u, v, Wrap(v), condition]);

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Empty(diagnostics.Admitted);
        Assert.Equal([seed, seed, text], UnionSpecialization.InstancesOf(grow).Select(instance => instance.TypeArguments[0]));
    }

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

    // Every reordered copy of Grow has a longer name than the copy of the declaration between, whatever that one is called.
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
            // Grows once where Grow does, into a copy that no member grows again.
            var solo = Generic("Solo", 1);
            _ = built.Interner.GetOrCreateConstructedType(grow, [built.Interner.GetOrCreateConstructedType(solo, [admitted]), .. parameters.Skip(1)]);
        }

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Equal(BackendDiagnostics.UnboundedSpecialization.Number, Assert.Single(diagnostics.Admitted).Number);
        var names = UnionSpecialization.InstancesOf(grow).Select(copy => $"{grow.NamespaceName}.{UnionSpecialization.Name(copy)}".Length).ToList();
        Assert.InRange(names.Max(), LongestName - "Wrap<>".Length + 1, LongestName);
        // Each growth takes nine steps and each step finds a copy for every member. One more member's worth is room for finding the way.
        Assert.InRange(names.Count, 1, LongestName / "Wrap<>".Length * parameters.Count * (reordering + 2));
    }

    [Theory]
    [InlineData(1023, false)]
    [InlineData(1024, true)]
    public void ACopyIsRefusedOnlyWhereItsNameWithItsNamespaceIsLongerThanDotNetAllows(int length, bool refused)
    {
        var grow = Generic("Grow", 1);
        var argument = HandBuiltModel.Class(new string('A', length - $"{grow.NamespaceName}.Grow__{grow.NamespaceName}_".Length));
        var closed = built.Interner.GetOrCreateConstructedType(grow, [argument]);

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Equal(length, $"{grow.NamespaceName}.{UnionSpecialization.Name(closed)}".Length);
        Assert.Equal(refused ? [BackendDiagnostics.UnboundedSpecialization.Number] : [], diagnostics.Admitted.Select(error => error.Number));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void LongTupleElementNames_AreRefusedOnlyWhereTheCopyKeepsThem(bool shared, bool refused)
    {
        var grow = Generic("Grow", 1);
        var tuple = built.Interner.GetOrCreateTupleType([built.Type("Int32"), built.Type("String")]);
        _ = built.Interner.GetOrCreateConstructedType(grow, [new NamedTupleType(tuple, [new string('a', 600), new string('b', 600)])]);
        if(shared)
        {
            _ = built.Interner.GetOrCreateConstructedType(grow, [tuple]);
        }

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Empty(diagnostics.Admitted);
        Assert.Equal(refused, UnionSpecialization.RefusesNames(built.Model, diagnostics));
        Assert.Equal(refused ? [BackendDiagnostics.UnboundedSpecialization.Number] : [], diagnostics.Admitted.Select(error => error.Number));
    }

    [Theory]
    [InlineData("a field", true)]
    [InlineData("a copied method that is called", true)]
    [InlineData("a copied method that is not called", false)]
    [InlineData("nothing", false)]
    public void ATypeNeedingItselfOverItsOwnNestedType_IsReportedOnlyWhereEmittedCodeWritesIt(string writer, bool reported)
    {
        var grow = HandBuiltModel.Class("Grow<>");
        var parameter = new TypeParameter("T", 0, grow.Scope, grow);
        grow.TypeParametersList.Add(parameter);
        var node = new ClassType("Node", "Probe", grow.Scope, grow, null);
        grow.NestedTypes.Add(node);
        _ = built.Model.RegisterType(grow);
        _ = built.Model.RegisterType(node);
        _ = Union(parameter, built.Type("String"));
        _ = built.Interner.GetOrCreateConstructedType(grow, [built.Type("Int32")]);
        var growing = built.Interner.GetOrCreateConstructedType(grow, [node]);
        if(writer == "a field")
        {
            grow.FieldsList.Add(new Field("Next", growing, default, new MemberModifiers()) { DeclaringType = grow });
        }
        else if(writer != "nothing")
        {
            var copied = new Method("Copied", growing, [], new MemberModifiers()) { DeclaringType = grow, Scope = new Scope(grow.Scope) };
            copied.TypeParametersList.Add(new TypeParameter("K", 0, copied.Scope, null) { DeclaringMethod = copied });
            grow.MethodsList.Add(copied);
            _ = Union(copied.TypeParametersList[0], built.Type("String"));
            if(writer == "a copied method that is called")
            {
                Call(copied, built.Type("Int32"));
            }
        }

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Equal(reported ? [BackendDiagnostics.UnboundedSpecialization.Number] : [], diagnostics.Admitted.Select(error => error.Number));
    }

    [Fact]
    public void AUnionOverACopyNoEmittedCodeWrites_IsNotDeclared()
    {
        var grow = HandBuiltModel.Class("Grow<>");
        var parameter = new TypeParameter("T", 0, grow.Scope, grow);
        grow.TypeParametersList.Add(parameter);
        var node = new ClassType("Node", "Probe", grow.Scope, grow, null);
        grow.NestedTypes.Add(node);
        _ = built.Model.RegisterType(grow);
        _ = built.Model.RegisterType(node);
        var text = built.Type("String");
        var closed = built.Interner.GetOrCreateConstructedType(grow, [built.Type("Int32")]);
        var growing = built.Interner.GetOrCreateConstructedType(grow, [node]);
        _ = Union(parameter, text);
        _ = Union(node, text);
        _ = Union(nodeOf(growing), text);

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Empty(diagnostics.Admitted);
        Assert.Equal([closed], UnionSpecialization.InstancesOf(grow));
        var unions = built.Interner.UnionTypes.Where(union => TypeParameterReach.Carried(union).Count == 0).ToLookup(UnionSpecialization.NamesOnlyCopies);
        var missing = built.Interner.GetOrCreateConstructedType(grow, [nodeOf(closed)]);
        Assert.Equal([Union(built.Type("Int32"), text), Union(nodeOf(closed), text)], unions[true]);
        Assert.Equal([Union(nodeOf(missing), text)], unions[false]);

        ConstructedType nodeOf(ConstructedType enclosing)
        {
            return built.Interner.GetOrCreateConstructedType(node, [], enclosing);
        }
    }

    [Fact]
    public void GrowthThroughTheSamePackElement_ReportsTheTypeUse()
    {
        var (grow, pack) = PackClass(length: 1);
        var growing = Pack(Wrap(pack.ElementAt(0)));
        _ = built.Interner.GetOrCreateConstructedType(grow, [Pack(built.Type("Int32"))]);
        _ = built.Interner.GetOrCreateConstructedType(grow, [growing]);
        built.Model.ConstructorConstraintClosures.RecordType(grow, [growing], HandBuiltModel.Node(23));

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        var error = Assert.Single(diagnostics.Admitted);
        Assert.Equal(BackendDiagnostics.UnboundedSpecialization.Number, error.Number);
        Assert.Equal(23, Assert.IsType<SourceRange>(error.Location).Offset);
        Assert.Contains("Grow<[Wrap<Ts[0]>]>", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void GrowthThroughAnOpenPackSpread_ReportsTheTypeUse()
    {
        var (grow, pack) = OpenPackClass();
        var integer = built.Type("Int32");
        var nested = Wrap(Pack(new SpreadType(pack)));
        IReadOnlyList<IMistType> growing = [nested, Pack(nested)];
        _ = built.Interner.GetOrCreateConstructedType(grow, [integer, Pack(integer)]);
        _ = built.Interner.GetOrCreateConstructedType(grow, growing);
        built.Model.ConstructorConstraintClosures.RecordType(grow, growing, HandBuiltModel.Node(31));

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        var error = Assert.Single(diagnostics.Admitted);
        Assert.Equal(BackendDiagnostics.UnboundedSpecialization.Number, error.Number);
        Assert.Equal(31, Assert.IsType<SourceRange>(error.Location).Offset);
        Assert.Contains("Grow<", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void GrowthFromAnOpenPackThatIsReset_Closes()
    {
        var (grow, pack) = OpenPackClass();
        var integer = built.Type("Int32");
        var stringType = built.Type("String");
        _ = built.Interner.GetOrCreateConstructedType(grow, [integer, Pack(integer, stringType)]);
        _ = built.Interner.GetOrCreateConstructedType(grow, [Wrap(Pack(new SpreadType(pack))), Pack()]);

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Empty(diagnostics.Admitted);
        Assert.Equal(3, UnionSpecialization.InstancesOf(grow).Count);
    }

    [Fact]
    public void GrowthFromAPackElementThatIsReset_Closes()
    {
        var (grow, pack) = PackClass(length: 2);
        _ = built.Interner.GetOrCreateConstructedType(grow, [Pack(built.Type("Int32"), built.Type("Boolean"))]);
        _ = built.Interner.GetOrCreateConstructedType(grow, [Pack(Wrap(pack.ElementAt(1)), built.Type("String"))]);

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Empty(diagnostics.Admitted);
        Assert.Equal(3, UnionSpecialization.InstancesOf(grow).Count);
    }

    [Fact]
    public void FixedWidthRecursionWithoutAUnion_IsLeftToTheClr()
    {
        var (grow, pack) = PackClass(length: 1, specializes: false);
        _ = built.Interner.GetOrCreateConstructedType(grow, [Pack(built.Type("Int32"))]);
        _ = built.Interner.GetOrCreateConstructedType(grow, [Pack(Wrap(pack.ElementAt(0)))]);

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Empty(diagnostics.Admitted);
        Assert.False(UnionSpecialization.Specializes(grow));
    }

    [Fact]
    public void MutualRecursionThroughDifferentPositions_ReportsGrowth()
    {
        var first = Method("First", 2);
        var second = Method("Second", 2);
        var a = first.TypeParametersList[0];
        var b = second.TypeParametersList[1];
        Call(first, built.Type("Int32"), built.Type("String"));
        Call(second, built.Type("String"), Wrap(a));
        Call(first, Union(b, built.Type("String")), built.Type("Int32"));

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Equal(BackendDiagnostics.UnboundedSpecialization.Number, Assert.Single(diagnostics.Admitted).Number);
    }

    [Fact]
    public void ARecursionThatOnlyAccumulatesUnionConstituents_Closes()
    {
        var grow = Method("Grow", 1);
        Call(grow, built.Type("Int32"));
        Call(grow, Union(grow.TypeParametersList[0], built.Type("String")));

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Empty(diagnostics.Admitted);
        Assert.Equal(2, UnionSpecialization.InstancesOf(grow).Count);
    }

    [Fact]
    public void GrowthAcrossParametersThatAreReset_Closes()
    {
        var grow = Method("Grow", 2);
        Call(grow, built.Type("Int32"), built.Type("Boolean"));
        Call(grow, Wrap(grow.TypeParametersList[1]), built.Type("String"));

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Empty(diagnostics.Admitted);
        Assert.Equal(3, UnionSpecialization.InstancesOf(grow).Count);
    }

    [Fact]
    public void FourNestedUnionsThroughDistinctMethods_Closes()
    {
        var methods = Enumerable.Range(0, 5).Select(i => Method($"M{i}", 1)).ToArray();
        Call(methods[0], built.Type("Int32"));

        for(var i = 1; i < methods.Length; i++)
        {
            Call(methods[i], Union(Wrap(methods[i - 1].TypeParametersList[0]), built.Type("String")));
        }

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Empty(diagnostics.Admitted);
        Assert.All(methods, method => Assert.Single(UnionSpecialization.InstancesOf(method)));
    }

    [Fact]
    public void ManyIndependentInstances_AreNotAnEndlessFamily()
    {
        var use = Method("Use", 1);

        for(var i = 0; i < 300; i++)
        {
            Call(use, built.Type($"Type{i}"));
        }

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Empty(diagnostics.Admitted);
        Assert.Equal(300, UnionSpecialization.InstancesOf(use).Count);
    }

    [Fact]
    public void NonSpecializedRecursion_IsLeftToTheClr()
    {
        var grow = Method("Grow", 1, specializes: false);
        Call(grow, built.Type("Int32"));
        Call(grow, Wrap(grow.TypeParametersList[0]));

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Empty(diagnostics.Admitted);
        Assert.False(UnionSpecialization.Specializes(grow));
    }

    [Fact]
    public void AnUninstantiatedCycle_DoesNotReachAnEndlessFamily()
    {
        var grow = Method("Grow", 1);
        Call(grow, Wrap(grow.TypeParametersList[0]));

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Empty(diagnostics.Admitted);
        Assert.Empty(UnionSpecialization.InstancesOf(grow));
    }

    private Method Method(string name, int arity, bool specializes = true)
    {
        var method = new Method(name, built.Type("Int32"), [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = owner,
            Scope = new Scope(owner.Scope),
        };
        owner.MethodsList.Add(method);

        for(var i = 0; i < arity; i++)
        {
            method.TypeParametersList.Add(new TypeParameter($"T{i}", i, method.Scope, null));

            if(specializes)
            {
                _ = Union(method.TypeParametersList[i], built.Type("String"));
            }
        }

        return method;
    }

    private TypeParameter RequireStructForCheck(ClassType owner, TypeParameter parameter)
    {
        return Condition(owner, parameter, new KeywordConstraint(TypeParameterConstraintKind.Struct));
    }

    private ClassType Generic(string name, int arity)
    {
        var type = HandBuiltModel.Class($"{name}<{new string(',', arity - 1)}>");
        type.TypeParametersList.AddRange(Enumerable.Range(0, arity).Select(ordinal => new TypeParameter($"T{ordinal}", ordinal, type.Scope, type)));
        _ = built.Model.RegisterType(type);
        _ = Union(type.TypeParametersList[^1], built.Type("String"));
        return type;
    }

    private TypeParameter Condition(ClassType owner, TypeParameter parameter, TypeParameterConstraint constraint)
    {
        var condition = new TypeParameter(parameter.Name, parameter.Ordinal, owner.Scope, owner) { EnclosingParameter = parameter };
        condition.ConstraintsList.Add(constraint);
        var check = new Method("Check", built.Type("Int32"), [], new MemberModifiers()) { DeclaringType = owner };
        check.EnclosingConditions.Add(condition);
        owner.MethodsList.Add(check);
        return condition;
    }

    private (ClassType Type, TypeParameter Pack) PackClass(int length, bool specializes = true)
    {
        var type = HandBuiltModel.Class("Grow<>");
        var pack = new TypeParameter("Ts", 0, type.Scope, type)
        {
            PackKind = TypePackKind.Bracketed,
            PackLength = length,
            IsDependent = true,
        };
        type.TypeParametersList.Add(pack);
        _ = built.Model.RegisterType(type);
        if(specializes)
        {
            _ = Union(pack.ElementAt(0), built.Type("String"));
        }

        return (type, pack);
    }

    private (ClassType Type, TypeParameter Pack) OpenPackClass()
    {
        wrapper.TypeParametersList[0].PackKind = TypePackKind.Unbracketed;
        var type = HandBuiltModel.Class("Grow<,>");
        var parameter = new TypeParameter("T", 0, type.Scope, type);
        var pack = new TypeParameter("Ts", 1, type.Scope, type) { PackKind = TypePackKind.Unbracketed, IsDependent = true };
        type.TypeParametersList.AddRange([parameter, pack]);
        _ = built.Model.RegisterType(type);
        _ = Union(parameter, built.Type("String"));
        return (type, pack);
    }

    private IMistType Pack(params IMistType[] elements)
    {
        return built.Interner.LiftPack(built.Type("Type"), new TypePackValue(elements));
    }

    private IMistType Wrap(IMistType type)
    {
        return built.Interner.GetOrCreateConstructedType(wrapper, [type]);
    }

    private IMistType Union(params IMistType[] types)
    {
        return built.Interner.GetOrCreateUnionType(types);
    }

    private void Call(Method method, params IMistType[] arguments)
    {
        built.Model.GenericCalls.Record(method, arguments);
    }
}