using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// MIST0025 refuses each member whose signature mentions a pack no specialization binds, once per member and
/// at the declaring type. The pack belongs to an enclosing declaration, as a variadic type nested in a plain
/// one leaves it, so MIST0023 has nothing of its own to report and every diagnostic here is the member walk's.
/// </summary>
[Trait("Tier", "1")]
public sealed class UnspecializedPackRefusalTests
{
    private readonly HandBuiltModel built = new();
    private readonly TypeParameter pack = new("Ts", 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed };

    [Fact]
    public void EachMemberMentioningAnUnboundPack_IsRefusedOnceNamingTheMemberAndThePack()
    {
        var holder = Holder();
        var spread = new SpreadType(pack);
        holder.FieldsList.Add(new Field("Item", spread, OwnershipKind.Unrestricted, DeclarationFragments.Public));
        holder.PropertiesList.Add(new Property("Shape", new TupleType([spread]), DeclarationFragments.Public));
        _ = DeclarationFragments.Method(holder, "Get", new TupleType([spread, spread]), built.Type("Int32"));
        _ = DeclarationFragments.Method(holder, "Apply", built.Type("Int32"), new FunctionType([spread], built.Type("Int32")));
        _ = DeclarationFragments.Method(holder, "Count", built.Type("Int32"), built.Type("Int32"));
        holder.IndexersList.Add(new Indexer(spread, [new Parameter("index", built.Type("Int32")), new Parameter("rest", pack)], DeclarationFragments.Public));
        holder.ConstructorsList.Add(new Constructor("Holder", built.Type("Void"), [new Parameter("values", pack)], DeclarationFragments.Public));

        var diagnostics = Guard(holder);

        Assert.All(diagnostics, refusal =>
        {
            Assert.Equal(("MIST0025", DiagnosticSeverity.Error), (refusal.Number.Value, refusal.Severity));
            var at = Assert.IsType<SourceRange>(refusal.Location);
            Assert.Equal(("holder.mist", 12, 6), (at.Path, at.Offset, at.Length));
        });
        string[] expected =
            [Refusal("Holder.Apply(p0)"), Refusal("Holder.Get"), Refusal("Holder.Holder(values)"), Refusal("Holder.Item"), Refusal("Holder.Shape"),
            Refusal("Holder.this[]"), Refusal("Holder.this[rest]")];
        Assert.Equal(expected, diagnostics.Select(refusal => refusal.Message).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AMethodsOwnPack_IsNotRefused()
    {
        var holder = Holder();
        var own = new TypeParameter("Us", 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed };
        var method = DeclarationFragments.Method(holder, "Pass", new TupleType([new SpreadType(own)]), own);
        method.TypeParametersList.Add(own);

        Assert.Empty(Guard(holder));
    }

    [Fact]
    public void APackTheSpecializationInScopeBinds_IsNotRefused()
    {
        var holder = Holder();
        _ = DeclarationFragments.Method(holder, "Get", new TupleType([new SpreadType(pack)]));

        using(Monomorph.For([pack], [2])!.Enter())
        {
            Assert.Empty(Guard(holder));
        }
    }

    [Fact]
    public void ASpecializationOfAnotherPack_DoesNotBindThisOne()
    {
        var holder = Holder();
        _ = DeclarationFragments.Method(holder, "Get", new TupleType([new SpreadType(pack)]));
        var other = new TypeParameter("Vs", 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed };

        using(Monomorph.For([other], [2])!.Enter())
        {
            Assert.Equal(Refusal("Holder.Get"), Assert.Single(Guard(holder)).Message);
        }
    }

    private static ClassType Holder()
    {
        return new ClassType("Holder", "Probe", new Scope(null), null, new BodyTypeTypeDeclarationNode
        {
            Span = new Storm.Runtime.SourceSpan(12, 6),
            Origin = new ParsedOrigin(new SourceText("holder.mist", new string(' ', 18))),
        });
    }

    private static string Refusal(string member)
    {
        return $"'{member}' mentions the pack 'Ts' where no arity is fixed, so no C# signature can be written for it.";
    }

    private static IReadOnlyList<Diagnostic> Guard(MemberType type)
    {
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);
        UnspellableTypeGuard.Report(type, diagnostics);
        return diagnostics.ToImmutableArray();
    }
}