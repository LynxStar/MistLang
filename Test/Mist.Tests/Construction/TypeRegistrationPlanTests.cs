using System.Reflection;
using Mist.Generated;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class TypeRegistrationPlanTests
{
    [Theory]
    [InlineData("Box<,>", OwnershipKind.ReadonlyRef, false, "Box\u02B9ReadonlyRef<,>")]
    [InlineData("Box<>", OwnershipKind.Owned, true, "Box\u02B9Owned\u02B9Owned<>")]
    public void AVariantsMarkersPrecedeItsArity(string source, OwnershipKind mode, bool undisciplined, string expected)
    {
        Assert.Equal(expected, new ProjectionVariant(mode, undisciplined).NameOf(source));
    }

    [Theory]
    [InlineData("class Box { }", "Box")]
    [InlineData("class Box<T> { }", "Box<>")]
    [InlineData("class Box<T, N: int, params P> { }", "Box<,,>")]
    public void ADeclaredNameCarriesItsArity(string text, string expected)
    {
        var body = Assert.IsType<BodyTypeTypeDeclarationNode>(ParsedSyntax.Parse(text, MistParser.WithPositions.ParseTypeDeclaration)).TypeBody;

        Assert.Equal(expected, TypeRegistration.GenericName(body.Name.Lexeme, body.TypeParams));
    }

    [Theory]
    [InlineData(true, "Stamp,DeclarationOf,Register,RefuseDuplicate,EnsureNamespace,Collect,Publish")]
    [InlineData(false, "Stamp,DeclarationOf,Register,RefuseExternalDuplicate,EnsureNamespace,Collect,Publish")]
    public void ARepeatedTypeIsRefusedAtItsSyntaxOrItsAssemblyAndStillRecorded(bool written, string effects)
    {
        var unit = ParsedSyntax.Parse("enum Repeated { }", MistParser.WithPositions.ParseCompilationUnit);
        var site = DispatchProxy.Create<IRegistrationSite, SiteLog>();
        var log = (SiteLog)(object)site;
        log.Answers["Enum"] = HandBuiltModel.Class("Repeated");
        log.Answers["DeclarationOf"] = written ? unit : null;
        log.Answers["Register"] = false;

        TypeRegistration.Run(unit, new Level(""), new Level("Probe"), site);

        Assert.Equal($"Enum,{effects}", string.Join(",", log.Calls));
    }

    private sealed class Level(string name) : INamespaceLevel
    {
        public string NamespaceName { get; } = name;
    }

    internal class SiteLog : DispatchProxy
    {
        public List<string> Calls { get; } = [];

        public Dictionary<string, object?> Answers { get; } = [];

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            Calls.Add(targetMethod!.Name);
            return Answers.GetValueOrDefault(targetMethod.Name);
        }
    }
}