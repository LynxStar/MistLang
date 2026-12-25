using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Scaffolding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class WithBlockResolutionTests
{
    private readonly BindingFragments fragment = new();

    [Theory]
    [InlineData(false, "Missing")]
    [InlineData(true, "Missing<>")]
    public void AnUnresolvedAbstractStopsConformance(bool generic, string unresolved)
    {
        var conformer = HandBuiltModel.Class("Logger");
        fragment.Register(conformer);
        var declaration = Block("Logger", "Missing", "GetLabel", "Name");
        if(generic)
        {
            declaration.AbstractTypeArgs = BindingFragments.TypeArguments("Int32");
        }

        Build(declaration);

        var diagnostic = Assert.Single(fragment.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0298", diagnostic.Number.Value);
        Assert.Equal($"The type '{unresolved}' could not be found.", diagnostic.Message);
        Assert.Empty(conformer.ConformancesList);
        Assert.Empty(fragment.Built.Model.ConformancesList);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AClosedClrSlotAndItsFillOfferOneMapping(bool inheritedFill)
    {
        var integer = fragment.Built.Type("Int32");
        var projected = NativeSlotFragments.Projected("Comparer<>");
        var element = DeclarationFragments.Parameter(projected, projected.Scope, "T");
        _ = NativeSlotFragments.Slot(projected, "Compare", NativeSlotKind.Required, integer, parameters: [element, element]);
        var owner = HandBuiltModel.Class("Ints", fragment.Built.Interner.GetOrCreateConstructedType(projected, [integer]));
        var fill = DeclarationFragments.Method(owner, "Compare", integer, integer, integer);
        var conformer = inheritedFill ? HandBuiltModel.Class("Derived", owner) : owner;
        fragment.Register(conformer);
        var contract = OrderContract();

        Build(Block(conformer.Name, contract.Name, "Compare", "Compare"));

        Assert.Empty(fragment.Diagnostics.ToImmutableArray());
        var conformance = Assert.Single(conformer.ConformancesList);
        var mapping = Assert.IsType<MethodMapping>(Assert.Single(conformance.Mappings));
        Assert.Same(fill, mapping.Source);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AProjectedOverrideChainOffersOneMapping(bool mistFill)
    {
        var integer = fragment.Built.Type("Int32");
        var projected = ProjectedComparerWithOverride();
        var conformer = HandBuiltModel.Class("Ints", fragment.Built.Interner.GetOrCreateConstructedType(projected, [integer]));
        var expected = mistFill
            ? DeclarationFragments.Method(conformer, "Compare", integer, integer, integer)
            : Assert.Single(projected.MethodsList);
        fragment.Register(conformer);
        var contract = OrderContract();

        Build(Block("Ints", contract.Name, "Compare", "Compare"));

        Assert.Empty(fragment.Diagnostics.ToImmutableArray());
        var conformance = Assert.Single(conformer.ConformancesList);
        var mapping = Assert.IsType<MethodMapping>(Assert.Single(conformance.Mappings));
        Assert.Same(expected, mapping.Source);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ARefOverridePreservesAnInterveningInOverload(bool generic, bool mistOverride)
    {
        var integer = fragment.Built.Type("Int32");
        var interner = fragment.Built.Interner;
        var root = NativeSlotFragments.Projected("Root<>");
        var rootElement = DeclarationFragments.Parameter(root, root.Scope, "T");
        _ = MethodWithPassing(root, "Compare", integer, rootElement, ByRefDirection.Ref, isNewSlot: true);

        var middle = NativeSlotFragments.Projected(generic ? "Middle<>" : "Middle");
        IMistType middleElement = generic ? DeclarationFragments.Parameter(middle, middle.Scope, "U") : integer;
        middle.BaseType = interner.GetOrCreateConstructedType(root, [middleElement]);
        var input = MethodWithPassing(middle, "Compare", integer, middleElement, ByRefDirection.In, isNewSlot: true);

        var leaf = mistOverride ? HandBuiltModel.Class("Leaf") : NativeSlotFragments.Projected(generic ? "Leaf<>" : "Leaf");
        IMistType leafElement = generic && !mistOverride ? DeclarationFragments.Parameter(leaf, leaf.Scope, "V") : integer;
        leaf.BaseType = generic ? interner.GetOrCreateConstructedType(middle, [leafElement]) : middle;
        var mutable = MethodWithPassing(leaf, "Compare", integer, leafElement, ByRefDirection.Ref);
        var conformer = mistOverride ? leaf
            : HandBuiltModel.Class("Ints", generic ? interner.GetOrCreateConstructedType(leaf, [integer]) : leaf);
        fragment.Register(conformer);

        var contract = new AbstractType("IOrder", "Probe", fragment.Types, null, null);
        _ = MethodWithPassing(contract, "CheckInput", integer, integer, ByRefDirection.In);
        _ = MethodWithPassing(contract, "CheckMutable", integer, integer, ByRefDirection.Ref);
        fragment.Register(contract);

        var declaration = Block(conformer.Name, contract.Name, "Compare", "CheckInput");
        declaration.Mappings = [.. declaration.Mappings, new MemberMappingNode
        {
            SourceName = BindingFragments.Token("Compare"),
            TargetName = BindingFragments.Token("CheckMutable"),
        }];
        Build(declaration);

        Assert.Empty(fragment.Diagnostics.ToImmutableArray());
        var mappings = Assert.Single(conformer.ConformancesList).Mappings;
        Assert.Collection(mappings,
            mapping => Assert.Same(input, Assert.IsType<MethodMapping>(mapping).Source),
            mapping =>
            {
                var method = Assert.IsType<MethodMapping>(mapping);
                Assert.Same(mutable, method.Source);
                var dispatch = Assert.IsType<MappedMethodDispatch>(method.Dispatch);
                Assert.False(dispatch.CastResult);
                var receiver = Assert.IsType<ConstructedType>(dispatch.Receiver);
                Assert.Same(root, receiver.Definition);
                Assert.Same(integer, Assert.Single(receiver.TypeArguments));
            });
    }

    [Fact]
    public void AHiddenClrVirtualMapsToTheVisibleDeclaration()
    {
        var integer = fragment.Built.Type("Int32");
        var interner = fragment.Built.Interner;
        var root = NativeSlotFragments.Projected("Root<>");
        _ = DeclarationFragments.Parameter(root, root.Scope, "T");
        _ = MethodWithPassing(root, "Compare", integer, integer, ByRefDirection.Ref, isNewSlot: true);

        var hidden = NativeSlotFragments.Projected("Hidden<>");
        var hiddenElement = DeclarationFragments.Parameter(hidden, hidden.Scope, "U");
        hidden.BaseType = interner.GetOrCreateConstructedType(root, [hiddenElement]);
        var visible = MethodWithPassing(hidden, "Compare", integer, integer, ByRefDirection.Ref, isNewSlot: true);

        var closing = interner.GetOrCreateConstructedType(hidden, [integer]);
        var conformer = HandBuiltModel.Class("Ints", closing);
        fragment.Register(conformer);
        var contract = new AbstractType("IOrder", "Probe", fragment.Types, null, null);
        _ = MethodWithPassing(contract, "Check", integer, integer, ByRefDirection.Ref);
        fragment.Register(contract);

        Build(Block("Ints", contract.Name, "Compare", "Check"));

        Assert.Empty(fragment.Diagnostics.ToImmutableArray());
        var mapping = Assert.IsType<MethodMapping>(Assert.Single(Assert.Single(conformer.ConformancesList).Mappings));
        Assert.Same(visible, mapping.Source);
        Assert.Equal(new MappedMethodDispatch(closing, false), mapping.Dispatch);
    }

    [Theory]
    [InlineData(ByRefDirection.Ref, ByRefDirection.In)]
    [InlineData(ByRefDirection.None, ByRefDirection.None)]
    public void ACovariantOverrideUsesItsMetadataSlotAndKeepsTheOtherOverload(
        ByRefDirection direction, ByRefDirection otherDirection)
    {
        var integer = fragment.Built.Type("Int32");
        var text = fragment.Built.Type("String");
        var interner = fragment.Built.Interner;
        var root = NativeSlotFragments.Projected("Root<>");
        var rootElement = DeclarationFragments.Parameter(root, root.Scope, "T");
        var obj = fragment.Built.Type("Object");
        _ = MethodWithPassing(root, "Compare", obj, rootElement, direction, isNewSlot: true, token: 1);

        var middle = NativeSlotFragments.Projected("Middle", interner.GetOrCreateConstructedType(root, [integer]));
        var otherType = direction == ByRefDirection.Ref ? integer : obj;
        var input = MethodWithPassing(middle, "Compare", text, otherType, otherDirection, isNewSlot: true);
        var leaf = NativeSlotFragments.Projected("Leaf", middle);
        var selected = MethodWithPassing(leaf, "Compare", text, integer, direction, nativeOverride: (root, 1));

        var conformer = HandBuiltModel.Class("Ints", leaf);
        fragment.Register(conformer);
        var contract = new AbstractType("IOrder", "Probe", fragment.Types, null, null);
        _ = MethodWithPassing(contract, "Selected", text, integer, direction);
        _ = MethodWithPassing(contract, "Input", text, otherType, otherDirection);
        fragment.Register(contract);

        var declaration = Block("Ints", contract.Name, "Compare", "Selected");
        declaration.Mappings = [.. declaration.Mappings, new MemberMappingNode
        {
            SourceName = BindingFragments.Token("Compare"),
            TargetName = BindingFragments.Token("Input"),
        }];
        Build(declaration);

        Assert.Empty(fragment.Diagnostics.ToImmutableArray());
        var mappings = Assert.Single(conformer.ConformancesList).Mappings;
        Assert.Collection(mappings,
            mapping =>
            {
                var method = Assert.IsType<MethodMapping>(mapping);
                Assert.Same(selected, method.Source);
                var dispatch = Assert.IsType<MappedMethodDispatch>(method.Dispatch);
                Assert.True(dispatch.CastResult);
                var receiver = Assert.IsType<ConstructedType>(dispatch.Receiver);
                Assert.Same(root, receiver.Definition);
                Assert.Same(integer, Assert.Single(receiver.TypeArguments));
            },
            mapping => Assert.Same(input, Assert.IsType<MethodMapping>(mapping).Source));
    }

    [Theory]
    [InlineData("String", ByRefDirection.None, ByRefDirection.None)]
    [InlineData("Int32", ByRefDirection.Ref, ByRefDirection.None)]
    [InlineData("Int32", ByRefDirection.Ref, ByRefDirection.In)]
    public void DifferentReturnsCanSelectOneOfTwoClrOverloadsWithTheSameClosedParameters(
        string otherReturnType, ByRefDirection returnPassing, ByRefDirection otherReturnPassing)
    {
        var integer = fragment.Built.Type("Int32");
        var otherReturn = fragment.Built.Type(otherReturnType);
        var interner = fragment.Built.Interner;
        var root = NativeSlotFragments.Projected("Root<>");
        var element = DeclarationFragments.Parameter(root, root.Scope, "T");
        var rootSlot = MethodWithPassing(root, "Compare", integer, element, ByRefDirection.Ref, isNewSlot: true, returnPassing: returnPassing);
        var fixedSlot = MethodWithPassing(root, "Compare", otherReturn, integer, ByRefDirection.Ref, isNewSlot: true, returnPassing: otherReturnPassing);
        var leaf = NativeSlotFragments.Projected("Leaf<>");
        var leafElement = DeclarationFragments.Parameter(leaf, leaf.Scope, "U");
        leaf.BaseType = interner.GetOrCreateConstructedType(root, [leafElement]);
        var selected = MethodWithPassing(leaf, "Compare", integer, leafElement, ByRefDirection.Ref, returnPassing: returnPassing);
        var conformer = HandBuiltModel.Class("Ints", interner.GetOrCreateConstructedType(leaf, [integer]));
        fragment.Register(conformer);
        var contract = new AbstractType("IOrder", "Probe", fragment.Types, null, null);
        _ = MethodWithPassing(contract, "Check", integer, integer, ByRefDirection.Ref, returnPassing: returnPassing);
        _ = MethodWithPassing(contract, "Other", otherReturn, integer, ByRefDirection.Ref, returnPassing: otherReturnPassing);
        fragment.Register(contract);
        var declaration = Block(conformer.Name, contract.Name, "Compare", "Check");
        declaration.Mappings = [.. declaration.Mappings, new MemberMappingNode
        {
            SourceName = BindingFragments.Token("Compare"),
            TargetName = BindingFragments.Token("Other"),
        }];

        Build(declaration);

        Assert.Empty(fragment.Diagnostics.ToImmutableArray());
        Assert.Collection(Assert.Single(conformer.ConformancesList).Mappings,
            member => assertDispatch(member, selected, rootSlot),
            member => assertDispatch(member, fixedSlot, fixedSlot));

        void assertDispatch(MemberMapping member, Method source, Method openSlot)
        {
            var mapping = Assert.IsType<MethodMapping>(member);
            Assert.Same(source, mapping.Source);
            var dispatch = Assert.IsType<MappedMethodDispatch>(mapping.Dispatch);
            Assert.Same(openSlot, dispatch.OpenSlot);
            Assert.False(dispatch.CastResult);
            var receiver = Assert.IsType<ConstructedType>(dispatch.Receiver);
            Assert.Same(root, receiver.Definition);
            Assert.Same(integer, Assert.Single(receiver.TypeArguments));
        }
    }

    [Fact]
    public void TwoMistFillsOfOneClrSlotMapToTheNearerMember()
    {
        var integer = fragment.Built.Type("Int32");
        var projected = NativeSlotFragments.Projected("Comparer<>");
        var element = DeclarationFragments.Parameter(projected, projected.Scope, "T");
        _ = NativeSlotFragments.Slot(projected, "Compare", NativeSlotKind.Required, integer, parameters: [element, element]);
        var middle = HandBuiltModel.Class("Middle<>");
        var middleElement = DeclarationFragments.Parameter(middle, middle.Scope, "U");
        middle.BaseType = fragment.Built.Interner.GetOrCreateConstructedType(projected, [middleElement]);
        _ = DeclarationFragments.Method(middle, "Compare", integer, middleElement, middleElement);
        var conformer = HandBuiltModel.Class("Ints", fragment.Built.Interner.GetOrCreateConstructedType(middle, [integer]));
        var nearest = DeclarationFragments.Method(conformer, "Compare", integer, integer, integer);
        fragment.Register(conformer);
        var contract = OrderContract();

        Build(Block("Ints", contract.Name, "Compare", "Compare"));

        Assert.Empty(fragment.Diagnostics.ToImmutableArray());
        var conformance = Assert.Single(conformer.ConformancesList);
        var mapping = Assert.IsType<MethodMapping>(Assert.Single(conformance.Mappings));
        Assert.Same(nearest, mapping.Source);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DistinctOverloadsThatMatchAfterClosingAreStillAmbiguous(bool projectedOverride)
    {
        var integer = fragment.Built.Type("Int32");
        ClassType methods;
        if(projectedOverride)
        {
            methods = ProjectedComparerWithOverride(includeOverload: true);
        }
        else
        {
            methods = HandBuiltModel.Class("Methods<>");
            var element = DeclarationFragments.Parameter(methods, methods.Scope, "T");
            _ = BindingFragments.Member(methods, "Compare", integer, element, element);
            _ = BindingFragments.Member(methods, "Compare", integer, integer, integer);
        }

        var conformer = HandBuiltModel.Class("Ints", fragment.Built.Interner.GetOrCreateConstructedType(methods, [integer]));
        fragment.Register(conformer);
        var contract = OrderContract();

        Build(Block("Ints", contract.Name, "Compare", "Compare"));

        Assert.Equal("MIST0402", Assert.Single(fragment.Diagnostics.ToImmutableArray()).Number.Value);
        var conformance = Assert.Single(conformer.ConformancesList);
        Assert.Empty(conformance.Mappings);
        Assert.Equal(["Compare"], conformance.UnresolvedTargets);
    }

    [Fact]
    public void AMappingOntoAClosedSlotKeepsTheSlotTheAbstractDeclares()
    {
        var integer = fragment.Built.Type("Int32");
        var conformer = HandBuiltModel.Class("Ints");
        _ = DeclarationFragments.Method(conformer, "Compare", integer, integer);
        fragment.Register(conformer);
        var contract = new AbstractType("IOrder<>", "Probe", fragment.Types, null, null);
        var slot = BindingFragments.Member(contract, "Compare", integer, DeclarationFragments.Parameter(contract, contract.Scope, "T"));
        fragment.Register(contract);
        var declaration = Block("Ints", "IOrder", "Compare", "Compare");
        declaration.AbstractTypeArgs = BindingFragments.TypeArguments("Int32");

        Build(declaration);

        Assert.Empty(fragment.Diagnostics.ToImmutableArray());
        var mapping = Assert.IsType<MethodMapping>(Assert.Single(Assert.Single(conformer.ConformancesList).Mappings));
        Assert.Same(integer, Assert.Single(mapping.Target.ParametersList).Type);
        Assert.Same(slot, mapping.DeclaredSlot);
    }

    [Theory]
    [InlineData("Int32", "String")]
    [InlineData("Int32")]
    [InlineData]
    public void AMappingOntoAPackSlotTakesOneParameterForEachElementOfThePack(params string[] elements)
    {
        var text = fragment.Built.Type("String");
        var contract = new AbstractType("IRun<>", "Probe", fragment.Types, null, null);
        var pack = DeclarationFragments.Parameter(contract, contract.Scope, "TArgs");
        pack.PackKind = TypePackKind.Unbracketed;
        var slot = BindingFragments.Member(contract, "Run", text);
        slot.ParametersList.Add(new Parameter("args", new TupleType([new SpreadType(pack)])) { IsFlattened = true });
        fragment.Register(contract);
        var conformer = HandBuiltModel.Class("Runner");
        var types = elements.Select(name => (IMistType)fragment.Built.Type(name)).ToArray();
        var other = BindingFragments.Member(conformer, "Other", text, types);
        fragment.Register(conformer);
        var declaration = Block("Runner", "IRun", "Other", "Run");
        declaration.AbstractTypeArgs = elements.Length == 0 ? null : BindingFragments.TypeArguments(elements);

        Build(declaration);

        Assert.Empty(fragment.Diagnostics.ToImmutableArray());
        var mapping = Assert.IsType<MethodMapping>(Assert.Single(Assert.Single(conformer.ConformancesList).Mappings));
        Assert.Same(other, mapping.Source);
        Assert.Same(slot, mapping.DeclaredSlot);
        Assert.Equal(types, mapping.Target.ParametersList.Select(parameter => parameter.Type));
    }

    [Theory]
    [InlineData("String", null)]
    [InlineData("Int32", "MIST0402")]
    [InlineData(null, "MIST0402")]
    public void ASlotTypedByAnAssociatedTypeIsMappedThroughTheTypeThatFillsIt(string? filler, string? refusal)
    {
        var text = fragment.Built.Type("String");
        var contract = new AbstractType("IMade", "Probe", fragment.Types, null, null);
        var slot = new TypeSlot("Made", 0, contract.Scope, contract);
        contract.TypeSlotsList.Add(slot);
        _ = BindingFragments.Member(contract, "Make", slot, slot);
        fragment.Register(contract);
        var conformer = HandBuiltModel.Class("Half");
        var whole = BindingFragments.Member(conformer, "Whole", text, text);
        if(filler is not null)
        {
            conformer.NestedTypes.Add(new TypeAlias("Made", "Probe", conformer.Scope, conformer, null!) { AliasedType = fragment.Built.Type(filler) });
        }

        fragment.Register(conformer);

        Build(Block("Half", "IMade", "Whole", "Make"));

        Assert.Equal(refusal, fragment.Diagnostics.ToImmutableArray().SingleOrDefault()?.Number.Value);
        var mappings = Assert.Single(conformer.ConformancesList).Mappings.Cast<MethodMapping>().ToList();
        Assert.Equal(refusal is null ? [whole] : [], mappings.Select(mapping => mapping.Source));
        Assert.All(mappings, mapping => Assert.Same(text, mapping.Target.ReturnType));
    }

    [Theory]
    [InlineData("own", null)]
    [InlineData("Int32", "MIST0402")]
    [InlineData("unfilled", "MIST0402")]
    public void ASlotTypedByAParameterizedAssociatedTypeIsMappedOnlyToAMemberTypedByItsFiller(string argument, string? refusal)
    {
        var contract = new AbstractType("IHold", "Probe", fragment.Types, null, null);
        var slot = new TypeSlot("Held<>", 0, contract.Scope, contract);
        slot.TypeParametersList.Add(new TypeParameter("V", 0, contract.Scope, slot));
        contract.TypeSlotsList.Add(slot);
        var wrap = Generic(contract, "Wrap", parameter => new ConstructedType(slot, [parameter]));
        contract.PropertiesList.Add(new Property("Current", wrap.ReturnType, DeclarationFragments.Public) { DeclaringType = contract });
        fragment.Register(contract);
        var crate = new ClassType("Crate<>", "Probe", fragment.Types, null, null);
        crate.TypeParametersList.Add(new TypeParameter("V", 0, crate.Scope, crate));
        var conformer = HandBuiltModel.Class("Store");
        var pack = Generic(conformer, "Pack", parameter => new ConstructedType(crate, [argument == "Int32" ? fragment.Built.Type("Int32") : parameter]));
        if(argument != "unfilled")
        {
            var alias = new TypeAlias("Held<>", "Probe", conformer.Scope, conformer, null!);
            alias.TypeParametersList.Add(new TypeParameter("W", 0, conformer.Scope, conformer));
            alias.AliasedType = new ConstructedType(crate, [alias.TypeParametersList[0]]);
            conformer.NestedTypes.Add(alias);
        }

        fragment.Register(conformer);

        Build(Block("Store", "IHold", "Pack", "Wrap"));

        Assert.Equal(refusal, fragment.Diagnostics.ToImmutableArray().SingleOrDefault()?.Number.Value);
        var mappings = Assert.Single(conformer.ConformancesList).Mappings.Cast<MethodMapping>().ToList();
        Assert.Equal(refusal is null ? [pack] : [], mappings.Select(mapping => mapping.Source));
        Assert.All(mappings, mapping => Assert.Same(slot, Assert.IsType<ConstructedType>(mapping.Target.ReturnType).Definition));
    }

    private static Method Generic(MemberType owner, string name, Func<TypeParameter, IMistType> returns)
    {
        var parameter = new TypeParameter("V", 0, owner.Scope, declaringType: null);
        var method = new Method(name, returns(parameter), [new Parameter("v", parameter)], DeclarationFragments.Public) { DeclaringType = owner };
        method.TypeParametersList.Add(parameter);
        owner.MethodsList.Add(method);
        return method;
    }

    private ClassType ProjectedComparerWithOverride(bool includeOverload = false)
    {
        var integer = fragment.Built.Type("Int32");
        var projected = NativeSlotFragments.Projected("Comparer<>");
        var element = DeclarationFragments.Parameter(projected, projected.Scope, "T");
        _ = NativeSlotFragments.Slot(projected, "Compare", NativeSlotKind.Required, integer, parameters: [element, element]);
        if(includeOverload)
        {
            _ = NativeSlotFragments.Slot(projected, "Compare", NativeSlotKind.Defaulted, integer, parameters: [integer, integer]);
        }

        var middle = NativeSlotFragments.Projected("Middle<>");
        var middleElement = DeclarationFragments.Parameter(middle, middle.Scope, "U");
        middle.BaseType = fragment.Built.Interner.GetOrCreateConstructedType(projected, [middleElement]);
        _ = NativeSlotFragments.Slot(middle, "Compare", NativeSlotKind.Defaulted, integer, parameters: [middleElement, middleElement]);
        return middle;
    }

    private AbstractType OrderContract()
    {
        var integer = fragment.Built.Type("Int32");
        var contract = new AbstractType("IOrder", "Probe", fragment.Types, null, null);
        _ = BindingFragments.Member(contract, "Compare", integer, integer, integer);
        fragment.Register(contract);
        return contract;
    }

    private static Method MethodWithPassing(
        MemberType owner, string name, IMistType returns, IMistType type, ByRefDirection direction,
        bool isNewSlot = false, int token = 0, (ConcreteType Owner, int Token)? nativeOverride = null,
        ByRefDirection returnPassing = ByRefDirection.None)
    {
        var projected = owner.Assembly.Kind == MistAssemblyKind.Ambient;
        var modifier = new ParameterModifier(direction == ByRefDirection.In, direction != ByRefDirection.None, OwnershipKind.Unrestricted, direction);
        var method = new Method(name, returns, [new Parameter("value", type, modifier)],
            DeclarationFragments.Public with
            {
                IsClrProjected = projected,
                ClrResultIsNonNull = true,
                IsRef = returnPassing != ByRefDirection.None,
                ReturnsReadonlyRef = returnPassing == ByRefDirection.In,
            })
        {
            DeclaringType = owner,
            Scope = owner.Scope,
            DeclarationNode = owner is ConcreteType && !projected ? HandBuiltModel.Node() : null,
            SlotKind = projected ? NativeSlotKind.Defaulted : NativeSlotKind.None,
            IsNativeNewSlot = isNewSlot,
            NativeMetadataToken = token,
            NativeOverride = nativeOverride,
        };
        owner.MethodsList.Add(method);
        return method;
    }

    private void Build(WithDeclarationNode declaration)
    {
        fragment.Builder.PendingConformances.Add(new PendingConformance(declaration, fragment.Types, "Probe"));
        new ConformanceBuilder(fragment.Builder, fragment.Builder.Resolver).BuildAll();
    }

    private static WithDeclarationNode Block(string type, string contract, string source, string target)
    {
        var declaration = BindingFragments.At<WithDeclarationNode>();
        declaration.TypeName = BindingFragments.Token(type);
        declaration.AbstractName = BindingFragments.Token(contract);
        declaration.Mappings =
        [
            new MemberMappingNode
            {
                SourceName = BindingFragments.Token(source),
                TargetName = BindingFragments.Token(target),
            },
        ];
        return declaration;
    }
}