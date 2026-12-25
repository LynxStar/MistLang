// Tier 3 (Component): what a conformer emits for a GENERIC abstract's default. Asserted on the emitted
// text because the failure the sample would see is Roslyn's: a default restated with the abstract's T,
// in its body or its signature, in a class where no T is in scope.

using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed partial class RestatedDefaultEmissionTests : ProgramModelProbe
{
    public RestatedDefaultEmissionTests()
        : base("MistRestatedDefault_")
    {
    }

    protected override string Fixtures { get; } = """
        public abstract Holder<T>
        {
            T Item();

            T Same()
            {
                T held = Item();
                return held;
            }
        }

        public class IntHolder : Holder<int>
        {
            public int Item()
            {
                return 5;
            }
        }

        public class Wrapper<U> : Holder<U>
        {
            private U held;

            public Wrapper(U held)
            {
                this.held = held;
            }

            public U Item()
            {
                return held;
            }
        }
        """;

    protected override string Preamble { get; } = "";

    [GeneratedRegex(@"\bT\b")]
    private static partial Regex AbstractParameter();

    private string EmitType(string fullyQualifiedName)
    {
        var model = BuildModel(statement: "", extraTypes: "", extraPreamble: "", out _);
        var type = Assert.IsAssignableFrom<DeclaredType>(model.TypesByFQN[fullyQualifiedName]);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var anyEmitted = false;

        TypeEmitter.Emit(type, ConstraintClosureMap.Build(model, diagnostics), model.VariadicUses, writer, diagnostics, ref anyEmitted);

        return writer.ToString();
    }

    [Fact]
    public void ADefaultIsRestatedWithTheConformerArgumentInSignatureAndBody()
    {
        var text = EmitType("Probe.IntHolder");

        Assert.Contains("public int Same()", text);
        Assert.Contains("int held = ", text);
        Assert.DoesNotMatch(AbstractParameter(), text);
    }

    [Fact]
    public void AGenericConformerRestatesUnderItsOwnParameter()
    {
        var text = EmitType("Probe.Wrapper<>");

        Assert.Contains("public U Same()", text);
        Assert.Contains("U held = ", text);
        Assert.DoesNotMatch(AbstractParameter(), text);
    }
}

public sealed class RestatedDefaultEntryEmissionTests
{
    [Theory]
    [Trait("Tier", "2")]
    [InlineData("interface", "T")]
    [InlineData("concrete", "int")]
    [InlineData("generic", "U")]
    public void ADefaultReadsItsClausesAtEntryUnderTheTypeThatOwnsTheEmittedBody(string route, string expectedType)
    {
        var source = new AbstractType("Source<>", "Probe", null, null, null);
        var parameter = new TypeParameter("T", 0, source.Scope, source);
        source.TypeParametersList.Add(parameter);
        var handle = new ClassType("Handle", "Probe", null, null, null)
        {
            Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear },
        };
        handle.MethodsList.Add(new Method("Drop", new ClassType("Void", "Standard", null, null, null), [], default));
        var body = new Block(null!)
        {
            Statements = [
                new Block(null!)
                {
                    Statements = [
                        new LocalDeclarationStatement(new LocalVariable("held", handle), null),
                        new LocalDeclarationStatement(new LocalVariable("value", parameter), null),
                    ],
                },
                new ReturnStatement(new LocalReferenceExpression(null!, new LocalVariable("value", parameter)), parameter),
            ],
        };
        var method = new Method("Read", parameter, [new Parameter("held", handle)], default) { Body = body, DeclaringType = source };
        method.ContextBindingsList.Add(new ContextBinding(parameter, "value"));
        method.ContextBindingsList.Add(new ContextBinding(new ClassType("String", "Standard", null, null, null), "ignored"));
        source.MethodsList.Add(method);
        MemberType emitted = source;

        if(route != "interface")
        {
            var conformer = new ClassType(route == "generic" ? "Wrapper<>" : "Reader", "Probe", null, null, null);
            var argument = route == "generic"
                ? (MistType)new TypeParameter("U", 0, conformer.Scope, conformer)
                : new ClassType("Int32", "Standard", null, null, null);

            if(argument is TypeParameter ownParameter)
            {
                conformer.TypeParametersList.Add(ownParameter);
            }

            conformer.BaseAbstractTypes.Add(new ConstructedType(source, [argument]));
            emitted = conformer;
        }

        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        ContextLowering.Reset();

        TypeEmitter.EmitTypeBody(emitted, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, diagnostics);

        var text = writer.ToString();
        Assert.Contains($"{expectedType} Read(System.Type __context_0, Handle held)", text);
        Assert.Contains($"var value = ({expectedType})MistContext.Peek(__context_0);", text);
        Assert.Contains("var ignored = (string)MistContext.Peek<string>();", text);
        Assert.True(text.IndexOf("MistContext.Peek", StringComparison.Ordinal)
            < text.IndexOf("return value;", StringComparison.Ordinal));
        Assert.Contains("Handle held_1;", text);
        Assert.Contains($"{expectedType} value_1;", text);
        Assert.Contains("finally", text);
        Assert.Contains("held.Drop();", text);
        Assert.True(ContextLowering.Used());
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void ADefaultWithNoClauseHasNoContextLookup(bool restated)
    {
        var unit = new ClassType("Void", "Standard", null, null, null);
        var source = new AbstractType("Source", "Probe", null, null, null);
        source.MethodsList.Add(new Method("Read", unit, [], default)
        {
            Body = new Block(null!),
            DeclaringType = source,
        });
        MemberType emitted = source;

        if(restated)
        {
            var conformer = new ClassType("Reader", "Probe", null, null, null);
            conformer.BaseAbstractTypes.Add(source);
            emitted = conformer;
        }

        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        ContextLowering.Reset();

        TypeEmitter.EmitTypeBody(emitted, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, diagnostics);

        Assert.Contains("void Read()", writer.ToString());
        Assert.DoesNotContain("MistContext.Peek", writer.ToString());
        Assert.False(ContextLowering.Used());
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("ToString", "String", true)]
    [InlineData("GetHashCode", "Int32", true)]
    [InlineData("GetHashCode", "String", false)]
    [InlineData("Label", "String", false)]
    public void AClassReachingTwoDefaultsOfAnObjectMember_AnswersEachClosingWithItsOwn(string name, string returned, bool answered)
    {
        var result = new ClassType(returned, "Standard", null, null, null);
        var abstracts = new[] { "ISay", "ITag" }.Select(each => new AbstractType(each, "Probe", null, null, null)).ToList();
        foreach(var source in abstracts)
        {
            source.MethodsList.Add(new Method(name, result, [], default) { Body = new Block(null!), DeclaringType = source });
        }

        var conformer = new ClassType("Both", "Probe", null, null, null);
        conformer.BaseAbstractTypes.AddRange(abstracts);

        var type = Emitted(conformer);

        foreach(var source in abstracts)
        {
            Assert.Equal(answered, type.Contains($"return ((Probe.{source.Name})this).{name}\u01C0Default();", StringComparison.Ordinal)
                || type.Contains($"return (({source.Name})this).{name}\u01C0Default();", StringComparison.Ordinal));
            Assert.Equal(answered, Emitted(source).Contains($"sealed {TypeNameEmitter.Emit(result)} {name}\u01C0Default()", StringComparison.Ordinal));
        }

        conformer.MethodsList.Add(new Method(name, result, [], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            Body = new Block(null!),
            DeclaringType = conformer,
        });
        Assert.DoesNotContain("\u01C0Default", Emitted(conformer), StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(new int[0], new string[0])]
    [InlineData(new[] { 2 }, new[] { "public int Take_2<T1, T2>((T1, T2) u)" })]
    [InlineData(new[] { 0, 1 }, new[] { "public int Take_0(System.ValueTuple u)", "public int Take_1<T1>(System.ValueTuple<T1> u)" })]
    public void ADefaultOverAPack_IsRestatedOnceForEachWidthItIsCalledAt(int[] widths, string[] expected)
    {
        var integer = new ClassType("Int32", "Standard", null, null, null);
        var source = new AbstractType("ITake", "Probe", null, null, null);
        var pack = new TypeParameter("U", 0, source.Scope, null) { PackKind = TypePackKind.Unbracketed };
        var method = new Method("Take", integer, [new Parameter("u", new TupleType([new SpreadType(pack)])) { IsFlattened = true }], default)
        {
            Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(integer, 7L), integer)),
            DeclaringType = source,
        };
        pack.DeclaringMethod = method;
        method.TypeParametersList.Add(pack);
        source.MethodsList.Add(method);
        var conformer = new ClassType("Plain", "Probe", null, null, null);
        conformer.BaseAbstractTypes.Add(source);
        var uses = new VariadicUseRegistry();
        foreach(var width in widths)
        {
            _ = uses.Record(method, [width]);
        }

        var lines = Emitted(conformer, uses).Split('\n').Select(line => line.Trim());

        Assert.Equal(expected, lines.Where(line => line.StartsWith("public int Take", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("String", true)]
    [InlineData("Int32", false)]
    public void AClassRestatesASecondDefaultOfOneNameAndParameterCount_WhereItsSignatureDiffers(string second, bool restated)
    {
        var text = new ClassType("String", "Standard", null, null, null);
        var abstracts = new[] { "IFirst", "ISecond" }.Select(each => new AbstractType(each, "Probe", null, null, null)).ToList();
        foreach(var (source, parameter) in abstracts.Zip(["Int32", second]))
        {
            source.MethodsList.Add(new Method("Take", text, [new Parameter("a", new ClassType(parameter, "Standard", null, null, null))], default)
            {
                Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(text, source.Name), text)),
                DeclaringType = source,
            });
        }

        abstracts[1].BaseAbstractTypes.Add(abstracts[0]);
        var conformer = new ClassType("Plain", "Probe", null, null, null);
        conformer.BaseAbstractTypes.Add(abstracts[1]);

        var emitted = Emitted(conformer);

        Assert.Equal(restated, emitted.Contains("public string Take(int a)", StringComparison.Ordinal));
        Assert.Equal(restated, emitted.Contains("public string Take(string a)", StringComparison.Ordinal));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("nested nullability", "public string Take(Probe.List<string> a)")]
    [InlineData("tuple element names", "public string Take((string x, string y) a)")]
    [InlineData("kind of ref", "public string Take(ref readonly string a)")]
    [InlineData("unknown and Object", "public string Take(object a)")]
    [InlineData("a closing over unknown and unknown", "public string Take(dynamic a)")]
    [InlineData("an optional and Nullable", "public string Take(int? a)")]
    [InlineData("a tuple and ValueTuple", "public string Take((int, string) a)")]
    [InlineData("a nested optional and Nullable", "public string Take(Probe.List<int?> a)")]
    [InlineData("borrowed and ref", "public string Take(scoped ref Gauge a)")]
    public void AClassRestatesOneOfTwoDefaultsThatCSharpCannotOverload(string difference, string restated)
    {
        var text = new ClassType("String", "Standard", null, null, null);
        var optional = new UnionType([text, new StructType("Void", "Standard", null, null, null)]);
        var list = new ClassType("List", "Probe", null, null, null);
        list.TypeParametersList.Add(new TypeParameter("T", 0, list.Scope, list));
        var integer = new StructType("Int32", "Standard", null, null, null);
        var optionalInteger = new UnionType([integer, new StructType("Void", "Standard", null, null, null)]);
        var nullable = new ConstructedType(HandBuiltClr("Nullable<>", 1), [integer]);
        var gauge = new StructType("Gauge", "Probe", null, null, null)
        {
            Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear },
        };
        Parameter[] parameters = difference switch
        {
            "nested nullability" => [new("a", new ConstructedType(list, [text])), new("a", new ConstructedType(list, [optional]))],
            "unknown and Object" => [new("a", UnknownType.Instance), new("a", new ClassType("Object", "System", null, null, null))],
            "a closing over unknown and unknown" => [new("a", new ConstructedType(list, [UnknownType.Instance])), new("a", UnknownType.Instance)],
            "an optional and Nullable" => [new("a", optionalInteger), new("a", nullable)],
            "a tuple and ValueTuple" => [new("a", new TupleType([integer, text])), new("a", new ConstructedType(HandBuiltClr("ValueTuple<,>", 2), [integer, text]))],
            "a nested optional and Nullable" => [new("a", new ConstructedType(list, [optionalInteger])), new("a", new ConstructedType(list, [nullable]))],
            "borrowed and ref" => [new("a", gauge, new ParameterModifier(false, false, OwnershipKind.Borrowed)), new("a", gauge, new ParameterModifier(false, true, default, ByRefDirection.Ref))],
            "tuple element names" => [new("a", new NamedTupleType(new TupleType([text, text]), ["x", "y"])), new("a", new NamedTupleType(new TupleType([optional, text]), ["a", "b"]))],
            _ => [new("a", text, new ParameterModifier(true, true, default, ByRefDirection.In)), new("a", text, new ParameterModifier(false, true, default, ByRefDirection.Ref))],
        };
        var conformer = new ClassType("Plain", "Probe", null, null, null);
        foreach(var (name, parameter) in new[] { "IFirst", "ISecond" }.Zip(parameters))
        {
            var source = new AbstractType(name, "Probe", null, null, null);
            source.MethodsList.Add(new Method("Take", text, [parameter], default)
            {
                Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(text, name), text)),
                DeclaringType = source,
            });
            conformer.BaseAbstractTypes.Add(source);
        }

        var take = Assert.Single(Emitted(conformer).Split('\n'), line => line.Contains(" Take(", StringComparison.Ordinal));

        Assert.Equal(restated, take.Trim());
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void AClassRestatesBothDefaultsOfOneAbstractThatDifferOnlyInNullability(bool nested)
    {
        var text = new ClassType("String", "Standard", null, null, null);
        var optional = new UnionType([text, new StructType("Void", "Standard", null, null, null)]);
        var list = new ClassType("List", "Probe", null, null, null);
        list.TypeParametersList.Add(new TypeParameter("T", 0, list.Scope, list));
        var source = new AbstractType("ITake", "Probe", null, null, null);
        foreach(var type in new IMistType[] { text, optional })
        {
            source.MethodsList.Add(new Method("Take", text, [new Parameter("a", nested ? new ConstructedType(list, [type]) : type)], default)
            {
                Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(text, "taken"), text)),
                DeclaringType = source,
            });
        }

        var conformer = new ClassType("Plain", "Probe", null, null, null);
        conformer.BaseAbstractTypes.Add(source);
        using var names = OverloadNames.Enter([source.MethodsList]);
        var emitted = Emitted(conformer);

        Assert.All(source.MethodsList, method => Assert.Contains($"public string {OverloadNames.Spelled(method)}(", emitted, StringComparison.Ordinal));
        Assert.Equal(2, source.MethodsList.Select(OverloadNames.Spelled).Distinct(StringComparer.Ordinal).Count());
    }

    private static StructType HandBuiltClr(string name, int parameters)
    {
        var type = new StructType(name, "System", null, null, null);
        type.TypeParametersList.AddRange(Enumerable.Range(0, parameters).Select(ordinal => new TypeParameter($"T{ordinal}", ordinal, type.Scope, type)));
        return type;
    }

    private static string Emitted(MemberType type, VariadicUseRegistry? uses = null)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        TypeEmitter.EmitTypeBody(type, new ConstraintClosureMap(), uses ?? new VariadicUseRegistry(), writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}