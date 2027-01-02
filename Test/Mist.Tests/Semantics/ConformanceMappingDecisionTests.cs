using System.Reflection;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ConformanceMappingDecisionTests
{
    private static readonly ClassType Integer = HandBuiltModel.Class("Int32");
    private static readonly ClassType Text = HandBuiltModel.Class("String");

    private readonly ClassType conformer = HandBuiltModel.Class("Box");
    private readonly AbstractType contract = Abstract("IBox");

    [Fact]
    public void OnlyTheSelectedAssemblyMapsAConformance()
    {
        var target = typeof(ConformanceMappingDecisionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(ConformanceBuilder).Assembly;

        foreach(var type in new[]
            { typeof(ConformanceMapping), typeof(IConformanceEntities), typeof(IConformanceClosing), typeof(ReachedAbstract), typeof(ConformanceRefusal) })
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
        }
    }

    [Theory]
    [InlineData("class", "abstract", false, "registered")]
    [InlineData("class", "abstract", true, "construct, registered")]
    [InlineData("failed", "abstract", false, "")]
    [InlineData("failed", "abstract", true, "construct")]
    [InlineData("class", "failed", false, "")]
    [InlineData("class", "failed", true, "")]
    [InlineData("failed", "failed", false, "")]
    [InlineData("abstract", "abstract", false, "SourceNotConcrete")]
    [InlineData("abstract", "class", false, "SourceNotConcrete")]
    [InlineData("class", "class", false, "TargetNotAbstract")]
    [InlineData("class", "class", true, "construct, TargetNotAbstract")]
    public void BothNamesAreResolvedAndAtMostOneRefusalFollows(string source, string target, bool isGeneric, string expected)
    {
        var slot = Member(contract, "Size", Integer);
        var entities = Block([new(contract, contract, new Closing())], new MethodGroupResult([Member(conformer, "Count", Integer)]));
        entities.Conformer = Kind(source);
        entities.Named = new NamedAbstract(Kind(target), isGeneric ? [Text] : null);

        _ = Build(entities, "Count as Size;");

        Assert.Equal(["conformer", "abstract", .. expected.Split(", ", StringSplitOptions.RemoveEmptyEntries)], entities.Steps);
        Assert.Equal(expected.EndsWith("registered", StringComparison.Ordinal) ? 1 : 0, entities.Program.Count);
        Assert.Equal(entities.Program, entities.OnConformer);
        Assert.All(entities.Program, each => Assert.Same(slot, Assert.IsType<MethodMapping>(Assert.Single(each.Mappings)).Target));
    }

    [Fact]
    public void ARefusedMappingKeepsItsNameBesideTheOthersAndIsReportedOnce()
    {
        _ = Member(contract, "Size", Integer);
        _ = Member(contract, "Label", Text);
        var entities = Block([new(contract, contract, new Closing())], new MethodGroupResult([Member(conformer, "Count", Integer)]));

        var conformance = Build(entities, "Count as Absent; Count as Size; Count as Label;");

        Assert.Equal(["Size"], conformance.Mappings.Select(mapping => mapping.TargetName));
        Assert.Equal(["Absent", "Label"], conformance.UnresolvedTargets);
        Assert.Equal(["UnresolvedSlot", "UnsatisfiedMapping"], entities.Steps.Skip(2).Take(2));
        Assert.Equal(2, entities.Searches);
    }

    [Fact]
    public void AClosedSlotIsACopyThatKeepsTheDeclaredOneAndAnUntouchedSlotIsItself()
    {
        var parameter = HandBuiltModel.Class("T");
        var generic = Member(contract, "Get", parameter, Integer, parameter);
        var plain = Member(contract, "Get", Integer);
        var closing = new Closing { Types = { [parameter] = Text } };
        var closer = new ConstructedType(contract, [Text]);
        var entities = Block([new(closer, contract, closing)],
            new MethodGroupResult([Member(conformer, "Read", Text, Integer, Text), Member(conformer, "Read", Integer)]));

        var mappings = Build(entities, "Read as Get;").Mappings.Cast<MethodMapping>().ToList();

        Assert.Equal([generic, plain], mappings.Select(mapping => mapping.DeclaredSlot));
        Assert.Equal([Text, Integer], mappings.Select(mapping => mapping.Target.ReturnType));
        Assert.Same(generic.ParametersList[0], mappings[0].Target.ParametersList[0]);
        Assert.Same(Text, mappings[0].Target.ParametersList[1].Type);
        Assert.Same(plain, mappings[1].Target);
        Assert.All(mappings, mapping => Assert.Same(closer, mapping.Declarer));
    }

    [Fact]
    public void AnExpandedPackReplacesItsParameterInPlace()
    {
        var slot = Member(contract, "Call", Integer, Text, Integer);
        Parameter[] elements = [new("a1", Integer), new("a2", Integer)];
        var closing = new Closing { Packs = { [slot.ParametersList[0]] = elements } };
        var entities = Block([new(contract, contract, closing)], new MethodGroupResult([Member(conformer, "Run", Integer, Integer, Integer, Integer)]));

        var mapping = Assert.IsType<MethodMapping>(Assert.Single(Build(entities, "Run as Call;").Mappings));

        Assert.Equal([.. elements, slot.ParametersList[1]], mapping.Target.ParametersList);
        Assert.Same(slot, mapping.DeclaredSlot);
    }

    [Fact]
    public void ASecondMatchCancelsEverySlotOfItsMappingAndStopsTheSearch()
    {
        var other = Abstract("IOther");
        _ = Member(contract, "Get", Text);
        _ = Member(other, "Get", Integer);
        var methods = new[] { Member(conformer, "Read", Text), Member(conformer, "Read", Integer), Member(conformer, "Read", Integer), Member(conformer, "Read", Integer) };
        var entities = Block([new(contract, contract, new Closing()), new(other, other, new Closing())], new MethodGroupResult(methods));

        var conformance = Build(entities, "Read as Get;");

        Assert.Empty(conformance.Mappings);
        Assert.Equal(["Get"], conformance.UnresolvedTargets);
        Assert.Equal([.. methods, methods[0], methods[1], methods[2]], entities.Closed);
        Assert.Equal(1, entities.Mapped);
    }

    [Theory]
    [InlineData(false, false, false, false, true)]
    [InlineData(true, false, true, false, true)]
    [InlineData(true, true, true, true, true)]
    [InlineData(true, false, false, false, false)]
    [InlineData(false, false, true, false, false)]
    [InlineData(true, true, true, false, false)]
    public void AMethodAnswersOnlyASlotThatReturnsTheSameWay(bool slotRef, bool slotReadonly, bool sourceRef, bool sourceReadonly, bool answers)
    {
        var slot = new Method("Get", Integer, [], new MemberModifiers { IsRef = slotRef, ReturnsReadonlyRef = slotReadonly });
        contract.MethodsList.Add(slot);
        var source = new Method("Read", Integer, [], new MemberModifiers { IsRef = sourceRef, ReturnsReadonlyRef = sourceReadonly });
        var entities = Block([new(contract, contract, new Closing())], new MethodGroupResult([source]));

        Assert.Equal(answers ? 1 : 0, Build(entities, "Read as Get;").Mappings.Count);
    }

    [Theory]
    [InlineData("method")]
    [InlineData("return")]
    [InlineData("property")]
    public void AnUnresolvedSignatureMatchesNothingNotEvenAnother(string place)
    {
        var failed = ErrorType.Instance;
        _ = place == "property" ? null : Member(contract, "Get", place == "return" ? failed : Integer, place == "method" ? failed : Integer);
        if(place == "property")
        {
            contract.PropertiesList.Add(new Property("Get", failed, DeclarationFragments.Public));
        }

        LookupResult source = place == "property"
            ? new PropertyResult(new Property("Read", failed, DeclarationFragments.Public), conformer, [])
            : new MethodGroupResult([Member(conformer, "Read", place == "return" ? failed : Integer, place == "method" ? failed : Integer)]);
        var entities = Block([new(contract, contract, new Closing())], source);

        Assert.Empty(Build(entities, "Read as Get;").Mappings);
        Assert.Equal("UnsatisfiedMapping", entities.Steps[2]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SlotsOfBothKindsAreReadButOnlyTheKindFoundAnswers(bool findsProperty)
    {
        var method = Member(contract, "Get", Integer);
        var property = new Property("Get", Integer, DeclarationFragments.Public);
        contract.PropertiesList.Add(property);
        LookupResult source = findsProperty
            ? new PropertyResult(new Property("Read", Integer, DeclarationFragments.Public), conformer, [])
            : new MethodGroupResult([Member(conformer, "Read", Integer)]);

        var mapping = Assert.Single(Build(Block([new(contract, contract, new Closing())], source), "Read as Get;").Mappings);

        Assert.Same(findsProperty ? property : method, mapping is PropertyMapping mapped ? mapped.Target : ((MethodMapping)mapping).Target);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASlotWithParametersIsFilledForTheComparisonAndMappedAsDeclared(bool isParameterized)
    {
        var element = HandBuiltModel.Class("Element");
        var slot = Member(contract, "Get", element, element);
        var property = new Property("Get", element, DeclarationFragments.Public);
        contract.PropertiesList.Add(property);
        var associated = new TypeSlot("Item", 0, contract.Scope, contract);
        if(isParameterized)
        {
            associated.TypeParametersList.Add(new TypeParameter("U", 0, contract.Scope, contract));
        }

        contract.TypeSlotsList.Add(associated);
        var methods = Block([new(contract, contract, new Closing())], new MethodGroupResult([Member(conformer, "Read", Text, Text)]));
        var properties = Block([new(contract, contract, new Closing())], new PropertyResult(new Property("Read", Text, DeclarationFragments.Public), conformer, []));
        methods.Fillers[element] = properties.Fillers[element] = Text;

        var mapped = Build(methods, "Read as Get;").Mappings;
        var answered = Build(properties, "Read as Get;").Mappings;

        Assert.Equal(isParameterized ? 1 : 0, mapped.Count);
        Assert.Equal(isParameterized ? 1 : 0, answered.Count);
        Assert.All(mapped, mapping => Assert.Same(slot, Assert.IsType<MethodMapping>(mapping).Target));
        Assert.All(answered, mapping => Assert.Same(property, Assert.IsType<PropertyMapping>(mapping).Target));
    }

    private Entities Block(IReadOnlyList<ReachedAbstract> reached, LookupResult source)
    {
        return new Entities { Conformer = conformer, Named = new NamedAbstract(contract, null), Abstracts = reached, Source = source };
    }

    private static ConformanceDeclaration Build(Entities entities, string mappings)
    {
        new ConformanceMapping(ParsedSyntax.Parse($"with Box : IBox {{ {mappings} }}", MistParser.WithPositions.ParseWithDeclaration), entities).Build();

        return entities.Program.SingleOrDefault()!;
    }

    private MistType Kind(string kind)
    {
        return kind switch
        {
            "class" => conformer,
            "abstract" => contract,
            _ => ErrorType.Instance,
        };
    }

    private static AbstractType Abstract(string name)
    {
        return new AbstractType(name, "Probe", new Scope(null), null, null);
    }

    private static Method Member(MemberType owner, string name, IMistType returns, params IMistType[] parameters)
    {
        var method = new Method(name, returns, [.. parameters.Select((type, i) => new Parameter($"p{i}", type))], DeclarationFragments.Public)
        {
            DeclaringType = owner,
        };
        owner.MethodsList.Add(method);
        return method;
    }

    private sealed class Closing : IConformanceClosing
    {
        public Dictionary<IMistType, IMistType> Types { get; } = [];

        public Dictionary<IParameter, IReadOnlyList<IParameter>> Packs { get; } = [];

        public IMistType Apply(IMistType written)
        {
            return Types.GetValueOrDefault(written, written);
        }

        public IReadOnlyList<IParameter>? Expand(IParameter parameter)
        {
            return Packs.GetValueOrDefault(parameter);
        }
    }

    private sealed class Entities : IConformanceEntities
    {
        public required IMistType Conformer { get; set; }

        public required NamedAbstract Named { get; set; }

        public required IReadOnlyList<ReachedAbstract> Abstracts { get; init; }

        public required LookupResult Source { get; init; }

        public Dictionary<IMistType, IMistType> Fillers { get; } = [];

        public List<string> Steps { get; } = [];

        public List<IMethod> Closed { get; } = [];

        public List<ConformanceDeclaration> OnConformer { get; } = [];

        public List<ConformanceDeclaration> Program { get; } = [];

        public int Searches { get; private set; }

        public int Mapped { get; private set; }

        public IMistType ResolveConformer()
        {
            Steps.Add("conformer");
            return Conformer;
        }

        public NamedAbstract ResolveAbstract()
        {
            Steps.Add("abstract");
            return Named;
        }

        public bool IsFailed(IMistType resolved)
        {
            return resolved is ErrorType;
        }

        public IMistType Construct(IMistType conforming, IMistType definition, IReadOnlyList<IMistType> arguments)
        {
            Steps.Add("construct");
            return new ConstructedType(definition, arguments);
        }

        public IReadOnlyList<ReachedAbstract> Reached(IConcreteType conformer, IMistType named)
        {
            return Abstracts;
        }

        public LookupResult Find(IConcreteType conformer, MemberMappingNode mapping)
        {
            Searches++;
            return Source;
        }

        public IReadOnlyList<IMethod>? MethodsOf(LookupResult source)
        {
            return (source as MethodGroupResult)?.Methods;
        }

        public IConformanceClosing ClosingOfProperty(PropertyResult source)
        {
            return new Closing();
        }

        public IConformanceClosing ClosingOfMethod(LookupResult source, IMethod method)
        {
            Closed.Add(method);
            return new Closing();
        }

        public IMistType Applied(IMistType written, IMistType declarer, IConcreteType conformer)
        {
            return Fillers.GetValueOrDefault(written, written);
        }

        public string? MethodSignature(IMethod method, IConformanceClosing? closing)
        {
            var types = method.Parameters.Select(parameter => parameter.Type).ToList();
            return types.Exists(IsFailed) ? null : string.Join(",", types.Select(type => type.Name));
        }

        public string? TypeSignature(IMistType written, IMethod? within)
        {
            return IsFailed(written) ? null : written.Name;
        }

        public IMethod CopyMethod(IMethod method, IMistType returnType, IReadOnlyList<IParameter> parameters)
        {
            return new Method(method.Name, returnType, [.. parameters.Cast<Parameter>()], method.Modifiers);
        }

        public IParameter CopyParameter(IParameter parameter, IMistType closed)
        {
            return new Parameter(parameter.Name, closed, parameter.Modifier);
        }

        public IProperty CopyProperty(IProperty property, IMistType closed)
        {
            return new Property(property.Name, closed, property.Modifiers);
        }

        public IMemberMapping MapMethod(IConcreteType conformer, IMethod source, IMethod target, IMethod declared, IMistType declarer)
        {
            Mapped++;
            return new MethodMapping((Method)source, (Method)target, declarer) { DeclaredSlot = (Method)declared };
        }

        public IMemberMapping MapProperty(IProperty source, IProperty target, IMistType declarer)
        {
            return new PropertyMapping((Property)source, (Property)target, declarer);
        }

        public IConformanceDeclaration Declare(
            IConcreteType conformer, IMistType named, IReadOnlyList<IMemberMapping> mappings, IReadOnlyList<string> unresolved)
        {
            Steps.Add("registered");
            return new ConformanceDeclaration(conformer, named, "Probe", [.. mappings.Cast<MemberMapping>()], unresolved, HandBuiltModel.Node());
        }

        public void AddToConformer(IConcreteType conformer, IConformanceDeclaration conformance)
        {
            OnConformer.Add((ConformanceDeclaration)conformance);
        }

        public void AddToProgram(IConformanceDeclaration conformance)
        {
            Program.Add((ConformanceDeclaration)conformance);
        }

        public void Refuse(ConformanceRefusal refusal, IMistType conforming, IMistType named, MemberMappingNode? mapping)
        {
            Steps.Add(refusal.ToString());
        }
    }
}