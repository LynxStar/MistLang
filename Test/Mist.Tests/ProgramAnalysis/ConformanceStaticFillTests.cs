using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ConformanceStaticFillTests
{
    [Theory]
    [InlineData(false, false, false, true)]
    [InlineData(true, false, false, true)]
    [InlineData(false, false, true, true)]
    [InlineData(true, false, true, true)]
    [InlineData(false, true, false, false)]
    [InlineData(true, true, false, false)]
    public void StaticInterfaceFillUsesClrReturnType(bool property, bool valueType, bool optionalFiller, bool matches)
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
        object filler;
        var name = property ? "Label" : "Find";
        if(property)
        {
            contract.PropertiesList.Add(new Property(name, slotType, slotModifiers)
            {
                Getter = new PropertyAccessor { IsClrStaticInterfaceSlot = true },
            });
            var getter = new Property(name, fillerType, new MemberModifiers { IsStatic = true }) { DeclarationNode = node, Getter = new PropertyAccessor() };
            concrete.PropertiesList.Add(getter);
            filler = getter;
        }
        else
        {
            contract.MethodsList.Add(new Method(name, slotType, [], slotModifiers) { IsClrStaticInterfaceSlot = true });
            var method = new Method(name, fillerType, [], new MemberModifiers { IsStatic = true }) { DeclarationNode = node };
            concrete.MethodsList.Add(method);
            filler = method;
        }

        AssertStaticFill(f, concrete, filler, matches);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    public void StaticInterfaceMethodSelectsTheMatchingStaticOverload(bool overloadFirst, bool optionalElement, bool optionalStruct)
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
        _ = f.Member(concrete, "Run", f.Int, isStatic: true, parameters: parameterType(f.Int));
        var filler = f.Member(concrete, "Run", f.Int, isStatic: true, parameters: fillerType);
        if(!overloadFirst)
        {
            concrete.MethodsList.Reverse();
        }

        AssertStaticFill(f, concrete, filler, matches: true);

        IMistType parameterType(IMistType type)
        {
            var constructed = interner.GetOrCreateConstructedType(sequence, [type]);
            return optionalStruct ? interner.GetOrCreateUnionType([constructed, f.Void]) : constructed;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StaticInterfaceSlotSelectsTheOperator(bool conversion)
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

        AssertStaticFill(f, concrete, filler, matches: true);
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
        string sequenceName, int? nonVectorRank, bool sized, bool isStatic, bool matches)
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
        var filler = f.Member(concrete, "Produce", fillerType, isStatic: isStatic);

        AssertStaticFill(f, concrete, filler, matches);
    }

    [Theory]
    [InlineData(false, false, false, true)]
    [InlineData(false, false, true, false)]
    [InlineData(true, false, false, true)]
    [InlineData(true, true, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, true, true, true)]
    public void StaticInterfaceMethodUsesClrDelegateType(bool pure, bool customSlot, bool namedFiller, bool matches)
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

        AssertStaticFill(f, concrete, filler, matches);
    }

    [Theory]
    [InlineData("System", "Int32", true, true)]
    [InlineData("System", "Int32", false, false)]
    [InlineData("System", "Int64", true, false)]
    [InlineData("System", null, true, false)]
    [InlineData("Probe", "Int32", true, false)]
    public void StaticInterfaceMethodUsesClrNullableValueType(string nullableNamespace, string? argumentName, bool isStatic, bool matches)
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
        var filler = f.Member(concrete, "Pick", f.Int, isStatic: isStatic, parameters: fillerType);

        AssertStaticFill(f, concrete, filler, matches);
    }

    [Theory]
    [InlineData(2, "System", true, true, true)]
    [InlineData(2, "System", true, false, false)]
    [InlineData(2, "Probe", true, true, false)]
    [InlineData(8, "System", true, true, true)]
    [InlineData(8, "System", false, true, false)]
    public void StaticInterfaceMethodUsesClrTupleType(int width, string tupleNamespace, bool sameElement, bool isStatic, bool matches)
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
        var filler = f.Member(concrete, "Inspect", f.Int, isStatic: isStatic, parameters: fillerType);

        AssertStaticFill(f, concrete, filler, matches);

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

    private static void AssertStaticFill(NativeSlotFragments f, ConcreteType concrete, object filler, bool matches)
    {
        var fills = new ConformanceFills(CloneDerivation.Empty, concrete, f.Built.Interner).Native;
        if(matches)
        {
            var answer = Assert.Single(fills);
            Assert.Equal(SlotDispatch.StaticInterface, answer.Dispatch);
            Assert.Same(filler, answer.Filler.Member);
        }
        else
        {
            Assert.Empty(fills);
        }
    }
}