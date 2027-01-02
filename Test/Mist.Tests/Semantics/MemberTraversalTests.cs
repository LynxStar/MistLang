using System.Reflection;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class MemberTraversalTests
{
    [Fact]
    [Trait("Tier", "1")]
    public void TraversalComesOnlyFromTheSelectedAssembly()
    {
        var selected = typeof(MemberTraversalTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        Assert.Equal(selected, typeof(MemberTraversal).Assembly.GetName().Name);
        if(selected != "Mist.Core")
        {
            Assert.Null(typeof(TypeMemberLookup).Assembly.GetType(typeof(MemberTraversal).FullName!));
        }
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, true, true, false)]
    [InlineData(true, true, false, true)]
    [InlineData(false, true, true, true)]
    [InlineData(true, false, true, true)]
    public void OnlyAmbientConcreteReceiversSkipAmbientInterfaces(bool concrete, bool ambientReceiver, bool ambientBase, bool searches)
    {
        MemberType receiver = concrete ? HandBuiltModel.Class("Receiver") : Shape("Receiver");
        receiver.Assembly = ambientReceiver ? MistAssembly.Ambient : MistAssembly.Synthetic;
        var shape = Shape("IShape<>");
        shape.Assembly = ambientBase ? MistAssembly.Ambient : MistAssembly.Synthetic;

        Assert.Equal(searches, MemberTraversal.Searches(receiver, shape));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    public void RevisitOnlyProjectsMethodsAlongEligibleClosings(bool parameter, bool instances, bool revisit)
    {
        var shape = Shape("IShape<>");
        var first = new ConstructedType(shape, [HandBuiltModel.Class("A")]);
        var second = new ConstructedType(shape, [HandBuiltModel.Class("B")]);
        var branch = Shape("Branch");
        branch.BaseAbstractTypes.AddRange([first, first, second]);
        shape.BaseAbstractTypes.Add(new ConstructedType(shape, [branch]));
        MistType root;
        if(parameter)
        {
            var constrained = new TypeParameter("T", 0, new Scope(null), null);
            constrained.ConstraintsList.Add(new TypeConstraint(branch));
            root = constrained;
        }
        else
        {
            var concrete = HandBuiltModel.Class("Root");
            concrete.BaseAbstractTypes.Add(branch);
            root = concrete;
        }

        var trace = new Trace();
        MemberTraversal.Gather(root, true, instances, trace);

        Assert.Equal([root, branch, shape], trace.Names);
        Assert.Equal(trace.Names, trace.State);
        Assert.Equal(revisit ? 4 : 3, trace.Methods.Count);
        Assert.Same(first, Assert.Single(trace.Methods[2].Path));
        Assert.False(trace.Methods[2].InstanceOnly);
        if(revisit)
        {
            Assert.Same(second, Assert.Single(trace.Methods[3].Path));
            Assert.Equal(!parameter, trace.Methods[3].InstanceOnly);
        }
    }

    [Fact]
    [Trait("Tier", "2")]
    public void DeclaredBasePrecedesAbstractBasesAndTheirChildrenWaitForTheNextDepth()
    {
        var shared = Shape("Shared");
        var ancestor = HandBuiltModel.Class("Ancestor");
        var parent = HandBuiltModel.Class("Base", ancestor);
        parent.BaseAbstractTypes.Add(shared);
        var root = HandBuiltModel.Class("Root", parent);
        root.BaseAbstractTypes.AddRange([Shape("Sibling"), shared]);
        var trace = new Trace();

        MemberTraversal.Gather(root, true, true, trace);

        Assert.Equal([root, parent, root.BaseAbstractTypes[0], shared, ancestor], trace.Names);
        Assert.Equal([0, 1, 1, 1, 2], trace.Methods.Select(visit => visit.Depth));
        Assert.DoesNotContain(root, trace.Resolved);
        Assert.Contains(ancestor, trace.Resolved);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyInterfaceLookupReachesAnExplicitClrSlot(bool concrete)
    {
        var shape = Shape("IShape<>");
        shape.Assembly = MistAssembly.Ambient;
        var method = new Method("Read", ErrorType.Instance, [], new MemberModifiers { Accessibility = Accessibility.Public });
        shape.MethodsList.Add(method);
        MemberType receiver = concrete ? HandBuiltModel.Class("Receiver") : Shape("Receiver");
        receiver.Assembly = MistAssembly.Ambient;
        receiver.BaseAbstractTypes.Add(new ConstructedType(shape, [receiver]));

        var found = TypeMemberLookup.Find(receiver, LookupRequest.Member("Read", MemberVisibility.InstanceOnly, null));

        if(concrete)
        {
            _ = Assert.IsType<NotFoundResult>(found);
        }
        else
        {
            Assert.Same(method, Assert.Single(Assert.IsType<MethodGroupResult>(found).Methods));
        }
    }

    [Fact]
    [Trait("Tier", "2")]
    public void EnumRuntimeMethodsRespectInheritedPrivacy()
    {
        var runtime = HandBuiltModel.Class("Enum");
        var method = new Method("Read", ErrorType.Instance, [], new MemberModifiers { Accessibility = Accessibility.Public });
        runtime.MethodsList.Add(method);
        runtime.MethodsList.Add(new Method("Read", ErrorType.Instance, [], new MemberModifiers { Accessibility = Accessibility.Private }));
        var enumeration = new EnumType("Flag", "Probe", new Scope(null), null, null) { AmbientBase = () => runtime };
        var request = LookupRequest.Member("Read", MemberVisibility.InstanceOnly, null);

        var found = Assert.IsType<MethodGroupResult>(TypeMemberLookup.Find(enumeration, request));

        Assert.Same(method, Assert.Single(found.Methods));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void TypeOnlyLookupReadsNestedNamesWithoutForcingOwedDeclarations()
    {
        var parent = HandBuiltModel.Class("Parent");
        var nested = HandBuiltModel.Class("Inner");
        parent.NestedTypes.Add(nested);
        parent.Owe(MemberParts.Declarations);

        var result = TypeMemberLookup.Find(HandBuiltModel.Class("Derived", parent), new LookupRequest("Inner", MemberVisibility.None, null));

        Assert.Same(nested, Assert.IsType<TypeResult>(result).Type);
        Assert.True(parent.OwesDeclarations);
    }

    private static AbstractType Shape(string name)
    {
        return new AbstractType(name, "Probe", new Scope(null), null, null);
    }

    private sealed class Trace : IMemberTraversalAdapter
    {
        public List<IMistType> Names { get; } = [];
        public List<IMistType> State { get; } = [];
        public List<IMistType> Resolved { get; } = [];
        public List<(int Depth, IReadOnlyList<IConstructedType> Path, bool InstanceOnly)> Methods { get; } = [];

        public IEqualityComparer<IMistType> IdentityComparer => ReferenceEqualityComparer.Instance;
        public IReadOnlyList<IMistType> EmptyAncestors { get; } = [];
        public IReadOnlyList<IConstructedType> EmptyPath => [];

        public IMistType Definition(IMistType edge)
        {
            return (edge as IConstructedType)?.Definition ?? edge;
        }

        public bool OwesDeclarations(IMistType type)
        {
            return false;
        }

        public IMistType? RuntimeBase(IEnumType type)
        {
            throw new InvalidOperationException();
        }

        public IMistType? ResolveBase(IMistType type)
        {
            Resolved.Add(type);
            return null;
        }

        public IReadOnlyList<IConstructedType> Append(IReadOnlyList<IConstructedType> path, IConstructedType construction)
        {
            return [.. path, construction];
        }

        public IMistType Close(IReadOnlyList<IConstructedType> path, IConstructedType construction)
        {
            return construction;
        }

        public bool SameContext(IMistType left, IMistType right)
        {
            return ReferenceEquals(left, right);
        }

        public bool ComparesSlots(IMistType left, IMistType right)
        {
            return false;
        }

        public void AddTypeNames(IMistType type, int depth, IReadOnlyList<IConstructedType> path)
        {
            Names.Add(type);
        }

        public void AddState(IMistType type, int depth, IReadOnlyList<IConstructedType> path)
        {
            State.Add(type);
        }

        public void AddMethods(IMistType type, int depth, IReadOnlyList<IConstructedType> path, bool instanceOnly)
        {
            Methods.Add((depth, path, instanceOnly));
        }
    }
}