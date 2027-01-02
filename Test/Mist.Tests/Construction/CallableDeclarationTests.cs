using System.Reflection;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class CallableDeclarationTests
{
    [Fact]
    public void TheSelectedTargetHoldsTheRules()
    {
        var target = typeof(CallableDeclarationTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(DelegateResolver).Assembly;

        Assert.All([typeof(CallableDeclaration), typeof(ReceiverClauses), typeof(ICallableSteps), typeof(IReceiverClauseSteps)], type =>
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
        });
    }

    [Theory]
    [InlineData("class", false, true, "")]
    [InlineData("class", false, false, "BodyMissing")]
    [InlineData("intrinsic class", false, false, "BodyMissing")]
    [InlineData("extension", false, false, "BodyMissing")]
    [InlineData("abstract", false, false, "")]
    [InlineData("abstract", true, true, "first second IntrinsicOnAbstract")]
    [InlineData("class", true, false, "first second standard IntrinsicOffIntrinsicType")]
    [InlineData("class", true, true, "first second standard BodyOnIntrinsic IntrinsicOffIntrinsicType")]
    [InlineData("intrinsic class", true, false, "first second")]
    [InlineData("intrinsic class", true, true, "first second BodyOnIntrinsic")]
    [InlineData("standard class", true, true, "first second standard")]
    [InlineData("standard intrinsic class", true, true, "first second BodyOnIntrinsic")]
    [InlineData("standard extension", true, false, "first second standard")]
    [InlineData("standard extension", true, true, "first second BodyOnIntrinsic standard")]
    public void ABodyIsJudgedAfterAnIntrinsicProjectsItsParameters(string host, bool isIntrinsic, bool hasBody, string events)
    {
        var body = Body(hasBody);
        var steps = new Steps(host.StartsWith("standard", StringComparison.Ordinal));

        var block = CallableDeclaration.Bind(
            body, isIntrinsic, [Parameter("first"), Parameter("second")], Host(host), "Catch", steps, TypeReading.Instance);

        Assert.Equal(events, string.Join(" ", steps.Events));
        Assert.Same((body as CallableBlockBodyCallableBodyNode)?.Block, block);
    }

    [Theory]
    [InlineData("Catch", "Standard", "System", "Exception", true)]
    [InlineData("CatchDecimal", "Standard", "System", "Exception", true)]
    [InlineData("Associate", "Standard", "System", "Exception", true)]
    [InlineData("Associated", "Standard", "System", "Exception", true)]
    [InlineData("Caught", "Standard", "System", "Exception", false)]
    [InlineData("Catch", "Probe", "System", "Exception", false)]
    [InlineData("Catch", "Standard", "Probe", "Exception", false)]
    [InlineData("Catch", "Standard", "", "", false)]
    public void OnlyTheNamedExtensionsOfTheClrExceptionAreCatches(string name, string home, string space, string receiver, bool expected)
    {
        var block = new ExtensionBlock("self", home, new Scope(null), null)
        {
            ResolvedReceiverType = receiver.Length == 0 ? null : new ClassType(receiver, space, null, null, null),
        };

        Assert.Equal(expected, CallableDeclaration.DeclaresCatch(block, name, new Steps(isStandard: true), TypeReading.Instance));
        Assert.False(CallableDeclaration.DeclaresCatch(block, name, new Steps(isStandard: false), TypeReading.Instance));
    }

    [Theory]
    [InlineData(MistAssemblyKind.Standard, true)]
    [InlineData(MistAssemblyKind.Self, false)]
    [InlineData(null, false)]
    public void TheNearestAssemblyScopeTellsWhetherAHostIsStandard(MistAssemblyKind? kind, bool expected)
    {
        var model = HandBuiltModel.CreateModel();
        var owner = kind is { } known
            ? new AssemblyScope(new ProgramScope(model), new MistAssembly("Owner", known), model, new DiagnosticBag())
            : null;

        Assert.Equal(expected, HostScopes.Instance.IsInStandard(new ClassType("Box", "Probe", new Scope(owner), null, null)));
    }

    private static IGenericDeclaration Host(string kind)
    {
        if(kind.EndsWith("extension", StringComparison.Ordinal))
        {
            return new ExtensionBlock("self", "Standard", new Scope(null), null)
            {
                ResolvedReceiverType = new ClassType("Exception", "System", null, null, null),
            };
        }

        return kind == "abstract"
            ? new AbstractType("Shape", "Probe", new Scope(null), null, null)
            : new ClassType("Box", "Probe", new Scope(null), null, null)
            {
                Modifiers = new MemberModifiers { IsIntrinsic = kind.Contains("intrinsic", StringComparison.Ordinal) },
            };
    }

    private static Parameter Parameter(string name)
    {
        return new Parameter(name, HandBuiltModel.Class("Value"));
    }

    private static CallableBodyNode Body(bool hasBody)
    {
        return ParsedSyntax.Parse($"void Run(){(hasBody ? " { }" : ";")}", MistParser.WithPositions.ParseMethodDeclaration).Body;
    }

    private sealed class Steps(bool isStandard) : ICallableSteps
    {
        public List<string> Events { get; } = [];

        public bool IsInStandard(IGenericDeclaration host)
        {
            Events.Add("standard");
            return isStandard;
        }

        public void Project(IParameter parameter)
        {
            Events.Add(parameter.Name);
        }

        public void Refuse(BodyRefusal refusal)
        {
            Events.Add(refusal.ToString());
        }
    }
}