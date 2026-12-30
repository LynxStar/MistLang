// Conformance assignability is asserted on the resolved model: a sample that uses only the concrete
// type can run without exercising its abstract conformance.

using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Scaffolding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ConformanceResolutionTests
{
    /// <summary>
    /// The bool overload is here to make TWO candidates. With one, OverloadResolution returns it
    /// without running applicability, so the test would pass with the conformance invisible.
    /// </summary>
    [Fact]
    public void ARetroactiveConformance_MakesAnAbstractTypedOverloadApplicable()
    {
        var f = new Fixture();
        f.Logger.ConformancesList.Add(new ConformanceDeclaration(f.Logger, f.Named, "Probe", [], [], ParsedSyntax.Parse("with Logger : INamed { GetLabel as Name; }", MistParser.WithPositions.ParseWithDeclaration)));
        _ = f.Types.Binding.Local("logger", f.Logger);
        var sink = HandBuiltModel.Class("Sink");
        f.Types.Binding.Register(sink);
        _ = TypeAliasResolutionTests.AddOverload(sink, "Take", f.Integer, f.Named);
        _ = TypeAliasResolutionTests.AddOverload(sink, "Take", f.Integer, f.Types.Binding.Built.Type("Boolean"));

        var invocation = Assert.IsType<InvocationExpression>(f.Types.Declare("var chosen = Sink.Take(logger);").Initializer);

        Assert.NotNull(invocation.Method);
        var parameter = Assert.Single(invocation.Method.ParametersList);
        Assert.Equal("Probe.INamed", parameter.Type.FullyQualifiedName);
    }

    [Fact]
    public void AMappingResolvesBothEnds_ToTheDeclaredMembers()
    {
        var f = new Fixture();
        f.Build("with Logger : INamed { GetLabel as Name; }");
        var mapping = Assert.IsType<MethodMapping>(Assert.Single(Assert.Single(f.Logger.ConformancesList).Mappings));

        Assert.Equal("GetLabel", mapping.Source.Name);
        Assert.Equal("Name", mapping.Target.Name);
    }

    [Fact]
    public void ARetroactiveConformance_StaysOutOfTheBaseAbstractTypes()
    {
        var f = new Fixture();

        f.Build("with Logger : INamed { GetLabel as Name; }");

        Assert.Empty(f.Logger.BaseAbstractTypes);
    }

    [Fact]
    public void ASlotReachedOnlyByConformance_DoesNotResolveOnTheConcreteType()
    {
        var f = new Fixture();
        f.Logger.ConformancesList.Add(new ConformanceDeclaration(f.Logger, f.Named, "Probe", [], [], ParsedSyntax.Parse("with Logger : INamed { GetLabel as Name; }", MistParser.WithPositions.ParseWithDeclaration)));
        var found = TypeMemberLookup.Find(
            f.Logger,
            LookupRequest.Member("Name", MemberVisibility.InstanceAndStatic, null));

        _ = Assert.IsType<NotFoundResult>(found);
    }

    [Fact]
    public void AnInheritedSlot_RecordsTheDeclaringAbstractRatherThanTheNamedOne()
    {
        var f = new Fixture();
        var mapping = Assert.Single(f.InheritedSlots().Mappings, candidate => candidate.TargetName == "Inherited");

        Assert.Equal("Probe.IBase", mapping.Declarer.FullyQualifiedName);
    }

    [Fact]
    public void ASlotDeclaredOnTheNamedAbstract_RecordsThatAbstract()
    {
        var f = new Fixture();
        var mapping = Assert.Single(f.InheritedSlots().Mappings, candidate => candidate.TargetName == "Join");

        Assert.Equal("Probe.IWithArgs", mapping.Declarer.FullyQualifiedName);
    }

    [Theory]
    [InlineData("IBase<int, int>", "", "int", "int")]
    [InlineData("IDerived<int>", "public abstract IDerived<U> : IBase<U, U> { }", "int", "int")]
    [InlineData("IDerived<int>", "public abstract IMiddle<A, B> : IBase<B, A[]> { } public abstract IDerived<V> : IMiddle<V, string> { }", "string", "int[]")]
    public void GenericSlotMappings_RecordClosedDeclarersAndSignatures(
        string target, string inheritance, string valueType, string inputType)
    {
        var f = new Fixture();
        _ = f.Types.RegisterArray();
        var basis = f.Contract("IBase<,>", "TValue", "TInput");
        var value = basis.TypeParametersList[0];
        var input = basis.TypeParametersList[1];
        _ = BindingFragments.Member(basis, "Convert", value, input);
        _ = Fixture.Property(basis, "Value", value);
        Fixture.GenericMethod(basis, "Keep", value);

        if(inheritance.Length != 0)
        {
            var derived = f.Contract("IDerived<>", "U");
            var u = derived.TypeParametersList[0];
            if(valueType == "string")
            {
                var middle = f.Contract("IMiddle<,>", "A", "B");
                middle.BaseAbstractTypes.Add(f.Close(basis, middle.TypeParametersList[1],
                    f.Types.Resolver.ConstructArray(middle.TypeParametersList[0], length: null)));
                derived.BaseAbstractTypes.Add(f.Close(middle, u, f.Text));
            }
            else
            {
                derived.BaseAbstractTypes.Add(f.Close(basis, u, u));
            }
        }

        var conformer = f.Class("Mapper");
        var closedValue = f.Types.Resolve(valueType);
        _ = BindingFragments.Member(conformer, "ConvertImpl", closedValue, f.Types.Resolve(inputType));
        _ = Fixture.Property(conformer, "Stored", closedValue);
        Fixture.GenericMethod(conformer, "KeepImpl", closedValue);

        f.Build($"with Mapper : {target} {{ ConvertImpl as Convert; Stored as Value; KeepImpl as Keep; }}");

        Assert.Empty(f.Errors);
        var mappings = Assert.Single(conformer.ConformancesList).Mappings;
        var method = Assert.IsType<MethodMapping>(Assert.Single(mappings, mapping => mapping.TargetName == "Convert"));
        var property = Assert.IsType<PropertyMapping>(Assert.Single(mappings, mapping => mapping.TargetName == "Value"));
        var genericMethod = Assert.IsType<MethodMapping>(Assert.Single(mappings, mapping => mapping.TargetName == "Keep"));
        var declarer = Assert.IsType<ConstructedType>(method.Declarer);

        Assert.Equal("Probe.IBase<,>", declarer.Definition.FullyQualifiedName);
        Assert.Same(method.Source.ReturnType, declarer.TypeArguments[0]);
        Assert.Same(method.Source.ParametersList[0].Type, declarer.TypeArguments[1]);
        Assert.Same(declarer, property.Declarer);
        Assert.Same(declarer, genericMethod.Declarer);
        Assert.Same(method.Source.ReturnType, method.Target.ReturnType);
        Assert.Same(method.Source.ParametersList[0].Type, Assert.Single(method.Target.ParametersList).Type);
        Assert.Same(property.Source.Type, property.Target.Type);
        Assert.NotNull(property.Target.Getter);
        Assert.NotNull(property.Target.Setter);
        Assert.Same(property.Source.Type, genericMethod.Target.ParametersList[0].Type);
        var methodParameter = Assert.Single(genericMethod.Target.TypeParametersList);
        Assert.Same(methodParameter, genericMethod.Target.ReturnType);
        Assert.Same(methodParameter, genericMethod.Target.ParametersList[1].Type);

        var definition = Assert.IsType<AbstractType>(declarer.Definition);
        Assert.Same(Assert.Single(definition.MethodsList.Single(method => method.Name == "Keep").TypeParametersList), methodParameter);
        Assert.Same(definition.TypeParametersList[0], definition.MethodsList[0].ReturnType);
        Assert.Same(definition.TypeParametersList[0], Assert.Single(definition.PropertiesList).Type);
    }

    [Fact]
    public void AMemberInheritedFromABaseClass_CanAnswerASlot()
    {
        var f = new Fixture();
        var basis = f.Class("Base");
        _ = BindingFragments.Member(basis, "Label", f.Text);
        var derived = f.Class("Derived");
        derived.BaseType = basis;

        f.Build("with Derived : INamed { Label as Name; }");

        var mapping = Assert.IsType<MethodMapping>(Assert.Single(Assert.Single(derived.ConformancesList).Mappings));

        Assert.Equal("Label", mapping.Source.Name);
    }

    [Theory]
    [InlineData("IReadBase<int>, IReadBase<string>", "")]
    [InlineData("IReadBase<string>, IReadBase<int>", "")]
    [InlineData("IBranch<int>, IBranch<string>", "public abstract IBranch<U> : IReadBase<U> { }")]
    [InlineData("IBranch<string>, IBranch<int>", "public abstract IBranch<U> : IReadBase<U> { }")]
    [InlineData("ILeft<int>, IRight<int>, IReadBase<string>", "public abstract ILeft<U> : IReadBase<U> { } public abstract IRight<V> : IReadBase<V> { }")]
    public void DifferentBaseConstructions_MapByClosedSignature(string bases, string inheritance)
    {
        var f = new Fixture();
        var basis = f.Contract("IReadBase<>", "T");
        var t = basis.TypeParametersList[0];
        _ = BindingFragments.Member(basis, "Read", t);
        _ = BindingFragments.Member(basis, "Echo", t, t);
        _ = BindingFragments.Member(basis, "Count", f.Integer);
        _ = Fixture.Property(basis, "Value", t);
        if(inheritance.Contains("IBranch", StringComparison.Ordinal))
        {
            f.RegisterBranch("IBranch<>", basis);
        }
        else if(inheritance.Length != 0)
        {
            f.RegisterBranch("ILeft<>", basis);
            f.RegisterBranch("IRight<>", basis);
        }

        var both = f.Contract("IBoth");
        both.BaseAbstractTypes.AddRange(bases.Split(", ").Select(name => Assert.IsType<ConstructedType>(f.Types.Resolve(name))));
        var dual = f.Class("Dual");
        _ = BindingFragments.Member(dual, "ReadInt", f.Integer);
        _ = BindingFragments.Member(dual, "ReadText", f.Text);
        _ = BindingFragments.Member(dual, "Echo", f.Integer, f.Integer);
        _ = BindingFragments.Member(dual, "Echo", f.Text, f.Text);
        _ = BindingFragments.Member(dual, "Size", f.Integer);
        _ = Fixture.Property(dual, "Number", f.Integer);
        _ = Fixture.Property(dual, "Text", f.Text);

        f.Build("with Dual : IBoth { ReadInt as Read; ReadText as Read; Echo as Echo; Size as Count; Number as Value; Text as Value; }");

        Assert.Empty(f.Errors);
        var mappings = Assert.Single(dual.ConformancesList).Mappings;
        Assert.Equal(8, mappings.Count);

        foreach(var group in mappings.GroupBy(mapping => Assert.IsType<ConstructedType>(mapping.Declarer)))
        {
            Assert.Equal(4, group.Count());
            Assert.Equal("Probe.IReadBase<>", group.Key.Definition.FullyQualifiedName);
            var argument = Assert.Single(group.Key.TypeArguments);

            foreach(var mapping in group)
            {
                if(mapping is MethodMapping method)
                {
                    Assert.Same(method.Source.ReturnType, method.Target.ReturnType);
                    Assert.Equal(method.Source.ParametersList.Select(parameter => parameter.Type), method.Target.ParametersList.Select(parameter => parameter.Type));

                    if(method.TargetName != "Count")
                    {
                        Assert.Same(argument, method.Target.ReturnType);
                    }
                }
                else if(mapping is PropertyMapping property)
                {
                    Assert.Same(argument, property.Target.Type);
                    Assert.Same(property.Source.Type, property.Target.Type);
                }
            }
        }

        Assert.Equal(2, mappings.Select(mapping => mapping.Declarer).Distinct().Count());
    }

    [Fact]
    public void AMappingNamingNoSlot_IsRefused()
    {
        var f = new Fixture();

        f.Build("with Logger : INamed { GetLabel as Absent; }");

        _ = Assert.Single(f.Errors, d => d.Number.Value == "MIST0401");
    }

    [Fact]
    public void AMappingNamingNoSourceMember_IsRefused()
    {
        var f = new Fixture();

        f.Build("with Logger : INamed { Absent as Name; }");

        _ = Assert.Single(f.Errors, d => d.Number.Value == "MIST0402");
    }

    [Fact]
    public void AMappingAcrossMemberKinds_IsRefused()
    {
        var f = new Fixture();
        _ = Fixture.Property(f.Class("Holder"), "Caption", f.Text);

        f.Build("with Holder : INamed { Caption as Name; }");

        _ = Assert.Single(f.Errors, d => d.Number.Value == "MIST0402");
    }

    [Fact]
    public void AMappingToAMethodOfTheWrongArity_IsRefused()
    {
        var f = new Fixture();
        _ = BindingFragments.Member(f.Class("Wide"), "Wrong", f.Text, f.Integer);

        f.Build("with Wide : INamed { Wrong as Name; }");

        _ = Assert.Single(f.Errors, d => d.Number.Value == "MIST0402");
    }

    [Fact]
    public void AnAbstractDeclaredToConform_IsRefused()
    {
        var f = new Fixture();
        _ = BindingFragments.Member(f.Contract("IOther"), "Other", f.Text);

        f.Build("with INamed : IOther { Name as Other; }");

        _ = Assert.Single(f.Errors, d => d.Number.Value == "MIST0396");
    }

    [Fact]
    public void AConformanceToAConcreteType_IsRefused()
    {
        var f = new Fixture();

        f.Build("with Logger : Logger { GetLabel as GetLabel; }");

        _ = Assert.Single(f.Errors, d => d.Number.Value == "MIST0397");
    }

    /// <summary>
    /// Refused by the conformance rule of Stage 5, not here.
    /// </summary>
    [Fact]
    public void AConformanceRestatingTheBaseList_IsRecordedAndLeavesTheAbstractReachableTwice()
    {
        var f = new Fixture();
        var conformer = f.Class("Nominal");
        conformer.BaseAbstractTypes.Add(f.Named);
        _ = BindingFragments.Member(conformer, "Name", f.Text);

        f.Build("with Nominal : INamed { Name as Name; }");

        _ = Assert.Single(conformer.ConformancesList);
        Assert.Equal(
            ["Probe.INamed"],
            conformer.BaseAbstractTypes.Select(abstractBase => abstractBase.FullyQualifiedName));
    }

    [Fact]
    public void TwoBlocksNamingOneAbstract_AreBothRecorded()
    {
        var f = new Fixture();
        const string block = "with Logger : INamed { GetLabel as Name; }";

        f.Build(block, block);

        Assert.Equal(2, f.Logger.ConformancesList.Count);
    }

    [Fact]
    public void AnUnresolvableTarget_IsReportedOnlyAsUnresolved()
    {
        var f = new Fixture();

        f.Build("with Absent : INamed { Whatever as Name; }");

        _ = Assert.Single(f.Errors, d => d.Number.Value == "MIST0298");
        Assert.DoesNotContain(f.Errors, d => d.Number.Value == "MIST0396");
    }

    private sealed class Fixture
    {
        public TypeResolutionFragments Types { get; } = new();
        public AbstractType Named { get; }
        public ClassType Logger { get; }
        public ClassType Integer => Types.Binding.Built.Type("Int32");
        public ClassType Text => Types.Binding.Built.Type("String");
        public IEnumerable<Diagnostic> Errors => Types.Binding.Diagnostics.ToImmutableArray().Where(d => d.Severity == DiagnosticSeverity.Error);

        public Fixture()
        {
            Named = Contract("INamed");
            _ = BindingFragments.Member(Named, "Name", Text);
            Logger = Class("Logger");
            _ = BindingFragments.Member(Logger, "GetLabel", Text);
        }

        public ConformanceDeclaration InheritedSlots()
        {
            var basis = Contract("IBase");
            _ = BindingFragments.Member(basis, "Inherited", Text);
            var withArgs = Contract("IWithArgs");
            withArgs.BaseAbstractTypes.Add(basis);
            _ = BindingFragments.Member(withArgs, "Join", Text, Text, Integer);
            var joiner = Class("Joiner");
            _ = BindingFragments.Member(joiner, "DoJoin", Text, Text, Integer);
            _ = BindingFragments.Member(joiner, "FromBase", Text);

            Build("with Joiner : IWithArgs { DoJoin as Join; FromBase as Inherited; }");

            return Assert.Single(joiner.ConformancesList);
        }

        public AbstractType Contract(string name, params string[] parameters)
        {
            var type = new AbstractType(name, "Probe", Types.Binding.Types, null, null);
            foreach(var parameter in parameters)
            {
                _ = DeclarationFragments.Parameter(type, type.Scope, parameter);
            }

            Types.Binding.Register(type);
            return type;
        }

        public ClassType Class(string name)
        {
            var type = HandBuiltModel.Class(name);
            Types.Binding.Register(type);
            return type;
        }

        public ConstructedType Close(IMistType definition, params IMistType[] arguments)
        {
            return Types.Binding.Built.Interner.GetOrCreateConstructedType(definition, arguments);
        }

        public void RegisterBranch(string name, AbstractType basis)
        {
            var branch = Contract(name, "U");
            branch.BaseAbstractTypes.Add(Close(basis, branch.TypeParametersList[0]));
        }

        public void Build(params string[] blocks)
        {
            foreach(var text in blocks)
            {
                var declaration = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseWithDeclaration);
                Types.Binding.Builder.PendingConformances.Add(new PendingConformance(declaration, Types.Binding.Types, "Probe"));
            }

            new ConformanceBuilder(Types.Binding.Builder, Types.Resolver).BuildAll();
        }

        public static Property Property(MemberType owner, string name, IMistType type)
        {
            var property = new Property(name, type, DeclarationFragments.Public)
            {
                DeclaringType = owner,
                Getter = new PropertyAccessor(),
                Setter = new PropertyAccessor(),
            };
            owner.PropertiesList.Add(property);
            return property;
        }

        public static void GenericMethod(MemberType owner, string name, IMistType value)
        {
            var scope = new MethodScope(owner.Scope);
            var parameter = new TypeParameter("U", 0, scope, owner);
            var method = new Method(name, parameter, [new Parameter("value", value), new Parameter("other", parameter)], DeclarationFragments.Public)
            {
                DeclaringType = owner,
                Scope = scope,
            };
            parameter.DeclaringMethod = method;
            method.TypeParametersList.Add(parameter);
            owner.MethodsList.Add(method);
        }
    }
}