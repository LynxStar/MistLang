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
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed class StructuredContextKeyEmissionTests
{
    private readonly HandBuiltModel model = new();
    private readonly ClassType text;
    private readonly StructType integer = new("Int32", "Standard", new Scope(null), null, null);

    public StructuredContextKeyEmissionTests()
    {
        text = model.Type("String");
    }

    [Fact]
    [Trait("Tier", "1")]
    public void OptionalKeysHaveIdentityWithoutChangingValueSpellings()
    {
        Assert.Equal("string", TypeNameEmitter.Emit(text));
        Assert.Equal("string?", TypeNameEmitter.Emit(Optional(text)));
        Assert.Equal("int?", TypeNameEmitter.Emit(Optional(integer)));
        Assert.Equal("string", TypeNameEmitter.EmitContextKey(text));
        Assert.Equal("MistContext.Optional<string>", TypeNameEmitter.EmitContextKey(Optional(text)));
        Assert.Equal("int?", TypeNameEmitter.EmitContextKey(Optional(integer)));
        Assert.Equal("string?", TypeNameEmitter.Emit(Optional(text)));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AliasesRefinementsAndTupleNamesNormalizeInsideOptionalKeys()
    {
        var alias = new TypeAlias("Name", "Probe", new Scope(null), null, new TypeAliasDeclarationNode()) { AliasedType = text };
        var refined = HandBuiltModel.Refined(text, "Short");
        var optional = Optional(text);
        var pair = new TupleType([optional, integer]);

        Assert.Equal(TypeNameEmitter.EmitContextKey(optional), TypeNameEmitter.EmitContextKey(Optional(alias)));
        Assert.Equal(TypeNameEmitter.EmitContextKey(optional), TypeNameEmitter.EmitContextKey(Optional(refined)));
        Assert.Equal(TypeNameEmitter.EmitContextKey(optional), TypeNameEmitter.EmitContextKey(HandBuiltModel.Refined(optional)));
        Assert.Equal(TypeNameEmitter.EmitContextKey(pair), TypeNameEmitter.EmitContextKey(new NamedTupleType(pair, ["name", "count"])));
        Assert.Equal("(string? name, int count)", TypeNameEmitter.Emit(new NamedTupleType(pair, ["name", "count"])));
        var numberAlias = new TypeAlias("Count", "Probe", new Scope(null), null, new TypeAliasDeclarationNode()) { AliasedType = integer };
        Assert.Equal(TypeNameEmitter.EmitContextKey(Optional(integer)), TypeNameEmitter.EmitContextKey(Optional(numberAlias)));
        Assert.Equal(TypeNameEmitter.EmitContextKey(Optional(integer)), TypeNameEmitter.EmitContextKey(Optional(HandBuiltModel.Refined(numberAlias))));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void OptionalMarkersComposeThroughTuplesCallablesAndConstructions()
    {
        var optional = Optional(text);
        var nested = new TupleType([optional, new FunctionType([optional], Optional(integer), isPure: true)]);
        var holder = HandBuiltModel.Class("Holder<>");

        Assert.Equal("(MistContext.Optional<string>, MistContext.Pure<System.Func<MistContext.Optional<string>, int?>>)",
            TypeNameEmitter.EmitContextKey(nested));
        Assert.Equal("(MistContext.Optional<string>, MistContext.Pure<System.Func<MistContext.Optional<string>, int?>>)?",
            TypeNameEmitter.EmitContextKey(Optional(nested)));
        Assert.Equal("Probe.Holder<MistContext.Optional<string>>", TypeNameEmitter.EmitContextKey(new ConstructedType(holder, [optional])));
        Assert.Equal("System.Func<string?, int?>", TypeNameEmitter.Emit(new FunctionType([optional], Optional(integer), isPure: true)));
        Assert.NotEqual(TypeNameEmitter.EmitContextKey(new FunctionType([optional], text)), TypeNameEmitter.EmitContextKey(new FunctionType([text], optional)));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AClassClosedWithUnknownIsAKeyOfItsOwnThatTypeofAdmits()
    {
        var bag = HandBuiltModel.Class("Bag<>");
        bag.TypeParametersList.Add(new TypeParameter("T", 0, bag.Scope, bag));
        var view = model.Interner.GetOrCreateConstructedType(bag, [UnknownType.Instance]);

        Assert.Equal("dynamic", TypeNameEmitter.Emit(view));
        Assert.Equal("Probe.Bag<object>", TypeNameEmitter.EmitContextKey(view));
        Assert.Equal("Probe.Bag<Probe.Bag<object>>", TypeNameEmitter.EmitContextKey(model.Interner.GetOrCreateConstructedType(bag, [view])));
        Assert.Equal("MistContext.Optional<Probe.Bag<object>>", TypeNameEmitter.EmitContextKey(Optional(view)));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ClosedGenericKeysRetainOptionalIdentityInTheirArguments()
    {
        var holder = HandBuiltModel.Class("Holder<>");
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        holder.TypeParametersList.Add(parameter);
        var constructed = new ConstructedType(holder, [parameter]);
        var closed = new ConstructedType(holder, [Optional(text)]);

        using(TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(closed)))
        {
            Assert.Equal("Probe.Holder<MistContext.Optional<string>>", TypeNameEmitter.EmitContextKey(constructed));
            Assert.Equal("MistContext.Optional<string>", TypeNameEmitter.EmitContextKey(parameter));
            Assert.Equal("Probe.Holder<string?>", TypeNameEmitter.Emit(constructed));
        }

        Assert.Equal("T", TypeNameEmitter.EmitContextKey(parameter));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void PushPopAndEntryPeekUseTheSameKeyWhileTheCastUsesTheValueType()
    {
        var optional = Optional(text);
        var body = HandBuiltModel.Block(new WithBlockStatement(
            HandBuiltModel.Literal(optional), HandBuiltModel.Block(), binding: null, keyType: optional));
        var method = new Method("Read", optional, [], new MemberModifiers()) { Body = body };
        method.ContextBindingsList.Add(new ContextBinding(optional, "value"));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.EmitMethodBody(method, body, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("var value = (string?)MistContext.Peek<MistContext.Optional<string>>();", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains("MistContext.Push<MistContext.Optional<string>>(", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains("MistContext.Pop<MistContext.Optional<string>>();", writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    public void WithDisposesTheInstalledInterfaceOrConstrainedValueAfterPop(int depth, bool optional)
    {
        IMistType held = Disposable();
        for(var i = 0; i < depth; i++)
        {
            var parameter = new TypeParameter($"T{i}", i, new Scope(null), null);
            parameter.ConstraintsList.Add(new TypeConstraint(held));
            held = parameter;
        }

        var emitted = EmitWith(optional ? Optional(held) : held);

        Assert.Matches(@"finally\s*\{\s*MistContext\.Pop<[^;]+>\(\);\s*[^;]*resource[^;]*\?\.Dispose\(\);\s*\}", emitted);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void WithPrefersDropFromAnotherConstraint(bool concrete, bool indirect)
    {
        MemberType other = concrete ? HandBuiltModel.Class("Resource") : new AbstractType("IHas", "Probe", null, null, null);
        other.MethodsList.Add(new Method("Drop", model.Type("Void"), [], default) { DeclaringType = other });
        var outer = new TypeParameter("T", 0, new Scope(null), null);
        outer.ConstraintsList.Add(new TypeConstraint(Disposable()));
        IMistType bound = other;
        if(indirect)
        {
            var inner = new TypeParameter("U", 1, new Scope(null), null);
            if(!concrete)
            {
                var derived = new AbstractType("IDerived", "Probe", null, null, null);
                derived.BaseAbstractTypes.Add(other);
                bound = derived;
            }

            inner.ConstraintsList.Add(new TypeConstraint(bound));
            bound = inner;
        }

        outer.ConstraintsList.Add(new TypeConstraint(bound));
        var emitted = EmitWith(outer);

        Assert.Contains(".Drop();", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain(".Dispose()", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(Accessibility.Internal, "beside", true)]
    [InlineData(Accessibility.Internal, "elsewhere", false)]
    [InlineData(Accessibility.Private, "inside", true)]
    [InlineData(Accessibility.Private, "beside", false)]
    [InlineData(Accessibility.Protected, "inside", true)]
    [InlineData(Accessibility.Protected, "beside", false)]
    public void WithNeverDisposesPastADeclaredDrop(Accessibility accessibility, string from, bool reachable)
    {
        var home = new MistAssembly("Probe", MistAssemblyKind.Self);
        var resource = HandBuiltModel.Class("Resource");
        resource.Assembly = home;
        resource.MethodsList.Add(new Method("Drop", model.Type("Void"), [], new MemberModifiers { Accessibility = accessibility }) { DeclaringType = resource });
        var other = HandBuiltModel.Class("Other");
        other.Assembly = from == "elsewhere" ? new MistAssembly("Elsewhere", MistAssemblyKind.Self) : home;
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        parameter.ConstraintsList.Add(new TypeConstraint(resource));
        parameter.ConstraintsList.Add(new TypeConstraint(Disposable()));

        using var holding = FieldReceiver.Holding(from == "inside" ? resource : other, "Holder", []);
        var emitted = EmitWith(parameter);

        Assert.Equal(reachable, emitted.Contains(".Drop();", StringComparison.Ordinal));
        Assert.DoesNotContain(".Dispose()", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void WithLeavesAMistClassConstraintWithManualDisposeAlone()
    {
        var manual = HandBuiltModel.Class("Manual");
        manual.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        manual.MethodsList.Add(new Method("Dispose", model.Type("Void"), [], default) { DeclaringType = manual });
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        parameter.ConstraintsList.Add(new TypeConstraint(manual));
        parameter.ConstraintsList.Add(new TypeConstraint(Disposable()));

        Assert.DoesNotContain(".Dispose()", EmitWith(parameter), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void WithCallsInheritedProtectedDropThroughTheDerivedConstraint()
    {
        var parent = HandBuiltModel.Class("Parent");
        parent.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        parent.MethodsList.Add(new Method("Drop", model.Type("Void"), [],
            new MemberModifiers { Accessibility = Accessibility.Protected })
        { DeclaringType = parent });
        var derived = HandBuiltModel.Class("Derived");
        derived.Assembly = parent.Assembly;
        derived.BaseType = parent;
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        parameter.ConstraintsList.Add(new TypeConstraint(derived));
        parameter.ConstraintsList.Add(new TypeConstraint(Disposable()));

        using var holding = FieldReceiver.Holding(derived, "Holder", []);
        var emitted = EmitWith(parameter);

        Assert.Contains($" is {TypeNameEmitter.Emit(derived)} ", emitted, StringComparison.Ordinal);
        Assert.Contains(".Drop();", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain(".Dispose()", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void WithIgnoresGenericDisposeOverloadOnAClassConstraint()
    {
        var stream = HandBuiltModel.Class("Stream");
        stream.Assembly = MistAssembly.Ambient;
        stream.IsDisposableDrop = true;
        var derived = HandBuiltModel.Class("Derived");
        derived.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        derived.BaseType = stream;
        var overload = new Method("Dispose", model.Type("Void"), [], default) { DeclaringType = derived };
        overload.TypeParametersList.Add(new TypeParameter("X", 0, new Scope(null), null));
        derived.MethodsList.Add(overload);
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        parameter.ConstraintsList.Add(new TypeConstraint(derived));
        parameter.ConstraintsList.Add(new TypeConstraint(Disposable()));

        Assert.Contains("?.Dispose();", EmitWith(parameter), StringComparison.Ordinal);
    }

    private static AbstractType Disposable()
    {
        return new AbstractType("IDisposable", "System", null, null, null) { Assembly = MistAssembly.Ambient };
    }

    private static string EmitWith(IMistType held)
    {
        var input = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("input", held));
        var scope = new WithBlockStatement(input, HandBuiltModel.Block(), new LocalVariable("resource", held), held);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.EmitStatement(scope, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void AUnionContextInstallsTheCarrierForEitherConstituent(bool useGauge)
    {
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var box = HandBuiltModel.Class("Box");
        var union = new UnionType([gauge, box]);
        var input = new LocalVariable("input", useGauge ? gauge : box);
        var binding = new LocalVariable("ambient", union);
        var value = new LocalReferenceExpression(HandBuiltModel.Node(), input);
        var scope = new WithBlockStatement(value, HandBuiltModel.Block(), binding, union);
        var body = HandBuiltModel.Block(scope);
        var method = new Method("Read", union, [], default) { Body = body };
        method.ContextBindingsList.Add(new ContextBinding(union, "prior"));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.EmitMethodBody(method, body, writer, diagnostics);

        var emitted = writer.ToString();
        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("var prior = (Union_Box_Gauge)MistContext.Peek<Union_Box_Gauge>();", emitted, StringComparison.Ordinal);
        Assert.Contains("Union_Box_Gauge ambient = input;", emitted, StringComparison.Ordinal);
        Assert.Contains("MistContext.Push<Union_Box_Gauge>(ambient);", emitted, StringComparison.Ordinal);
        Assert.Contains("MistContext.Pop<Union_Box_Gauge>();", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AUnionContextUsesTheEntryFactoryForConstituentsWithTheSameClrType()
    {
        var shortArray = SizedSequenceTypes.ArrayOf(integer, 3);
        var longArray = SizedSequenceTypes.ArrayOf(integer, 5);
        var union = new UnionType([shortArray, longArray]);
        var input = new LocalVariable("input", shortArray);
        var value = new LocalReferenceExpression(HandBuiltModel.Node(), input);
        var scope = new WithBlockStatement(value, HandBuiltModel.Block(), keyType: union);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.EmitStatement(scope, writer, diagnostics);

        var emitted = writer.ToString();
        var carrier = TypeNameEmitter.Emit(union);
        var factory = UnionCarrierNames.EntryFactory(shortArray, union);
        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains($"{carrier}.{factory}(input);", emitted, StringComparison.Ordinal);
        Assert.Contains($"MistContext.Push<{carrier}>(", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnOpenClauseReadsItsKeyParameterAndAWithBlockUnderItFilesByTheSameParameter()
    {
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var body = HandBuiltModel.Block(new WithBlockStatement(
            HandBuiltModel.Literal(parameter), HandBuiltModel.Block(), binding: null, keyType: parameter));
        var method = new Method("Read", parameter, [], new MemberModifiers()) { Body = body, DeclaringType = HandBuiltModel.Class("Owner") };
        method.TypeParametersList.Add(parameter);
        method.ContextBindingsList.Add(new ContextBinding(parameter, "value"));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.EmitMethodBody(method, body, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Equal("T Read<T>(System.Type __context_0)", MethodEmitter.EmitSignature(method, diagnostics));
        Assert.Contains("var value = (T)MistContext.Peek(__context_0);", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains("MistContext.Push(__context_0, ", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains("MistContext.Pop(__context_0);", writer.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Peek<", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AClosedClauseOnAGenericMethodKeepsTheGenericPeekAndNoParameter()
    {
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var method = new Method("Read", text, [], new MemberModifiers()) { Body = HandBuiltModel.Block(), DeclaringType = HandBuiltModel.Class("Owner") };
        method.TypeParametersList.Add(parameter);
        method.ContextBindingsList.Add(new ContextBinding(Optional(text), "value"));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.EmitMethodBody(method, method.Body!, writer, diagnostics);

        Assert.Equal("string Read<T>()", MethodEmitter.EmitSignature(method, diagnostics));
        Assert.Contains("var value = (string?)MistContext.Peek<MistContext.Optional<string>>();", writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void AMethodClauseIsReadAtEntryWhetherItsBodyUsesTheValue(bool readable)
    {
        var value = new LocalVariable("s", text);
        Expression result = readable ? new LocalReferenceExpression(HandBuiltModel.Node(), value) : HandBuiltModel.Literal(text, "unused");
        var body = HandBuiltModel.Block(new ReturnStatement(result, text));
        var method = new Method("Get", text, [], default) { Body = body };
        method.ContextBindingsList.Add(new ContextBinding(text, value.Name));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.EmitMethodBody(method, body, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("var s = (string)MistContext.Peek<string>();", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains(readable ? "return s;" : "return \"unused\";", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AConstructorClauseIsReadAtEntry()
    {
        var owner = HandBuiltModel.Class("Greeter");
        var constructor = new Constructor("Greeter", owner, [], default)
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(),
        };
        constructor.ContextBindingsList.Add(new ContextBinding(text, "message"));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.EmitConstructorBody(constructor, owner, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("var message = (string)MistContext.Peek<string>();", writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void CallsAndMethodValuesPassTheClosedOptionalKey(bool methodValue)
    {
        var method = OpenConsumer();
        var optional = Optional(text);
        var node = HandBuiltModel.Node();
        Expression expression = methodValue
            ? new FunctionReferenceExpression(node, null, method, new FunctionType([], optional))
            {
                TypeArguments = [optional],
                ContextTypes = [optional],
            }
            : new InvocationExpression(node, new MethodReferenceExpression(node, method, [optional]), [], optional, method, [])
            {
                ContextTypes = [optional],
            };
        var diagnostics = new DiagnosticBag();

        Assert.Contains("Get<string?>(typeof(MistContext.Optional<string>))",
            BodyEmitter.Render(expression, diagnostics), StringComparison.Ordinal);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnOpenClausePassesTheKeyItReceived()
    {
        var callee = OpenConsumer();
        var caller = OpenConsumer();
        var key = caller.TypeParametersList[0];
        var node = HandBuiltModel.Node();
        var call = new InvocationExpression(node, new MethodReferenceExpression(node, callee, [key]), [], key, callee, [])
        {
            ContextTypes = [key],
        };
        var diagnostics = new DiagnosticBag();
        using var entering = ContextKeyWitnesses.Entering(caller);

        Assert.Equal("Get<T>(__context_0)", BodyEmitter.Render(call, diagnostics));
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    private static Method OpenConsumer()
    {
        var owner = HandBuiltModel.Class("Erased");
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var method = new Method("Get", parameter, [], new MemberModifiers { IsStatic = true }) { DeclaringType = owner };
        method.TypeParametersList.Add(parameter);
        method.ContextBindingsList.Add(new ContextBinding(parameter, "value"));
        return method;
    }

    private UnionType Optional(IMistType inner)
    {
        return new UnionType([inner, model.Type("Void")]);
    }
}