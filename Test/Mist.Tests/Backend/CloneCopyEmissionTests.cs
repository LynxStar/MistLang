// what a newtype's copy conversions emit. Asserted on the emitted text, since a copy
// that skipped a private field or an inherited one would still compile and print whatever the fields it did
// copy hold.

using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class CloneCopyEmissionTests
{
    private readonly HandBuiltModel built = new();
    private static readonly MistAssembly Source = new("Probe", MistAssemblyKind.Self);
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };

    [Fact]
    public void AStructClone_CopiesEveryFieldBothWaysThroughAccessors()
    {
        var emitted = EmitDeclaration(Position());

        Assert.Contains("public static implicit operator Probe.Point(Probe.Position value)", emitted);
        Assert.Contains("public static explicit operator Probe.Position(Probe.Point value)", emitted);
        Assert.Contains("__Probe_Point_hidden(ref copy) = __Probe_Position_hidden(ref value);", emitted);
        Assert.Contains("__Probe_Position_X_BackingField(ref copy) = __Probe_Point_X_BackingField(ref value);", emitted);
        Assert.Contains("Name = \"<X>k__BackingField\")]", emitted);
    }

    [Fact]
    public void AReadonlyClassClone_AllocatesWithoutAConstructorAndCopiesItsBasesFields()
    {
        var emitted = EmitDeclaration(Cash());

        Assert.Contains("GetUninitializedObject(typeof(Probe.Cash))", emitted);
        Assert.Contains("__Probe_Ledger_serial(copy) = __Probe_Ledger_serial(value);", emitted);
        Assert.Contains("__Probe_Cash_currency(copy) = __Probe_Money_currency(value);", emitted);
    }

    [Fact]
    public void AConstructedSource_IsReachedThroughAHolderOverItsDefinitionsParameters()
    {
        var emitted = EmitDeclaration(PairClone("IntPair"));

        Assert.Contains("__Probe_Pair_Access<int, string>.__first(ref copy) = __Probe_IntPair_first(ref value);", emitted);
        Assert.Contains("__Probe_IntPair_Second_BackingField(ref copy) = __Probe_Pair_Access<int, string>.__Second_BackingField(ref value);", emitted);
        Assert.Contains("private static class __Probe_Pair_Access<A, B>", emitted);
        Assert.Contains("public static extern ref A __first(ref Probe.Pair<A, B> target);", emitted);
    }

    [Fact]
    public void AGenericClone_DeclaresItsSourcesHolderOutsideItself()
    {
        var emitted = EmitDeclaration(PairClone("Swapped<,>"));
        var clone = emitted[..emitted.IndexOf("file static class", StringComparison.Ordinal)];

        Assert.Contains("__Probe_Swapped_first(ref copy) = __Probe_Swapped_2__Probe_Pair_Access<Y, X>.__first(ref value);", clone);
        Assert.Contains("private static extern ref Y __Probe_Swapped_first(ref Probe.Swapped<X, Y> target);", clone);
        Assert.DoesNotContain("static class", clone);
        Assert.Contains("file static class __Probe_Swapped_2__Probe_Pair_Access<A, B>", emitted);
        Assert.Contains("public static extern ref A __first(ref Probe.Pair<A, B> target);", emitted);
    }

    [Fact]
    public void AGenericCloneInsideAPlainClass_LeavesItsHolderToThatClassAndNoSiblingOfItself()
    {
        var shelf = Class("Shelf");
        _ = PairClone("Own<>", shelf);
        shelf.NestedTypes.Add(Class("Beside", shelf));
        var emitted = EmitDeclaration(shelf);
        var holder = emitted.IndexOf("private static class __Probe_Shelf_Own_1_0__Probe_Pair_Access<A, B>", StringComparison.Ordinal);
        var beside = emitted.IndexOf("public class Beside", StringComparison.Ordinal);

        Assert.True(beside > emitted.IndexOf("class Own<K>", StringComparison.Ordinal));
        Assert.True(holder > beside);
        Assert.Equal(emitted[beside..holder].Count(character => character == '{'), emitted[beside..holder].Count(character => character == '}'));
        Assert.DoesNotContain("file static class", emitted);
    }

    [Fact]
    public void ACloneInsideAGenericClass_HandsItsSourcesHolderToTheNamespace()
    {
        var rack = Class("Rack<>");
        _ = DeclarationFragments.Parameter(rack, rack.Scope, "U");
        _ = PairClone("Own", rack);
        var emitted = EmitDeclaration(rack);

        Assert.Contains("private static extern ref U __Probe_Rack_Own_first(ref Probe.Rack<U>.Own target);", emitted);
        Assert.Contains("__Probe_Rack_Own_0_1__Probe_Pair_Access<U, int>.__first(ref value);", emitted);
        Assert.Contains("file static class __Probe_Rack_Own_0_1__Probe_Pair_Access<A, B>", emitted);
    }

    [Fact]
    public void ACloneNamedLikeItsGenericSource_StillDeclaresTheSourcesHolder()
    {
        var emitted = EmitDeclaration(PairClone("Pair"));

        Assert.Contains("private static extern ref int __Probe_Pair_first(ref Probe.Pair target);", emitted);
        Assert.Contains("private static class __Probe_Pair_Access<A, B>", emitted);
    }

    [Fact]
    public void ACloneOfALiteralClosing_ReadsTheSlotInItsDomainAndReachesItsSourceThroughTheCarrier()
    {
        var domain = new StructType("Int64", "Standard", null, null, null);
        var gauge = Struct("Gauge<>");
        var slot = new TypeParameter("N", 0, gauge.Scope, gauge) { IsDependent = true, Domain = domain };
        gauge.TypeParametersList.Add(slot);
        AddField(gauge, "held", domain);
        var closing = new ConstructedType(gauge, [built.Interner.LiftLiteral(domain, 5L)]);
        var meter = Struct("Meter");
        PrepareClone(meter, gauge, closing);
        var projection = new TypeReferenceExpression(HandBuiltModel.Node(), closing.TypeArguments[0]);
        var read = new LocalVariable("read", domain);
        meter.MethodsList.Add(new Method("Scaled", domain, [], Public)
        {
            DeclaringType = meter,
            Body = HandBuiltModel.Block(new LocalDeclarationStatement(read, projection),
                new ReturnStatement(new LocalReferenceExpression(HandBuiltModel.Node(), read), domain)),
        });

        var emitted = EmitDeclaration(meter);

        Assert.Contains("long read = ((long)5);", emitted);
        Assert.Contains("__Probe_Gauge_Access<Const_5>.__held(ref copy) = __Probe_Meter_held(ref value);", emitted);
        Assert.Contains("__Probe_Meter_held(ref copy) = __Probe_Gauge_Access<Const_5>.__held(ref value);", emitted);
    }

    [Fact]
    public void AConstructedNestedSourceUsesBothEnclosingAndOwnArgumentsForTheAccessors()
    {
        var outer = Class("Outer<>");
        var a = DeclarationFragments.Parameter(outer, outer.Scope, "A");
        var inner = Struct("Inner<>", outer);
        var b = DeclarationFragments.Parameter(inner, inner.Scope, "B");
        AddField(inner, "left", a);
        AddProperty(inner, "Right", b);
        var enclosing = new ConstructedType(outer, [built.Type("Int32")]);
        var closed = new ConstructedType(inner, [built.Type("String")], enclosing);
        var pair = Struct("Pair");
        PrepareClone(pair, inner, closed);

        var emitted = EmitDeclaration(pair);

        Assert.Contains("__Probe_Outer_Inner_Access<int, string>.__left(ref copy) = __Probe_Pair_left(ref value);", emitted);
        Assert.Contains("__Probe_Pair_Right_BackingField(ref copy) = __Probe_Outer_Inner_Access<int, string>.__Right_BackingField(ref value);", emitted);
        Assert.Contains("private static class __Probe_Outer_Inner_Access<A, B>", emitted);
        Assert.Contains("public static extern ref A __left(ref Probe.Outer<A>.Inner<B> target);", emitted);
        Assert.Contains("public static extern ref B __Right_BackingField(ref Probe.Outer<A>.Inner<B> target);", emitted);
    }

    [Fact]
    public void ACopyHolderKeepsShadowedParametersSeparateInReceiversAndFields()
    {
        var outer = Class("Outer<,>");
        var first = new TypeParameter("T", 0, outer.Scope, outer);
        outer.TypeParametersList.AddRange([first, new TypeParameter("T1", 1, outer.Scope, outer)]);
        var inner = Struct("Inner<>", outer);
        var second = new TypeParameter("T", 0, inner.Scope, inner);
        inner.TypeParametersList.Add(second);
        second.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Class));
        AddField(inner, "first", first);
        AddField(inner, "second", second);
        var enclosing = new ConstructedType(outer, [built.Type("Int32"), built.Type("Int32")]);
        var source = new ConstructedType(inner, [built.Type("String")], enclosing);
        var clone = Struct("Copy");
        PrepareClone(clone, inner, source);

        var emitted = EmitDeclaration(clone);

        Assert.Contains("__Probe_Outer_Inner_Access<int, int, string>.__second(ref copy)", emitted);
        Assert.Contains("class __Probe_Outer_Inner_Access<T, T1, T\u03bb1_0>", emitted);
        Assert.Contains("where T\u03bb1_0 : class", emitted);
        Assert.Contains("ref T __first(ref Probe.Outer<T, T1>.Inner<T\u03bb1_0> target)", emitted);
        Assert.Contains("ref T\u03bb1_0 __second(ref Probe.Outer<T, T1>.Inner<T\u03bb1_0> target)", emitted);
    }

    [Fact]
    public void AShadowingNestedDeclarationKeepsItsSiblingBaseUnderTheOuterParameter()
    {
        var outer = Class("Outer<>");
        outer.TypeParametersList.Add(new TypeParameter("T", 0, outer.Scope, outer));
        var parent = Class("Parent", outer);
        var inner = Class("Inner<>", outer);
        inner.TypeParametersList.Add(new TypeParameter("T", 0, inner.Scope, inner));
        inner.BaseType = parent;
        outer.NestedTypes.AddRange([parent, inner]);

        var emitted = EmitDeclaration(outer);

        Assert.Contains("class Inner<T\u03bb1_0> : Probe.Outer<T>.Parent", emitted);
    }

    private StructType Position()
    {
        var integer = built.Type("Int32");
        var point = Struct("Point");
        AddField(point, "hidden", integer);
        AddProperty(point, "X", integer);
        var clone = Struct("Position");
        PrepareClone(clone, point, point);
        return clone;
    }

    private ClassType Cash()
    {
        var ledger = Class("Ledger");
        AddField(ledger, "serial", built.Type("Int32"));
        var money = Class("Money");
        money.BaseType = ledger;
        AddField(money, "currency", built.Type("String"));
        var cash = Class("Cash");
        cash.BaseType = ledger;
        PrepareClone(cash, money, money);
        return cash;
    }

    private StructType PairClone(string name, ClassType? outer = null)
    {
        var pair = Struct("Pair<,>");
        var a = DeclarationFragments.Parameter(pair, pair.Scope, "A");
        var b = DeclarationFragments.Parameter(pair, pair.Scope, "B");
        AddField(pair, "first", a);
        AddProperty(pair, "Second", b);

        var clone = Struct(name, outer);
        IReadOnlyList<IMistType> arguments;
        switch(name)
        {
            case "Swapped<,>":
                var x = DeclarationFragments.Parameter(clone, clone.Scope, "X");
                var y = DeclarationFragments.Parameter(clone, clone.Scope, "Y");
                arguments = [y, x];
                break;
            case "Own<>":
                var k = DeclarationFragments.Parameter(clone, clone.Scope, "K");
                arguments = [k, built.Type("Int32")];
                break;
            case "Own":
                arguments = [outer!.TypeParametersList[0], built.Type("Int32")];
                break;
            default:
                arguments = [built.Type("Int32"), built.Type("String")];
                break;
        }

        outer?.NestedTypes.Add(clone);
        PrepareClone(clone, pair, new ConstructedType(pair, arguments));
        return clone;
    }

    private static void PrepareClone(ConcreteType clone, ConcreteType source, IMistType closedSource)
    {
        clone.CloneSource = source;
        clone.CloneSourceType = closedSource;
        var substitution = TypeSubstitution.ForReceiver(closedSource as ConstructedType);
        foreach(var field in source.FieldsList)
        {
            AddField(clone, field.Name, substitution.Apply(field.Type, interner: null));
        }

        foreach(var property in source.PropertiesList)
        {
            AddProperty(clone, property.Name, substitution.Apply(property.Type, interner: null));
        }

        IMistType self = clone.TypeParametersList.Count == 0 ? clone : new ConstructedType(clone, clone.TypeParametersList);
        clone.CastOperatorsList.Add(Copy(clone, closedSource, self, isImplicit: false));
        clone.CastOperatorsList.Add(Copy(clone, self, closedSource, isImplicit: true));
    }

    private static CastOperator Copy(ConcreteType clone, IMistType from, IMistType to, bool isImplicit)
    {
        return new CastOperator(to, new Parameter("value", from), isImplicit, Public with { IsStatic = true })
        {
            CopiesClone = true,
            DeclaringType = clone,
        };
    }

    private static void AddField(ConcreteType owner, string name, IMistType type)
    {
        owner.FieldsList.Add(new Field(name, type, OwnershipKind.Unrestricted,
            new MemberModifiers { Accessibility = Accessibility.Private })
        {
            DeclaringType = owner,
        });
    }

    private static void AddProperty(ConcreteType owner, string name, IMistType type)
    {
        owner.PropertiesList.Add(new Property(name, type, Public)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        });
    }

    private static StructType Struct(string name, ClassType? outer = null)
    {
        return new StructType(name, "Probe", null, outer, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Assembly = Source,
            Modifiers = Public,
        };
    }

    private static ClassType Class(string name, ClassType? outer = null)
    {
        return new ClassType(name, "Probe", null, outer, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Assembly = Source,
            Modifiers = Public,
        };
    }

    private string EmitDeclaration(MemberType type)
    {
        var model = built.Model;
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();

        TypeEmitter.EmitTypeBody(type, ConstraintClosureMap.Build(model, diagnostics), model.VariadicUses, writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());

        return writer.ToString();
    }
}