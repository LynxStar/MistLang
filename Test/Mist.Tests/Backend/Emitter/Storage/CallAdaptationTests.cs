using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Backend.Emitter.Storage;

[Trait("Tier", "1")]
public sealed class CallAdaptationTests
{
    private static readonly CsNamed Text = new("System", "String");
    private static readonly CsNamed Boolean = new("System", "Boolean");
    private static readonly CsNamed Object = new("System", "Object");
    private static readonly CsNamed Regex = new("System.Text.RegularExpressions", "Regex");

    private static ClassType Declaration(string name, MistAssemblyKind kind = MistAssemblyKind.Standard)
    {
        return new ClassType(name, "Standard", null, null, null) { Assembly = new MistAssembly("Standard", kind) };
    }

    private static Method FullMatch(ClassType owner)
    {
        return new Method("IsFullMatch", Declaration("Boolean"), [new Parameter("input", Declaration("String"))],
            new MemberModifiers { IsIntrinsic = true })
        { DeclaringType = owner };
    }

    [Theory]
    [InlineData(MistAssemblyKind.Self)]
    [InlineData(MistAssemblyKind.Reference)]
    [InlineData(MistAssemblyKind.Ambient)]
    public void AMatchingTypeAndSignatureOutsideStandardDoesNotAnchor(MistAssemblyKind kind)
    {
        var owner = Declaration("Regex", kind);
        var method = FullMatch(owner);
        var target = new CsSignature(Regex, method.Name, Boolean, false, [Text]) { External = true };

        Assert.Equal(CallAdaptation.Direct, CallAdaptations.Choose(MethodKey.Plain(method), target));
    }

    [Fact]
    public void FullMatchUsesTheSelectedDeclarationEvenIfTheEmittedNameDiffers()
    {
        var owner = Declaration("Regex");
        var method = FullMatch(owner);
        var target = new CsSignature(Regex, "Match", Boolean, false, [Text]) { External = true };

        Assert.Equal(CallAdaptation.FullMatch, CallAdaptations.Choose(MethodKey.Plain(method), target));
    }

    [Fact]
    public void ARegexOverloadTakingAnotherInputIsOrdinary()
    {
        var owner = Declaration("Regex");
        var method = new Method("IsMatch", Declaration("Boolean"), [new Parameter("input", UnknownType.Instance)],
            new MemberModifiers { IsIntrinsic = true })
        { DeclaringType = owner };
        var target = new CsSignature(Regex, method.Name, Boolean, false, [Object]) { External = true };

        Assert.Equal(CallAdaptation.Direct, CallAdaptations.Choose(MethodKey.Plain(method), target));
    }

    [Theory]
    [InlineData("Pattern", true)]
    [InlineData("Options", false)]
    public void OnlyThePatternGetterReadsTheRegexText(string name, bool readsPattern)
    {
        var owner = Declaration("Regex");
        var text = Declaration("String");
        var property = new Property(name, text, new MemberModifiers { IsIntrinsic = true }) { DeclaringType = owner };
        var getter = new MemberBody(property, property.Name, text, property.Modifiers) { DeclaringType = owner };
        var target = new CsSignature(Regex, getter.Name, Text, false, []) { External = true };

        Assert.Equal(readsPattern ? CallAdaptation.RegexPattern : CallAdaptation.Direct, CallAdaptations.Choose(MethodKey.Plain(getter), target));
    }

    [Fact]
    public void AUserExtensionOnUnknownKeepsItsOwnBody()
    {
        var block = new ExtensionBlock("self", "", new Scope(null), null)
        {
            Assembly = new MistAssembly("App", MistAssemblyKind.Self),
            ResolvedReceiverType = UnknownType.Instance,
        };
        var method = new Method("ToString", Declaration("String"), [], default) { DeclaringBlock = block };
        var key = new MethodKey(method, Declaration("Extensions", MistAssemblyKind.Self), []);
        var target = new CsSignature(new CsNamed("", "Extensions"), method.Name, Text, true, [Object]);

        Assert.Equal(CallAdaptation.Direct, CallAdaptations.Choose(key, target));
    }

    [Fact]
    public void NullableExternalTextStillUsesInvariantFormatting()
    {
        var owner = new ClassType("Value", "Example", null, null, null) { Assembly = MistAssembly.Ambient };
        var method = new Method("ToString", Declaration("String"), [], default) { DeclaringType = owner };
        var target = new CsSignature(new CsNamed("Example", "Value"), method.Name, new CsNullable(Text), false, []) { External = true };

        Assert.Equal(CallAdaptation.FormatReceiver, CallAdaptations.Choose(MethodKey.Plain(method), target));
    }

    [Theory]
    [InlineData("Task", "String", true)]
    [InlineData("Task", "Object", false)]
    [InlineData("Another", "String", false)]
    public void CollectRequiresATaskOfTheInputResults(string container, string element, bool collects)
    {
        var owner = Declaration("Task<>");
        var method = new Method("Collect", owner, [new Parameter("tasks", owner)], new MemberModifiers { IsStatic = true, IsIntrinsic = true })
        { DeclaringType = owner, TaskCombiner = TaskCombiner.All };
        var storage = new CsConstructed(new CsNamed("System.Threading.Tasks", "Task"), [Text]);
        var output = new CsConstructed(new CsNamed("System.Threading.Tasks", container), [new CsArray(new CsNamed("System", element))]);
        var target = new CsSignature(storage, method.Name, output, true, [new CsArray(storage)]) { External = true };

        Assert.Equal(collects ? CallAdaptation.CollectResults : CallAdaptation.Direct, CallAdaptations.Choose(MethodKey.Plain(method), target));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UnwrapOnlyWhenTheSignaturePromisesTheWinnersResult(bool returnsWinner)
    {
        var owner = Declaration("Task<>");
        var task = new ConstructedType(owner, [Declaration("String")]);
        var input = new ConstructedType(Declaration("Array<,>"), [task, new UnknownValueType(Declaration("Int32"))]);
        var result = returnsWinner ? new ConstructedType(owner, [task]) : task;
        var method = new Method("WhenAny", result, [new Parameter("tasks", input)],
            new MemberModifiers { IsStatic = true, IsIntrinsic = true })
        { DeclaringType = owner, TaskCombiner = TaskCombiner.Any };
        var definition = new CsNamed("System.Threading.Tasks", "Task");
        var storage = new CsConstructed(definition, [Text]);
        var output = returnsWinner ? new CsConstructed(definition, [storage]) : storage;
        var target = new CsSignature(storage, method.Name, output, true, [new CsArray(storage)]) { External = true };

        var expected = returnsWinner ? CallAdaptation.Direct : CallAdaptation.UnwrapWinner;
        Assert.Equal(expected, CallAdaptations.Choose(new MethodKey(method, task, []), target));
    }
}