using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Scaffolding;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class FileUsingValidationTests
{
    [Fact]
    public void AFilesUsingOfAnUndefinedNamespaceIsRefusedAtTheDirective()
    {
        var binding = new BindingFragments();
        _ = binding.Built.Model.GetOrAddNamespace("Standard");
        _ = binding.Built.Model.GetOrAddNamespace("Library.Extensions");
        var known = ParsedSyntax.Parse("using Standard;", MistParser.WithPositions.ParseUsingDeclaration);
        var missing = ParsedSyntax.Parse("\nusing No.Such.Namespace;", MistParser.WithPositions.ParseUsingDeclaration);
        binding.Builder.PendingUsings.Add(new PendingUsing(known, "Standard"));
        binding.Builder.PendingUsings.Add(new PendingUsing(missing, "No.Such.Namespace"));

        UsingValidation.Run(binding.Builder);

        var diagnostic = Assert.Single(binding.Diagnostics.ToImmutableArray());
        Assert.Equal(("MIST0293", DiagnosticSeverity.Error), (diagnostic.Number.Value, diagnostic.Severity));
        Assert.Equal("The namespace 'No.Such.Namespace' could not be found.", diagnostic.Message);
        Assert.Equal(2, diagnostic.Position().Start.Line);
    }
}