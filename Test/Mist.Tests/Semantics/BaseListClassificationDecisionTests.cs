using System.Reflection;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class BaseListClassificationDecisionTests
{
    [Fact]
    public void OnlyTheSelectedAssemblyClassifiesABaseList()
    {
        var target = typeof(BaseListClassificationDecisionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(BaseTypeResolver).Assembly;

        foreach(var type in new[] { typeof(BaseListClassification), typeof(IBaseListEntities), typeof(BaseEntryAccess), typeof(BaseEntryOutcome) })
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
        }
    }

    [Theory]
    [InlineData("class", true, "class", "Base")]
    [InlineData("struct", true, "struct", "Base")]
    [InlineData("class", true, "class<>", "Base")]
    [InlineData("class", true, "struct", "ClassListsStruct")]
    [InlineData("struct", true, "class<>", "StructListsClass")]
    [InlineData("class", false, "class", "ConcreteAmongAbstracts")]
    [InlineData("class", false, "struct", "ConcreteAmongAbstracts")]
    [InlineData("abstract", true, "class", "ConcreteAmongAbstracts")]
    [InlineData("class", true, "abstract", "Abstract")]
    [InlineData("struct", false, "abstract<>", "Abstract")]
    [InlineData("abstract", true, "abstract", "Abstract")]
    [InlineData("class", true, "enum", "NotAbstract")]
    [InlineData("abstract", false, "enum", "NotAbstract")]
    [InlineData("class", true, "failed", "UnresolvedBase")]
    [InlineData("struct", true, "failed", "UnresolvedBase")]
    [InlineData("class", false, "failed", "Ignored")]
    [InlineData("abstract", true, "failed", "Ignored")]
    public void AnEntryIsClassifiedByItsOwnerPositionAndDefinition(string owner, bool isFirst, string listed, string outcome)
    {
        var declared = Assert.IsAssignableFrom<IMemberType>(Create(owner));

        Assert.Equal(outcome, BaseListClassification.Outcome(declared, isFirst, Create(listed), listed == "failed").ToString());
    }

    [Fact]
    public void EachEntryIsRecordedBeforeTheNextIsResolvedAndAWithheldOneIsNeverResolved()
    {
        var entities = new Entities
        {
            Types = { ["Base"] = Create("class"), ["First"] = Create("abstract"), ["Last"] = Create("abstract") },
            Access = { ["Hidden"] = BaseEntryAccess.Withheld, ["First"] = BaseEntryAccess.Copied },
        };

        new BaseListClassification().Classify(Declaration("class Owner : Base, Hidden, First, Last {}"), HandBuiltModel.Class("Owner"), entities);

        Assert.Equal(
            ["resolve Base", "Base: Base", "resolve First", "copy", "First: Abstract", "resolve Last", "Last: Abstract"], entities.Trace);
    }

    [Fact]
    public void AWithheldFirstEntryLeavesNoBasePositionToTheSecond()
    {
        var entities = new Entities { Types = { ["Second"] = Create("class") }, Access = { ["Hidden"] = BaseEntryAccess.Withheld } };

        new BaseListClassification().Classify(Declaration("class Owner : Hidden, Second {}"), HandBuiltModel.Class("Owner"), entities);

        Assert.Equal(["resolve Second", "Second: ConcreteAmongAbstracts"], entities.Trace);
    }

    [Fact]
    public void AnOwnerIsClassifiedOnceEvenWhenItIsReachedAgainFromItsOwnList()
    {
        var classification = new BaseListClassification();
        var declaration = Declaration("class Owner : Base {}");
        var owner = HandBuiltModel.Class("Owner");
        var entities = new Entities { Types = { ["Base"] = Create("class") } };
        entities.Resolving = () => classification.Classify(declaration, owner, entities);

        classification.Classify(declaration, owner, entities);
        classification.Classify(declaration, owner, entities);
        Assert.Equal(["resolve Base", "Base: Base"], entities.Trace);

        classification.Classify(declaration, HandBuiltModel.Class("Owner"), entities);
        Assert.Equal(4, entities.Trace.Count);
    }

    private static TypeDeclarationNode Declaration(string text)
    {
        return ParsedSyntax.Parse(text, MistParser.WithPositions.ParseTypeDeclaration);
    }

    private static MistType Create(string kind)
    {
        return kind switch
        {
            "class" => HandBuiltModel.Class("Listed"),
            "struct" => HandBuiltModel.Struct("Listed"),
            "abstract" => new AbstractType("Listed", "Probe", new(null), null, null),
            "enum" => HandBuiltModel.Enum("Listed", HandBuiltModel.Struct("Int32")),
            "class<>" or "abstract<>" => new ConstructedType(Create(kind[..^2]), [HandBuiltModel.Class("Value")]),
            _ => ErrorType.Instance,
        };
    }

    private sealed class Entities : IBaseListEntities
    {
        public Dictionary<string, IMistType> Types { get; } = [];

        public Dictionary<string, BaseEntryAccess> Access { get; } = [];

        public List<string> Trace { get; } = [];

        public Action Resolving { get; set; } = () => { };

        public BaseEntryAccess AccessOf(BaseTypeRefNode entry)
        {
            return Access.GetValueOrDefault(QualifiedNameHelper.Build(entry.Name), BaseEntryAccess.Written);
        }

        public IMistType Resolve(BaseTypeRefNode entry)
        {
            var name = QualifiedNameHelper.Build(entry.Name);
            Trace.Add($"resolve {name}");
            Resolving();
            return Types[name];
        }

        public IMistType AsCopied(IMistType resolved)
        {
            Trace.Add("copy");
            return resolved;
        }

        public bool IsFailed(IMistType resolved)
        {
            return resolved is ErrorType;
        }

        public void Record(BaseTypeRefNode entry, IMistType resolved, BaseEntryOutcome outcome)
        {
            Trace.Add($"{QualifiedNameHelper.Build(entry.Name)}: {outcome}");
        }
    }
}