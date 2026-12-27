using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Storm.Runtime;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ContextAnalyzerNativeFillDecisionTests
{
    private readonly ClassType contextType = HandBuiltModel.OwnedClass("Ticket");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MethodFillReportsOnlyAPublishedRead(bool reads)
    {
        var node = HandBuiltModel.Node();
        var method = new Method("Run", contextType, [], default) { DeclarationNode = node };
        var members = new Dictionary<object, MemberSignature>();

        if(reads)
        {
            members.Add(method, ReadingSignature());
        }

        var signatures = new Lazy<Signatures>(() => new Signatures(
            members, new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>()));
        var finding = ContextAnalyzer.NativeFillFinding(new ContextAnalyzer.NativeFill(new SlotMember(method), "Invoke"), signatures);

        if(reads)
        {
            AssertRead(finding, node, "Run", "Invoke");
        }
        else
        {
            Assert.Null(finding);
        }
    }

    [Theory]
    [InlineData(true, true, false, false, true)]
    [InlineData(true, false, false, false, false)]
    [InlineData(false, true, false, false, false)]
    [InlineData(true, true, true, false, false)]
    [InlineData(true, true, false, true, false)]
    public void StaticInterfacePropertyReportsOnlyAReadFromItsImplementingAccessor(
        bool dispatchable, bool reads, bool readsInSetter, bool wrongType, bool refused)
    {
        var f = new NativeSlotFragments();
        var contract = new AbstractType("IIdentity<>", "Probe", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        var result = new TypeParameter("T", 0, contract.Scope, contract);
        contract.TypeParametersList.Add(result);
        var modifiers = new MemberModifiers { IsStatic = true };
        contract.PropertiesList.Add(new Property("Identity", result, modifiers)
        {
            Getter = new PropertyAccessor { IsClrStaticInterfaceSlot = dispatchable },
        });
        var concrete = f.Source("Money", null);
        concrete.BaseAbstractTypes.Add(f.Built.Interner.GetOrCreateConstructedType(contract, [f.Int]));
        var node = HandBuiltModel.Node();
        var property = new Property("Identity", wrongType ? f.Text : f.Int, modifiers)
        {
            DeclarationNode = node,
            DeclaringType = concrete,
            Getter = new PropertyAccessor(),
            Setter = new PropertyAccessor(),
        };
        concrete.PropertiesList.Add(property);
        var getters = new Dictionary<object, MemberSignature>();
        var setters = new Dictionary<object, MemberSignature>();
        if(reads)
        {
            (readsInSetter ? setters : getters).Add(property, ReadingSignature());
        }

        var signatures = new Lazy<Signatures>(() => new Signatures(new Dictionary<object, MemberSignature>(), getters, setters));
        var findings = ContextAnalyzer.NativeFillFindings(CloneDerivation.Empty, concrete, f.Built.Interner, signatures, []).ToList();
        if(refused)
        {
            AssertRead(Assert.Single(findings), node, "Identity", "Identity");
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Theory]
    [InlineData(false, false, false, true)]
    [InlineData(true, false, false, true)]
    [InlineData(false, false, true, true)]
    [InlineData(true, false, true, true)]
    [InlineData(false, true, false, false)]
    [InlineData(true, true, false, false)]
    public void StaticInterfaceFillUsesClrReturnType(bool property, bool valueType, bool optionalFiller, bool refused)
    {
        var f = new NativeSlotFragments();
        var contract = new AbstractType("IRead", "Probe", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        var concrete = f.Source("Hook", null);
        concrete.BaseAbstractTypes.Add(contract);
        var interner = f.Built.Interner;
        MistType payload = valueType ? HandBuiltModel.Struct("Count") : f.Text;
        var optional = interner.GetOrCreateUnionType([payload, f.Void]);
        var slotType = optionalFiller ? payload : optional;
        var fillerType = optionalFiller ? optional : payload;
        var slotModifiers = new MemberModifiers { IsStatic = true, IsClrProjected = true, ClrResultIsNonNull = optionalFiller };
        var node = HandBuiltModel.Node();
        var methods = new Dictionary<object, MemberSignature>();
        var getters = new Dictionary<object, MemberSignature>();
        var name = property ? "Label" : "Find";
        if(property)
        {
            contract.PropertiesList.Add(new Property(name, slotType, slotModifiers)
            {
                Getter = new PropertyAccessor { IsClrStaticInterfaceSlot = true },
            });
            var getter = new Property(name, fillerType, new MemberModifiers { IsStatic = true }) { DeclarationNode = node, Getter = new PropertyAccessor() };
            concrete.PropertiesList.Add(getter);
            getters.Add(getter, ReadingSignature());
        }
        else
        {
            contract.MethodsList.Add(new Method(name, slotType, [], slotModifiers) { IsClrStaticInterfaceSlot = true });
            var method = new Method(name, fillerType, [], new MemberModifiers { IsStatic = true }) { DeclarationNode = node };
            concrete.MethodsList.Add(method);
            methods.Add(method, ReadingSignature());
        }

        var signatures = new Lazy<Signatures>(() => new Signatures(methods, getters, new Dictionary<object, MemberSignature>()));
        var findings = ContextAnalyzer.NativeFillFindings(CloneDerivation.Empty, concrete, interner, signatures, []).ToList();
        if(refused)
        {
            AssertRead(Assert.Single(findings), node, name, name);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    public void StaticInterfaceMethodSelectsTheMatchingStaticOverload(bool matchingReads, bool optionalElement, bool optionalStruct)
    {
        var f = new NativeSlotFragments();
        var contract = new AbstractType("IRead", "Probe", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        var concrete = f.Source("Hook", null);
        concrete.BaseAbstractTypes.Add(contract);
        var interner = f.Built.Interner;
        ConcreteType sequence = optionalStruct ? HandBuiltModel.Struct("Sequence<>") : NativeSlotFragments.Projected("Sequence<>");
        sequence.TypeParametersList.Add(new TypeParameter("T", 0, sequence.Scope, sequence));
        var slotType = parameterType(f.Text);
        var element = optionalElement ? interner.GetOrCreateUnionType([f.Text, f.Void]) : f.Text;
        var fillerType = parameterType(element);
        contract.MethodsList.Add(new Method("Run", f.Int, [new Parameter("value", slotType)], new MemberModifiers { IsStatic = true })
        {
            IsClrStaticInterfaceSlot = true,
        });
        var overload = f.Member(concrete, "Run", f.Int, isStatic: true, parameters: parameterType(f.Int));
        var filler = f.Member(concrete, "Run", f.Int, isStatic: true, parameters: fillerType);
        var signatures = new Lazy<Signatures>(() => new Signatures(
            new Dictionary<object, MemberSignature> { [matchingReads ? filler : overload] = ReadingSignature() },
            new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>()));

        var findings = ContextAnalyzer.NativeFillFindings(CloneDerivation.Empty, concrete, interner, signatures, []).ToList();
        if(matchingReads)
        {
            AssertRead(Assert.Single(findings), filler.DeclarationNode!, "Run", "Run");
        }
        else
        {
            Assert.Empty(findings);
        }

        IMistType parameterType(IMistType type)
        {
            var constructed = interner.GetOrCreateConstructedType(sequence, [type]);
            return optionalStruct ? interner.GetOrCreateUnionType([constructed, f.Void]) : constructed;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StaticInterfaceOperatorReportsTheReadingOperator(bool conversion)
    {
        var f = new NativeSlotFragments();
        var contract = new AbstractType("IOperation", "Probe", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        var concrete = f.Source("Money", null);
        concrete.BaseAbstractTypes.Add(contract);
        var modifiers = new MemberModifiers { IsStatic = true };
        var node = HandBuiltModel.Node();
        Method filler;
        if(conversion)
        {
            contract.CastOperatorsList.Add(new CastOperator(f.Int, new Parameter("value", concrete), false, modifiers) { IsClrStaticInterfaceSlot = true });
            var cast = new CastOperator(f.Int, new Parameter("value", concrete), false, modifiers) { DeclarationNode = node };
            concrete.CastOperatorsList.Add(cast);
            filler = cast;
        }
        else
        {
            contract.OperatorsList.Add(new Operator(OperatorKind.Plus, f.Int, [new Parameter("value", concrete)], modifiers) { IsClrStaticInterfaceSlot = true });
            var op = new Operator(OperatorKind.Plus, f.Int, [new Parameter("value", concrete)], modifiers) { DeclarationNode = node };
            concrete.OperatorsList.Add(op);
            filler = op;
        }

        var signatures = new Lazy<Signatures>(() => new Signatures(
            new Dictionary<object, MemberSignature> { [filler] = ReadingSignature() },
            new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>()));

        AssertRead(Assert.Single(ContextAnalyzer.NativeFillFindings(CloneDerivation.Empty, concrete, f.Built.Interner, signatures, [])), node, filler.Name, filler.Name);
    }

    [Theory]
    [InlineData(false, false, false, true)]
    [InlineData(false, false, true, false)]
    [InlineData(false, true, true, true)]
    [InlineData(true, false, false, true)]
    [InlineData(true, false, true, false)]
    [InlineData(true, true, true, true)]
    public void AccessorFillReportsOnlyAReadExposedByTheSlot(bool indexer, bool slotHasSetter, bool setterReads, bool refused)
    {
        var node = HandBuiltModel.Node();
        var slot = AccessorMember(indexer, "Count", slotHasSetter, null);
        var filler = AccessorMember(indexer, "Size", settable: true, node);
        var getter = new Dictionary<object, MemberSignature>();
        var setter = new Dictionary<object, MemberSignature>();
        (setterReads ? setter : getter).Add(filler.Member, ReadingSignature());

        var signatures = new Lazy<Signatures>(() => new Signatures(new Dictionary<object, MemberSignature>(), getter, setter));
        var finding = ContextAnalyzer.NativeFillFinding(new ContextAnalyzer.NativeFill(filler, slot.Name, slot), signatures);

        if(refused)
        {
            AssertRead(finding, node, filler.Name, slot.Name);
        }
        else
        {
            Assert.Null(finding);
        }
    }

    [Theory]
    [InlineData("constructor", "the constructor of Holder")]
    [InlineData("type", "Holder")]
    public void MethodFillNamesTheConstructionTheReadIsReachedThrough(string shape, string through)
    {
        var node = HandBuiltModel.Node();
        var method = new Method("Run", contextType, [], default) { DeclarationNode = node };
        var holder = HandBuiltModel.Class("Holder");
        object reached = shape == "constructor" ? new Constructor("Holder", holder, [], default) { DeclaringType = holder } : holder;
        var signatures = new Lazy<Signatures>(() => new Signatures(
            new Dictionary<object, MemberSignature> { [method] = ReadingSignature(reached) },
            new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>()));
        var finding = ContextAnalyzer.NativeFillFinding(new ContextAnalyzer.NativeFill(new SlotMember(method), "Invoke"), signatures);

        AssertRead(finding, node, "Run", "Invoke", through);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReadingGetterIsNotReportedForASetOnlySlot(bool indexer)
    {
        var slot = AccessorMember(indexer, "Count", settable: true, null, gettable: false);
        var filler = AccessorMember(indexer, "Size", settable: true, HandBuiltModel.Node());
        var getter = new Dictionary<object, MemberSignature> { [filler.Member] = ReadingSignature() };
        var signatures = new Lazy<Signatures>(() => new Signatures(
            new Dictionary<object, MemberSignature>(), getter, new Dictionary<object, MemberSignature>()));

        Assert.Null(ContextAnalyzer.NativeFillFinding(new ContextAnalyzer.NativeFill(filler, slot.Name, slot), signatures));
    }

    [Theory]
    [InlineData("Array<,>", null, false, true, true)]
    [InlineData("Array<,>", null, true, true, true)]
    [InlineData("Array<,>", null, true, false, false)]
    [InlineData("Array<,>", 1, false, true, false)]
    [InlineData("Array<,>", 2, false, true, false)]
    [InlineData("Array<,>", 2, true, true, false)]
    [InlineData("Span<,>", null, true, true, true)]
    [InlineData("ReadOnlySpan<,>", null, true, true, true)]
    public void StaticInterfaceMethodUsesClrSequenceType(
        string sequenceName, int? nonVectorRank, bool sized, bool reads, bool refused)
    {
        var f = new NativeSlotFragments();
        var interner = f.Built.Interner;
        ConcreteType sequence = sequenceName == "Array<,>"
            ? new ClassType(sequenceName, "Standard", null, null, null)
            : new StructType(sequenceName, "Standard", null, null, null);
        var contract = new AbstractType("IRead<>", "Probe", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        var element = new TypeParameter("T", 0, contract.Scope, contract);
        contract.TypeParametersList.Add(element);
        var concrete = f.Source("Hook", null);
        concrete.BaseAbstractTypes.Add(interner.GetOrCreateConstructedType(contract, [f.Int]));
        var unknownLength = interner.GetOrCreateUnknownValue(f.Int);
        var slotType = interner.GetOrCreateConstructedType(sequence, [element, unknownLength], clrNonVectorArrayRank: nonVectorRank);
        var fillerType = interner.GetOrCreateConstructedType(sequence, [f.Int, sized ? interner.LiftLiteral(f.Int, 1L) : unknownLength]);
        contract.MethodsList.Add(new Method("Produce", slotType, [], new MemberModifiers { IsStatic = true })
        {
            IsClrStaticInterfaceSlot = true,
        });
        var filler = f.Member(concrete, "Produce", fillerType, isStatic: true);

        AssertStaticMethodFill(f, concrete, filler, reads, refused);
    }

    [Theory]
    [InlineData(false, false, false, true)]
    [InlineData(false, false, true, false)]
    [InlineData(true, false, false, true)]
    [InlineData(true, true, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, true, true, true)]
    public void StaticInterfaceMethodUsesClrDelegateType(bool pure, bool customSlot, bool namedFiller, bool refused)
    {
        var f = new NativeSlotFragments();
        var interner = f.Built.Interner;
        var contract = new AbstractType("IRead<>", "Probe", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        var element = new TypeParameter("T", 0, contract.Scope, contract);
        contract.TypeParametersList.Add(element);
        var concrete = f.Source("Hook", null);
        concrete.BaseAbstractTypes.Add(interner.GetOrCreateConstructedType(contract, [f.Int]));
        var custom = NativeSlotFragments.Projected("Mapper<>");
        custom.TypeParametersList.Add(new TypeParameter("T", 0, custom.Scope, custom));
        var slotDelegate = customSlot ? interner.GetOrCreateConstructedType(custom, [element]) : null;
        var slotType = interner.GetOrCreateFunctionType([element], f.Int, clrDelegateType: slotDelegate);
        IMistType fillerType = namedFiller
            ? interner.GetOrCreateConstructedType(custom, [f.Int])
            : interner.GetOrCreateFunctionType([f.Int], f.Int, pure);
        contract.MethodsList.Add(new Method("Inspect", f.Int, [new Parameter("callback", slotType)], new MemberModifiers { IsStatic = true })
        {
            IsClrStaticInterfaceSlot = true,
        });
        var filler = f.Member(concrete, "Inspect", f.Int, isStatic: true, parameters: fillerType);

        AssertStaticMethodFill(f, concrete, filler, reads: true, refused);
    }

    [Theory]
    [InlineData("System", "Int32", true, true)]
    [InlineData("System", "Int32", false, false)]
    [InlineData("System", "Int64", true, false)]
    [InlineData("System", null, true, false)]
    [InlineData("Probe", "Int32", true, false)]
    public void StaticInterfaceMethodUsesClrNullableValueType(string nullableNamespace, string? argumentName, bool reads, bool refused)
    {
        var f = new NativeSlotFragments();
        var interner = f.Built.Interner;
        var contract = new AbstractType("IRead", "Probe", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        var concrete = f.Source("Hook", null);
        concrete.BaseAbstractTypes.Add(contract);
        var value = new StructType("Int32", "System", null, null, null);
        var slotType = interner.GetOrCreateUnionType([value, f.Void]);
        var nullable = new StructType("Nullable<>", nullableNamespace, null, null, null)
        {
            Assembly = MistAssembly.Ambient,
            ClrMetadataName = $"{nullableNamespace}.Nullable`1",
        };
        nullable.TypeParametersList.Add(new TypeParameter("T", 0, nullable.Scope, nullable));
        var fillerType = argumentName is null ? (IMistType)value : interner.GetOrCreateConstructedType(nullable,
            [argumentName == value.Name ? value : new StructType(argumentName, "System", null, null, null)]);
        contract.MethodsList.Add(new Method("Pick", f.Int, [new Parameter("value", slotType)], new MemberModifiers { IsStatic = true })
        {
            IsClrStaticInterfaceSlot = true,
        });
        var filler = f.Member(concrete, "Pick", f.Int, isStatic: true, parameters: fillerType);

        AssertStaticMethodFill(f, concrete, filler, reads, refused);
    }

    [Theory]
    [InlineData(2, "System", true, true, true)]
    [InlineData(2, "System", true, false, false)]
    [InlineData(2, "Probe", true, true, false)]
    [InlineData(8, "System", true, true, true)]
    [InlineData(8, "System", false, true, false)]
    public void StaticInterfaceMethodUsesClrTupleType(int width, string tupleNamespace, bool sameElement, bool reads, bool refused)
    {
        var f = new NativeSlotFragments();
        var interner = f.Built.Interner;
        var contract = new AbstractType("IRead", "Probe", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        var concrete = f.Source("Hook", null);
        concrete.BaseAbstractTypes.Add(contract);
        var slotType = interner.GetOrCreateTupleType([.. Enumerable.Repeat<IMistType>(f.Int, width)]);
        var lastElement = sameElement ? f.Int : f.Text;
        var fillerType = width == 2
            ? valueTuple(f.Int, lastElement)
            : valueTuple(f.Int, f.Int, f.Int, f.Int, f.Int, f.Int, f.Int, valueTuple(lastElement));
        contract.MethodsList.Add(new Method("Inspect", f.Int, [new Parameter("value", slotType)], new MemberModifiers { IsStatic = true })
        {
            IsClrStaticInterfaceSlot = true,
        });
        var filler = f.Member(concrete, "Inspect", f.Int, isStatic: true, parameters: fillerType);

        AssertStaticMethodFill(f, concrete, filler, reads, refused);

        ConstructedType valueTuple(params IMistType[] elements)
        {
            var definition = new StructType($"ValueTuple<{new string(',', elements.Length - 1)}>", tupleNamespace, null, null, null)
            {
                Assembly = MistAssembly.Ambient,
                ClrMetadataName = $"{tupleNamespace}.ValueTuple`{elements.Length}",
            };
            return interner.GetOrCreateConstructedType(definition, elements);
        }
    }

    private void AssertStaticMethodFill(NativeSlotFragments f, ConcreteType concrete, Method filler, bool reads, bool refused)
    {
        var members = reads ? new Dictionary<object, MemberSignature> { [filler] = ReadingSignature() } : [];
        var signatures = new Lazy<Signatures>(() => new Signatures(members, new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>()));
        var findings = ContextAnalyzer.NativeFillFindings(CloneDerivation.Empty, concrete, f.Built.Interner, signatures, []).ToList();
        if(refused)
        {
            AssertRead(Assert.Single(findings), filler.DeclarationNode!, filler.Name, filler.Name);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    private SlotMember AccessorMember(bool indexer, string name, bool settable, SyntaxNode? node, bool gettable = true)
    {
        var getter = gettable ? new PropertyAccessor() : null;
        var setter = settable ? new PropertyAccessor() : null;
        return indexer
            ? new SlotMember(new Indexer(contextType, [], default) { Getter = getter, Setter = setter, DeclarationNode = node })
            : new SlotMember(new Property(name, contextType, default) { Getter = getter, Setter = setter, DeclarationNode = node });
    }

    private MemberSignature ReadingSignature(object? through = null)
    {
        var reader = through ?? new Method("ReadTicket", contextType, [], default);
        return MemberSignature.Nothing with { Reads = [new ContextRead(contextType, Holder.Frozen, reader)] };
    }

    private void AssertRead(Finding? finding, SyntaxNode node, string member, string slot, string through = "ReadTicket")
    {
        var report = Assert.IsType<Finding>(finding);
        Assert.Same(ProgramAnalysisDiagnostics.OwnedContextReadBySlotFill, report.Descriptor);
        Assert.Same(node, report.At);
        Assert.Equal([new NameValue(member), new NameValue(slot), DiagnosticSnapshot.Type(contextType), new NameValue(through)], report.Args);
    }
}