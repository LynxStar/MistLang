using System.Reflection;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Storm.Runtime;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class MemberRoutingTests
{
    private static readonly ClassType Text = HandBuiltModel.Class("String");

    private readonly ClassType plain = HandBuiltModel.Class("Plain");

    private readonly Steps steps = new();

    private readonly Facts facts = new();

    [Fact]
    public void OnlyTheSelectedAssemblyRoutesMembers()
    {
        var target = typeof(MemberRoutingTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(MemberResolution).Assembly;
        Assert.All(
            [
                typeof(MemberRouting), typeof(MemberRequest), typeof(VisibleMembers), typeof(StorageAnswer), typeof(IMemberFacts), typeof(IMemberSteps),
                typeof(IExtensionSteps), typeof(IStorageSteps), typeof(AmbiguousMembers), typeof(CandidateSymbol), typeof(ICandidateReading), typeof(CandidateForm),
            ],
            type =>
            {
                Assert.Equal(target, type.Assembly.GetName().Name);
                Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
            });
    }

    [Theory]
    [InlineData("field", true, true, "declared", "declared")]
    [InlineData("ambiguous", true, true, "declared report-ambiguous", "declared")]
    [InlineData("miss", true, true, "declared projected", "projected")]
    [InlineData("miss", false, true, "declared projected extensions True", "extension")]
    [InlineData("miss", false, false, "declared projected report-missing", "miss")]
    public void EachSourceIsAskedOnlyWhenTheOneBeforeItMissed(string declared, bool projects, bool hasCallSite, string route, string expected)
    {
        LookupResult answer = declared switch
        {
            "field" => Stored(),
            "ambiguous" => new AmbiguousResult([Stored(), Stored()], 0),
            _ => new NotFoundResult(),
        };
        steps.DeclaredAnswer = answer;
        steps.ProjectedAnswer = projects ? Stored() : null;
        steps.ExtensionAnswer = Stored();

        var found = Resolve(hasCallSite: hasCallSite, allowsProperties: true);

        Assert.Equal(route, steps.Route);
        Assert.Same(expected switch
        {
            "projected" => steps.ProjectedAnswer,
            "extension" => steps.ExtensionAnswer,
            _ => answer,
        }, found.Found);
        Assert.Equal(steps.Route.Contains("report", StringComparison.Ordinal), found.IsReported);
    }

    [Theory]
    [InlineData(2, 0, "declared reachable", "declared")]
    [InlineData(1, 0, "declared reachable regroup", "regrouped")]
    [InlineData(0, 0, "declared reachable extensions False", "declared")]
    [InlineData(0, 1, "declared reachable extensions False projected extensions True", "extension")]
    public void AGroupNobodyCanReachYieldsOnlyToAnExtensionMethod(int reachable, int extensions, string route, string expected)
    {
        var declared = Group(Method("Say"), Method("Say"));
        steps.DeclaredAnswer = declared;
        steps.ReachableMethods = [.. declared.Methods.Take(reachable)];
        steps.ExtensionAnswer = Group([.. Enumerable.Range(0, extensions).Select(_ => Method("Say"))]);

        var found = Resolve(allowsProperties: true).Found;

        Assert.Equal(route, steps.Route);
        Assert.Same(expected switch
        {
            "declared" => declared,
            "extension" => steps.ExtensionAnswer,
            _ => steps.Regrouped,
        }, found);
        if(expected == "regrouped")
        {
            Assert.Equal(steps.ReachableMethods, Assert.IsType<MethodGroupResult>(found).Methods);
        }
    }

    [Theory]
    [InlineData(true, true, "first")]
    [InlineData(false, true, "second")]
    [InlineData(false, false, null)]
    public void TheFirstHiddenMemberExplainsTheMiss(bool declaredHides, bool extensionHides, string? expected)
    {
        var view = Construction();
        var slot = new TypeParameter("T", 0, plain.Scope, plain);
        steps.Viewed = view;
        steps.DeclaredAnswer = Group(Method("Say"));
        steps.VisibleDeclaredAnswer = new VisibleMembers(null, declaredHides ? new HiddenMember("first", "called", slot) : null);
        steps.ExtensionAnswer = Group(Method("Say"));
        steps.VisibleExtensionAnswer = new VisibleMembers(null, extensionHides ? new HiddenMember("second", "called", slot) : null);

        var answer = Resolve(view);

        Assert.Equal(
            $"declared visible projected extensions False visible-extensions report-{(expected is null ? "missing" : "hidden")}", steps.Route);
        Assert.Equal(expected, steps.Hidden?.Name);
        _ = Assert.IsType<NotFoundResult>(answer.Found);
        Assert.Same(view, answer.Constructed);
        Assert.True(answer.IsReported);
    }

    [Fact]
    public void AViewFiltersMethodGroupsOnly()
    {
        var view = Construction();
        steps.Viewed = view;
        steps.DeclaredAnswer = new NotFoundResult();
        steps.ExtensionAnswer = Stored();

        Assert.Same(steps.ExtensionAnswer, Resolve(view).Found);
        Assert.Equal("declared projected extensions False", steps.Route);
    }

    [Theory]
    [InlineData("ToString", true, true, false, 1, true)]
    [InlineData("ToString", true, true, false, 0, false)]
    [InlineData("ToString", true, true, true, 1, false)]
    [InlineData("ToString", false, true, false, 1, false)]
    [InlineData("ToString", true, false, false, 1, false)]
    [InlineData("Describe", true, true, false, 1, false)]
    public void OnlyAnInstanceGroupWithoutAParameterlessToStringGainsTheUniversalOne(
        string name, bool admitsInstance, bool hasCallSite, bool hasOwn, int universal, bool gains)
    {
        var formatting = Method(name, Text);
        var declared = hasOwn ? Group(formatting, Method(name)) : Group(formatting);
        steps.DeclaredAnswer = declared;
        steps.ReachableMethods = declared.Methods;
        steps.Universal = [.. Enumerable.Range(0, universal).Select(_ => Method("ToString"))];

        var found = Assert.IsType<MethodGroupResult>(Resolve(name: name, admitsInstance: admitsInstance, admitsStatic: true, hasCallSite: hasCallSite).Found);

        Assert.Equal(declared.Methods.Concat(gains ? steps.Universal : []), found.Methods);
        Assert.Equal(gains, !ReferenceEquals(declared, found));
    }

    [Theory]
    [InlineData("Clone", true, false, true, true, false)]
    [InlineData("Clone", true, true, true, true, true)]
    [InlineData("Clone", false, true, true, true, true)]
    [InlineData("Clone", true, false, false, true, true)]
    [InlineData("Other", true, false, true, true, true)]
    [InlineData("Other", true, false, true, false, false)]
    public void AMissIsSilentForADerivedCloneOrACallerThatAsksAgain(
        string name, bool admitsInstance, bool admitsStatic, bool isInMist, bool reportsMissing, bool reported)
    {
        facts.InMist = isInMist;

        var answer = Resolve(name: name, admitsInstance: admitsInstance, admitsStatic: admitsStatic, hasCallSite: false, reportsMissing: reportsMissing);

        Assert.Equal(reported, answer.IsReported);
        Assert.Equal(reported, steps.Route.Contains("report-missing", StringComparison.Ordinal));
    }

    [Fact]
    public void AnAmbiguityIsReportedEvenWhereAMissIsNot()
    {
        steps.DeclaredAnswer = new AmbiguousResult([Stored(), Stored()], 0);

        Assert.True(Resolve(reportsMissing: false).IsReported);
    }

    [Theory]
    [InlineData("error")]
    [InlineData("unknown")]
    [InlineData("unprojected")]
    [InlineData("rejected")]
    public void ATypeThatAnswersNoMembersIsAskedAndStaysSilent(string kind)
    {
        IMistType type = kind switch
        {
            "error" => ErrorType.Instance,
            "unknown" => UnknownType.Instance,
            "unprojected" => NotProjectedType.Instance,
            _ => plain,
        };
        facts.Rejected = kind == "rejected";

        Assert.False(Resolve(type).IsReported);
        Assert.Equal("declared projected extensions False", steps.Route);
        Assert.False(MemberRouting.AnswersMembers(type, TypeReading.Instance, facts));
    }

    [Fact]
    public void ATypeOutsideTheModelIsNotLookedUp()
    {
        facts.OutsideModel = true;

        var answer = Resolve(Construction());

        _ = Assert.IsType<NotFoundResult>(answer.Found);
        Assert.Null(answer.Constructed);
        Assert.False(answer.IsReported);
        Assert.Empty(steps.Events);
    }

    [Theory]
    [InlineData("Box<Int32>.Inner<Int32>.Missing", "Missing")]
    [InlineData("Box<Int32>.Inner<Int32>.Missing<Int32>()", "Missing")]
    [InlineData("Box<Int32>.Missing", "Box<Int32>.Missing")]
    public void AMissOnANestedConstructionPointsAtTheMemberAlone(string text, string expected)
    {
        _ = Resolve(node: ParsedSyntax.Primary(text), hasCallSite: false);

        Assert.Equal(expected, text.Substring(steps.Span.Start, steps.Span.Length));
    }

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("alias", "plain")]
    [InlineData("alias of alias", "alias")]
    [InlineData("open alias", "open alias")]
    [InlineData("refinement", "plain")]
    [InlineData("alias of refinement", "plain")]
    [InlineData("refinement of refinement", "refinement")]
    [InlineData("value", "plain")]
    [InlineData("pack", "plain")]
    [InlineData("unknown value", "plain")]
    [InlineData("refinement argument", "plain")]
    [InlineData("capture", "plain")]
    [InlineData("held parameter", "held parameter")]
    public void OneAliasAndThenOneDomainAnswerForTheWrittenType(string written, string expected)
    {
        var alias = Alias(plain);
        var refinement = HandBuiltModel.Refined(plain);
        var types = new Dictionary<string, IMistType>
        {
            ["plain"] = plain,
            ["alias"] = alias,
            ["alias of alias"] = Alias(alias),
            ["open alias"] = Alias(null),
            ["refinement"] = refinement,
            ["alias of refinement"] = Alias(refinement),
            ["refinement of refinement"] = HandBuiltModel.Refined(refinement),
            ["value"] = new LiftedType(plain, 4L),
            ["pack"] = new LiftedType(plain, new TypePackValue([plain])),
            ["unknown value"] = new UnknownValueType(plain),
            ["refinement argument"] = new RefinementArgument(plain, refinement, null),
            ["capture"] = new CapturedValue(new SlotCapture("n", plain, plain, HandBuiltModel.Literal(plain), 0), plain, 0),
            ["held parameter"] = new ParameterValue(new Parameter("n", plain), plain, HandBuiltModel.Node()),
        };

        Assert.Same(types[expected], MemberRouting.Answering(types[written], TypeReading.Instance));
    }

    [Fact]
    public void AnExtensionLookupKeepsTheConstructionOfTheAnsweringTypeAndNeverReports()
    {
        var construction = Construction();

        var answer = MemberRouting.ExtensionMethods(Alias(construction), steps, TypeReading.Instance);

        Assert.Equal("extensions False", steps.Route);
        Assert.Same(steps.ExtensionAnswer, answer.Found);
        Assert.Same(construction, answer.Constructed);
        Assert.False(answer.IsReported);
    }

    [Theory]
    [InlineData("field", "declared closing record apply lift")]
    [InlineData("property", "declared closing record apply lift")]
    [InlineData("static field", "declared")]
    [InlineData("static property", "declared")]
    [InlineData("method", "declared")]
    [InlineData("type", "declared")]
    [InlineData("miss", "declared projected report-missing")]
    public void OnlyInstanceStorageIsClosedRecordedAndLifted(string kind, string route)
    {
        var construction = Construction();
        var modifiers = new MemberModifiers { IsStatic = kind.StartsWith("static", StringComparison.Ordinal) };
        LookupResult found = kind switch
        {
            "field" or "static field" => new FieldResult(new Field("Say", Text, OwnershipKind.Unrestricted, modifiers), plain, []),
            "property" or "static property" => new PropertyResult(new Property("Say", Text, modifiers), plain, []),
            "method" => Group(Method("Say")),
            "type" => new TypeResult(plain),
            _ => new NotFoundResult(),
        };
        steps.DeclaredAnswer = found;

        var answer = MemberRouting.ResolveStorage(Request(construction, hasCallSite: false), steps, TypeReading.Instance, facts);

        Assert.Equal(route, steps.Route);
        Assert.Same(found, answer.Found);
        Assert.Equal(kind == "miss", answer.IsReported);
        if(route.EndsWith("lift", StringComparison.Ordinal))
        {
            Assert.Same(steps.Lifted, answer.Type);
            Assert.Same(Text, steps.Applied);
            Assert.Same(construction, steps.ClosedBy);
        }
        else
        {
            Assert.Null(answer.Type);
        }
    }

    [Theory]
    [InlineData(true, "Item1")]
    [InlineData(false, "Label")]
    public void OnlyATupleNewtypeStoresAFieldUnderItsOwnName(bool isTupleNewtype, string expected)
    {
        IMistType owner = isTupleNewtype ? new TupleNewtype("Row", "Probe", null, null) : plain;
        var field = new FieldResult(new Field("Item1", Text, OwnershipKind.Unrestricted, default), owner, []);

        Assert.Equal(expected, MemberRouting.StorageName(field, "Label", MemberFacts.Instance));
        Assert.Equal("Label", MemberRouting.StorageName(new PropertyResult(new Property("Item1", Text, default), owner, []), "Label", MemberFacts.Instance));
    }

    private MemberAnswerView Resolve(
        IMistType? type = null, string name = "Say", SyntaxNode? node = null, bool admitsInstance = true, bool admitsStatic = false,
        bool hasCallSite = true, bool allowsProperties = false, bool reportsMissing = true)
    {
        var answer = MemberRouting.Resolve(
            Request(type ?? plain, name, node, admitsInstance, admitsStatic, hasCallSite, allowsProperties, reportsMissing),
            steps, TypeReading.Instance, facts);
        return new MemberAnswerView(answer.Found, answer.Constructed, answer.IsReported);
    }

    private static MemberRequest Request(
        IMistType type, string name = "Say", SyntaxNode? node = null, bool admitsInstance = true, bool admitsStatic = false,
        bool hasCallSite = true, bool allowsProperties = false, bool reportsMissing = true)
    {
        return new MemberRequest(
            type, name, node ?? HandBuiltModel.Node(), admitsInstance, admitsStatic, hasCallSite, allowsProperties, reportsMissing);
    }

    private ConstructedType Construction()
    {
        return new ConstructedType(plain, [Text]);
    }

    private static TypeAlias Alias(IMistType? aliased)
    {
        return new TypeAlias("Alias", "Probe", null, null, null!) { AliasedType = aliased };
    }

    private FieldResult Stored()
    {
        return new FieldResult(new Field("Say", Text, OwnershipKind.Unrestricted, default), plain, []);
    }

    private static Method Method(string name, params IMistType[] parameters)
    {
        return new Method(name, Text, [.. parameters.Select(type => new Parameter("p", type))], DeclarationFragments.Public);
    }

    private static MethodGroupResult Group(params Method[] methods)
    {
        return new MethodGroupResult(methods);
    }

    private sealed record MemberAnswerView(LookupResult Found, IConstructedType? Constructed, bool IsReported);

    private sealed class Closing : IClosingSubstitution;

    private sealed class Facts : IMemberFacts
    {
        public bool InMist { get; set; }

        public bool Rejected { get; set; }

        public bool OutsideModel { get; set; }

        public bool IsModelType(IMistType subject)
        {
            return !OutsideModel;
        }

        public bool IsError(IMistType subject)
        {
            return subject is ErrorType;
        }

        public bool IsNotProjected(IMistType subject)
        {
            return subject is NotProjectedType;
        }

        public bool IsRejectedNewtype(IMistType subject)
        {
            return Rejected;
        }

        public bool IsTupleNewtype(IMistType subject)
        {
            return false;
        }

        public bool IsInMist(IMistType subject)
        {
            return InMist;
        }

        public bool IsParameterlessToString(IMethod method)
        {
            return method.Name == "ToString" && method.Parameters.Count == 0;
        }
    }

    private sealed class Steps : IStorageSteps
    {
        private readonly Closing closing = new();

        public List<string> Events { get; } = [];

        public string Route => string.Join(' ', Events);

        public LookupResult DeclaredAnswer { get; set; } = new NotFoundResult();

        public LookupResult? ProjectedAnswer { get; set; }

        public LookupResult ExtensionAnswer { get; set; } = new NotFoundResult();

        public IConstructedType? Viewed { get; set; }

        public VisibleMembers VisibleDeclaredAnswer { get; set; }

        public VisibleMembers VisibleExtensionAnswer { get; set; }

        public IReadOnlyList<IMethod> ReachableMethods { get; set; } = [];

        public IReadOnlyList<IMethod> Universal { get; set; } = [];

        public LookupResult? Regrouped { get; private set; }

        public HiddenMember? Hidden { get; private set; }

        public SourceSpan Span { get; private set; }

        public IMistType Lifted { get; } = HandBuiltModel.Class("Lifted");

        public IMistType? Applied { get; private set; }

        public IConstructedType? ClosedBy { get; private set; }

        public LookupResult Declared(IMistType receiver)
        {
            Events.Add("declared");
            return DeclaredAnswer;
        }

        public IReadOnlyList<IMethod>? Methods(LookupResult found)
        {
            return (found as MethodGroupResult)?.Methods;
        }

        public bool IsClosedWithUnknown(IConstructedType receiver)
        {
            return ReferenceEquals(receiver, Viewed);
        }

        public VisibleMembers VisibleDeclared(LookupResult found, IConstructedType receiver)
        {
            Events.Add("visible");
            return VisibleDeclaredAnswer;
        }

        public VisibleMembers VisibleExtensions(LookupResult found)
        {
            Events.Add("visible-extensions");
            return VisibleExtensionAnswer;
        }

        public IReadOnlyList<IMethod> Reachable(LookupResult found)
        {
            Events.Add("reachable");
            return ReachableMethods;
        }

        public LookupResult Regroup(LookupResult found, IReadOnlyList<IMethod> methods)
        {
            Events.Add("regroup");
            return Regrouped = new MethodGroupResult([.. methods.Cast<Method>()]);
        }

        public LookupResult? Projected(IConstructedType? receiver, IMistType declaring)
        {
            Events.Add("projected");
            return ProjectedAnswer;
        }

        public LookupResult Extensions(bool allowsProperties)
        {
            Events.Add($"extensions {allowsProperties}");
            return ExtensionAnswer;
        }

        public IReadOnlyList<IMethod> UniversalToString()
        {
            return Universal;
        }

        public void ReportHidden(HiddenMember hidden, IMistType receiver)
        {
            Events.Add("report-hidden");
            Hidden = hidden;
        }

        public void ReportMissing(IMistType declaring, IMistType receiver, SourceSpan span)
        {
            Events.Add("report-missing");
            Span = span;
        }

        public void ReportAmbiguous(AmbiguousResult ambiguous, IMistType receiver)
        {
            Events.Add("report-ambiguous");
        }

        public IClosingSubstitution ClosingOf(LookupResult found, IConstructedType? receiver)
        {
            Events.Add("closing");
            ClosedBy = receiver;
            return closing;
        }

        public void Record(LookupResult found, IClosingSubstitution recorded)
        {
            Assert.Same(closing, recorded);
            Events.Add("record");
        }

        public IMistType Apply(IClosingSubstitution applied, IMistType stored)
        {
            Assert.Same(closing, applied);
            Events.Add("apply");
            Applied = stored;
            return stored;
        }

        public IMistType Lift(LookupResult found, IMistType closed)
        {
            Events.Add("lift");
            return Lifted;
        }
    }
}