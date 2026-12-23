using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class UnionSpecializationGrowthTests
{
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
        _ = Union(NodeOf(growing), text);

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Empty(diagnostics.Admitted);
        Assert.Equal([closed], UnionSpecialization.InstancesOf(grow));
        var unions = built.Interner.UnionTypes.Where(union => TypeParameterReach.Carried(union).Count == 0).ToLookup(UnionSpecialization.NamesOnlyCopies);
        var missing = built.Interner.GetOrCreateConstructedType(grow, [NodeOf(closed)]);
        Assert.Equal([Union(built.Type("Int32"), text), Union(NodeOf(closed), text)], unions[true]);
        Assert.Equal([Union(NodeOf(missing), text)], unions[false]);

        ConstructedType NodeOf(ConstructedType enclosing)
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