using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationTierFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// The advice an ownership refusal gives is one the compiler then accepts for that program: no tier or 'owned' on a type
/// that cannot be declared owned, no 'Clone()' where there is none, and no ':=' where the slot has no default or cannot be
/// written.
/// </summary>
[Trait("Tier", "1")]
public sealed class RefusalRemedyTests
{
    private readonly DeclarationTierFragments f = new();

    [Theory]
    [InlineData("class", true)]
    [InlineData("interface", false)]
    [InlineData("array", false)]
    [InlineData("func", false)]
    [InlineData("type-parameter", false)]
    [InlineData(".NET class", false)]
    [InlineData("newtype", false)]
    [InlineData("relevant class", false)]
    [InlineData("class derived from a .NET class", false)]
    [InlineData("class derived from a relevant class", false)]
    [InlineData("class derived from a Mist class", true)]
    public void OnlyAMistClassOrStructCanBeDeclaredOwned(string shape, bool declarable)
    {
        var type = shape switch
        {
            ".NET class" => DotNet("List"),
            "newtype" => new Newtype("Meters", "Probe", new Scope(null), null, DeclarationFragments.At<Generated.NewtypeDeclarationNode>()) { SourceType = f.Counter },
            "relevant class" => Relevant("Lease"),
            "class derived from a .NET class" => Derived("Bag", DotNet("ArrayList")),
            "class derived from a relevant class" => Derived("Bag", Relevant("Lease")),
            "class derived from a Mist class" => Derived("Bag", Declared("Base", default)),
            _ => f.Of(shape),
        };

        Assert.Equal(declarable, DeclarationTiers.Declarable(type));
    }

    [Theory]
    [InlineData("class", "Owned", "Remove 'owned', or declare 'Counter' 'owned'.")]
    [InlineData("interface", "Frozen", "Remove 'frozen'.")]
    [InlineData("array", "Borrowed", "Remove 'borrowed'.")]
    [InlineData("class", "SlotBorrow", "Write a bare 'ref' instead of 'borrowed ref', or declare 'Counter' 'owned'.")]
    [InlineData("interface", "SlotBorrow", "Write a bare 'ref' instead of 'borrowed ref'.")]
    [InlineData("relevant class", "Frozen", "Remove 'frozen'.")]
    [InlineData("class derived from a .NET class", "Frozen", "Remove 'frozen'.")]
    public void ATierOnAnOrdinaryTypeAdvisesDeclaringItOwnedOnlyWhereThatCanBeDone(string shape, string tier, string remedy)
    {
        var type = shape switch
        {
            "relevant class" => Relevant("Lease"),
            "class derived from a .NET class" => Derived("Bag", DotNet("ArrayList")),
            _ => f.Of(shape),
        };

        Assert.Equal(remedy, DeclarationTierAnalyzer.OrdinaryRemedy(Site(SiteKind.Parameter, type, Enum.Parse<Tier>(tier))));
    }

    [Theory]
    [InlineData(true, false, "Remove 'owned', or declare 'Tally' 'owned' and change the type of field 'Log'.")]
    [InlineData(false, false, "Remove 'owned', or declare 'Tally' 'owned'.")]
    [InlineData(true, true, "Remove 'owned', or declare 'Tally' 'owned' and change the type of field 'Log' and constrain 'T' 'owned'.")]
    [InlineData(false, true, "Remove 'owned', or declare 'Tally' 'owned' and constrain 'T' 'owned'.")]
    public void DeclaringATypeOwnedIsAdvisedWithEveryFieldAnOwnedTypeCannotHold(bool holdsOrdinary, bool generic, string remedy)
    {
        var tally = Declared(generic ? "Tally<>" : "Tally", default);
        _ = Hold(tally, "Log", holdsOrdinary ? f.Counter : f.Int32);
        IMistType site = tally;
        if(generic)
        {
            _ = Hold(tally, "Item", DeclarationFragments.Parameter(tally, tally.Scope, "T"));
            site = f.Model.Interner.GetOrCreateConstructedType(tally, [f.Int32]);
        }

        Assert.Equal(remedy, DeclarationTierAnalyzer.OrdinaryRemedy(Site(SiteKind.Parameter, site, Tier.Owned), new CloneDerivation([tally, f.Counter])));
    }

    [Theory]
    [InlineData("a .NET class", "'ArrayList' cannot be declared owned, so do not derive from it.")]
    [InlineData("a relevant class", "'Lease' cannot be declared owned, so do not derive from it.")]
    [InlineData("a Mist class derived from a .NET class", "'Mid' derives from 'ArrayList', which cannot be declared owned, so do not derive from 'Mid'.")]
    [InlineData("a Mist class", "Declare 'Mid' 'owned', or do not derive from it.")]
    [InlineData("a Mist class derived from a Mist class", "Declare 'Mid' and its base classes 'owned', or do not derive from it.")]
    public void AnOrdinaryBaseOfAnOwnedTypeIsAdvisedOwnedOnlyWhereItsWholeChainCanBe(string ordinary, string remedy)
    {
        var type = ordinary switch
        {
            "a .NET class" => DotNet("ArrayList"),
            "a relevant class" => Relevant("Lease"),
            "a Mist class derived from a .NET class" => Derived("Mid", DotNet("ArrayList")),
            "a Mist class derived from a Mist class" => Derived("Mid", Declared("Low", default)),
            _ => Declared("Mid", default),
        };

        Assert.Equal(remedy, DeclarationTiers.OrdinaryBaseRemedy(type));
    }

    [Theory]
    [InlineData("a field of an unconstrained type parameter", "Declare 'Mid' 'owned' and constrain 'T' 'owned', or do not derive from it.")]
    [InlineData("a field of an ordinary type", "Declare 'Mid' 'owned' and change the type of field 'Tally', or do not derive from it.")]
    [InlineData("a field of an owned type", "Declare 'Mid' 'owned', or do not derive from it.")]
    [InlineData("a field of an ordinary type in another subclass", "Declare 'Mid' 'owned' and change the type of field 'Tally' of 'Side', or do not derive from it.")]
    public void DeclaringABaseOwnedIsAdvisedWithEveryFieldAnOwnedTypeCannotHold(string field, string remedy)
    {
        var mid = Declared("Mid<>", default);
        var item = DeclarationFragments.Parameter(mid, mid.Scope, "T");
        var side = Declared("Side", default);
        side.BaseType = mid;
        _ = field switch
        {
            "a field of an unconstrained type parameter" => Hold(mid, "Item", item),
            "a field of an ordinary type" => Hold(mid, "Tally", f.Counter),
            "a field of an ordinary type in another subclass" => Hold(side, "Tally", f.Counter),
            _ => Hold(mid, "Main", f.Engine),
        };
        var closed = f.Model.Interner.GetOrCreateConstructedType(mid, [f.Int32]);

        Assert.Equal(remedy, DeclarationTiers.OrdinaryBaseRemedy(closed, new CloneDerivation([mid, side, f.Engine, f.Counter])));
    }

    [Theory]
    [InlineData("a cast result", "write 'owned' among its modifiers, before 'implicit' or 'explicit'")]
    [InlineData("a method result", "write 'owned Engine'")]
    public void AnUntieredOwnedValueResultAdvisesWhereItsDeclarationWritesOwned(string result, string remedy)
    {
        Assert.Equal(remedy, DeclarationTierAnalyzer.ResultRemedy(Site(result == "a cast result" ? SiteKind.CastResult : SiteKind.Return, f.Engine, Tier.None)));
    }

    [Theory]
    [InlineData("an owned class", "write 'with owned', 'with borrowed', 'with frozen' or 'with readonly ref', or remove the clause")]
    [InlineData("an ordinary class", "on a type that is not owned remove the clause, or write 'with readonly ref' for a member that only reads 'this'")]
    [InlineData("an abstract type", "on a type that is not owned remove the clause, or write 'with readonly ref' for a member that only reads 'this'")]
    [InlineData("an extension of an owned class", "write 'with owned', 'with borrowed', 'with frozen' or 'with readonly ref', or remove the clause")]
    [InlineData("an extension of an ordinary class", "on a type that is not owned remove the clause, or write 'with readonly ref' for a member that only reads 'this'")]
    public void AWithRefClauseAdvisesOnlyTheTiersItsReceiverTypeTakes(string host, string remedy)
    {
        IMethodHost resolved = host switch
        {
            "an owned class" => f.Engine,
            "an ordinary class" => f.Counter,
            "an abstract type" => f.Reader,
            _ => new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = host == "an extension of an owned class" ? f.Engine : f.Counter },
        };

        Assert.Equal(remedy, DelegateResolver.RefThisTierRemedy(resolved));
    }

    [Theory]
    [InlineData("an owned class with a derived Clone", "Take its value with ':=', replace it with '=:', or copy it with 'Clone()'.")]
    [InlineData("a linear class", "Take its value with ':=', or replace it with '=:'.")]
    [InlineData("a type parameter constrained owned", "Replace it with '=:'.")]
    [InlineData("an optional owned class", "Take its value with ':=', or replace it with '=:'.")]
    [InlineData("an optional linear class", "Take its value with ':=', or replace it with '=:'.")]
    [InlineData("a union of an owned class and a string", "Replace it with '=:'.")]
    [InlineData("a task", "Declare it optional, take its value with ':=' and narrow what you took with 'is owned ValueTask<Engine>', or replace it with '=:'.")]
    [InlineData("a refinement with no default", "Make it optional, take its value with ':=' and narrow what you took with 'is owned Engine', replace it with '=:', or copy it with 'Clone()'.")]
    [InlineData("a union with no default", "Replace it with '=:'.")]
    public void AMoveOutOfAnOwningSlotAdvisesOnlyTheExchangesAndCopyThatExist(string slot, string remedy)
    {
        var engine = f.Engine;
        var type = slot switch
        {
            "a linear class" => f.Token,
            "a type parameter constrained owned" => f.Constrained,
            "an optional owned class" => f.Model.Interner.GetOrCreateUnionType([engine, f.Void]),
            "an optional linear class" => f.Model.Interner.GetOrCreateUnionType([f.Token, f.Void]),
            "a union of an owned class and a string" => f.Model.Interner.GetOrCreateUnionType([engine, f.Model.Type("String")]),
            "a task" => Task(engine),
            "a refinement with no default" => HandBuiltModel.Refined(engine),
            "a union with no default" => f.Model.Interner.GetOrCreateUnionType([engine, f.Token]),
            _ => engine,
        };

        Assert.Equal(remedy, SlotMoveAnalyzer.Remedy(type, new CloneDerivation([engine, f.Token, f.Counter])));
    }

    [Theory]
    [InlineData("an owned class with a derived Clone", true, "It cannot be exchanged where it is read-only, so copy it with 'Clone()'.")]
    [InlineData("a linear class", true, "It cannot be exchanged where it is read-only: remove 'readonly' from field 'Main' and replace it with '=:'.")]
    [InlineData("a linear class", false, "It cannot be exchanged where it is read-only, so it cannot leave its location here.")]
    [InlineData("an optional owned class", true, "It cannot be exchanged where it is read-only: remove 'readonly' from field 'Main' and replace it with '=:'.")]
    [InlineData("an optional owned class", false, "It cannot be exchanged where it is read-only, so it cannot leave its location here.")]
    [InlineData("a union of an owned and a linear class", true, "It cannot be exchanged where it is read-only: remove 'readonly' from field 'Main' and replace it with '=:'.")]
    [InlineData("a union of an owned and a linear class", false, "It cannot be exchanged where it is read-only, so it cannot leave its location here.")]
    public void AMoveOutOfAReadonlyLocationAdvisesNoExchange(string slot, bool field, string remedy)
    {
        var type = slot switch
        {
            "a linear class" => f.Token,
            "an optional owned class" => f.Model.Interner.GetOrCreateUnionType([f.Engine, f.Void]),
            "a union of an owned and a linear class" => f.Model.Interner.GetOrCreateUnionType([f.Engine, f.Token]),
            _ => f.Engine,
        };
        var main = Hold(f.Engine, "Main", type);
        var at = HandBuiltModel.Literal(type);
        var hit = field
            ? new ReadonlyHit(ProgramAnalysisDiagnostics.ReadonlyFieldAssigned, at, main.Name, null, main)
            : new ReadonlyHit(ProgramAnalysisDiagnostics.ReadonlyVariableReassigned, at, "this", "receiver");

        Assert.Equal(remedy, SlotMoveAnalyzer.Remedy(type, new CloneDerivation([f.Engine, f.Token, f.Counter]), hit));
    }

    [Theory]
    [InlineData("an owned class", "this.Main", "'Get' cannot return 'Engine' by reference: it would alias a location holding an owned value. Return it 'owned' instead, leaving its location filled. Take its value with ':=', replace it with '=:', or copy it with 'Clone()'.")]
    [InlineData("a linear class", "this.Main", "'Get' cannot return 'Token' by reference: it would alias a location holding an owned value. Return it 'owned' instead, leaving its location filled. Take its value with ':=', or replace it with '=:'.")]
    [InlineData("an optional linear class", "this.Main", "'Get' cannot return 'Token | void' by reference: it would alias a location holding an owned value. Return it 'owned' instead, leaving its location filled. Take its value with ':=', or replace it with '=:'.")]
    [InlineData("a union of an owned and a linear class", "this.Main", "'Get' cannot return 'Engine | Token' by reference: it would alias a location holding an owned value. Return it 'owned' instead, leaving its location filled. Replace it with '=:'.")]
    [InlineData("an owned class", "a readonly field", "'Get' cannot return 'Engine' by reference: it would alias a location holding an owned value. Return it 'owned' instead, leaving its location filled. It cannot be exchanged where it is read-only, so copy it with 'Clone()'.")]
    [InlineData("a linear class", "a readonly field", "'Get' cannot return 'Token' by reference: it would alias a location holding an owned value. Return it 'owned' instead, leaving its location filled. It cannot be exchanged where it is read-only: remove 'readonly' from field 'Main' and replace it with '=:'.")]
    [InlineData("an owned class", "a 'borrowed ref' parameter", "'Get' cannot return 'Engine' by reference: it would alias a location holding an owned value. Return it 'owned' instead, leaving its location filled. Take its value with ':=', replace it with '=:', or copy it with 'Clone()'.")]
    [InlineData("an owned class", "a field of a frozen 'this'", "'Get' cannot return 'Engine' by reference: it would alias a location holding an owned value. Return it 'owned' instead, leaving its location filled. Take its value with ':=', replace it with '=:', or copy it with 'Clone()'. To exchange it, remove 'with frozen'.")]
    public void ARefReturnOfAnOwnedValueAdvisesWhatItsReturnedLocationAllows(string slot, string returned, string message)
    {
        var type = slot switch
        {
            "a linear class" => f.Token,
            "an optional linear class" => f.Model.Interner.GetOrCreateUnionType([f.Token, f.Void]),
            "a union of an owned and a linear class" => f.Model.Interner.GetOrCreateUnionType([f.Engine, f.Token]),
            _ => f.Engine,
        };
        var holder = Declared("Garage", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
        var main = new Field("Main", type, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsReadonly = returned == "a readonly field" }) { DeclaringType = holder };
        holder.FieldsList.Add(main);
        var get = new Method("Get", type, [], default) { DeclaringType = holder, DeclaredThisTier = returned == "a field of a frozen 'this'" ? ThisTier.Frozen : null };
        Expression value = returned == "a 'borrowed ref' parameter"
            ? LendFragments.Ref(LendFragments.Parameter("slot", type, LendFragments.Tier("borrowed ref")))
            : new MemberAccessExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), holder), "Main", type, member: new FieldResult(main, holder, []));

        var remedy = DeclarationTierAnalyzer.RefReturnRemedy(type, get, [value], new CloneDerivation([f.Engine, f.Token, holder]));

        Assert.Equal(message, DiagnosticRenderer.Render(ProgramAnalysisDiagnostics.RefReturnOfOwnedValue, [new NameValue("Get"), DiagnosticSnapshot.Type(type), new TextValue(remedy)]));
    }

    [Theory]
    [InlineData("no base", "Declare 'Garage' 'owned', or change the field's type.")]
    [InlineData("a Mist base", "Declare 'Garage' and its base classes 'owned', or change the field's type.")]
    [InlineData("a .NET base", "Change the field's type: 'Garage' derives from 'Collection', which cannot be declared owned.")]
    [InlineData("a relevant base", "Change the field's type: 'Garage' derives from 'Lease', which cannot be declared owned.")]
    [InlineData("a relevant holder", "Change the field's type: 'Garage' cannot be declared owned.")]
    public void AnOwnedValueInAnOrdinaryTypeAdvisesDeclaringItsWholeChainOwnedOnlyWhereThatCanBeDone(string chain, string remedy)
    {
        var garage = chain == "a relevant holder" ? Relevant("Garage") : Declared("Garage", default);
        garage.BaseType = chain switch
        {
            "a Mist base" => Declared("Base", default),
            "a .NET base" => DotNet("Collection"),
            "a relevant base" => Relevant("Lease"),
            _ => null,
        };

        Assert.Equal(remedy, OwnedFieldTypeAnalyzer.Remedy(garage));
    }

    [Theory]
    [InlineData(true, "Declare 'Garage' 'owned' and constrain 'T' 'owned', or change the field's type.")]
    [InlineData(false, "Declare 'Garage' 'owned', or change the field's type.")]
    public void AnOrdinaryHolderIsAdvisedOwnedWithEveryOtherFieldAnOwnedTypeCannotHold(bool holdsParameter, string remedy)
    {
        var garage = Declared("Garage<>", default);
        var item = DeclarationFragments.Parameter(garage, garage.Scope, "T");
        _ = Hold(garage, "Main", f.Engine);
        _ = Hold(garage, "Spare", holdsParameter ? item : f.Int32);

        Assert.Equal(remedy, OwnedFieldTypeAnalyzer.Remedy(garage, new CloneDerivation([garage, f.Engine])));
    }

    [Theory]
    [InlineData("a member call", "Engine", "Declare a Mist member on 'Engine' that does this instead.")]
    [InlineData("a member call", "U", "Constrain 'U' to an abstract type that declares a Mist member doing this, and call that member instead.")]
    [InlineData("an interpolation", "Engine", "Format the fields you need, or have 'System.IFormattable' implemented on 'Engine' by a Mist 'ToString(string format, System.IFormatProvider provider)' that reads 'this'.")]
    [InlineData("a concatenation", "Engine", "Concatenate the fields you need, or interpolate the value instead, with 'System.IFormattable' implemented on 'Engine' by a Mist 'ToString(string format, System.IFormatProvider provider)' that reads 'this'.")]
    [InlineData("an interpolation", "U", "Constrain 'U' to an abstract type that declares a Mist member giving the text, and format what that member returns.")]
    [InlineData("a member call", "Engine?", "Declare a Mist member on 'Engine', then narrow it with 'is Engine x' and call the Mist member on x instead.")]
    [InlineData("an interpolation", "Engine?", "Narrow it with 'is Engine x' and format the fields of x you need, or have 'System.IFormattable' implemented on 'Engine' by a Mist 'ToString(string format, System.IFormatProvider provider)' that reads 'this'.")]
    public void AForeignMemberOnAnOwnedValueAdvisesAMistMemberWhereOneCanBeDeclared(string use, string receiver, string remedy)
    {
        var type = receiver switch
        {
            "U" => f.Constrained,
            "Engine?" => f.Model.Interner.GetOrCreateUnionType([f.Engine, f.Void]),
            _ => f.Engine,
        };

        Assert.Equal(remedy, ClrBoundaryAnalyzer.Remedy(type, formatting: use != "a member call", interpolated: use == "an interpolation"));
    }

    [Theory]
    [InlineData("owned", false, "Write 'owned' to take the value, or 'borrowed ref' to lend the caller's location.")]
    [InlineData("ordinary", false, "'Counter' is an ordinary type, so write a bare 'ref' to alias the caller's location, or no keyword to pass the object.")]
    [InlineData("ordinary", true, "'Counter' is an ordinary type, so write 'readonly ref' to lend a view of the caller's location, or a bare 'ref' to alias it.")]
    public void AMalformedParameterSpecifierAdvisesASpellingItsTypeAccepts(string type, bool isReadonly, string remedy)
    {
        var parameter = Parameter("x", type == "owned" ? f.Engine : f.Counter, isReadonly, true, isReadonly ? OwnershipKind.Borrowed : OwnershipKind.Owned);
        var refusal = isReadonly ? DeclarationModifierDiagnostics.ReadonlySlotBorrow : DeclarationModifierDiagnostics.RefWithOwned;

        Assert.Equal(remedy, DeclarationPlacementAnalyzer.Remedy(refusal, parameter, f.Clones));
    }

    [Theory]
    [InlineData("owned", "Write 'borrowed ref' for a callee that may leave a different value in the caller's location, or drop 'ref' to lend the object alone.")]
    [InlineData("ordinary", "'Counter' is an ordinary type, so write a bare 'ref' to alias the caller's location, or no keyword to pass the object.")]
    public void ASlotBorrowWrittenRefFirstAdvisesASpellingItsTypeAccepts(string type, string remedy)
    {
        var parameter = Parameter("x", type == "owned" ? f.Engine : f.Counter, false, true, OwnershipKind.Borrowed, refFirst: true);

        Assert.Equal(remedy, DeclarationPlacementAnalyzer.Remedy(DeclarationModifierDiagnostics.SlotBorrowWrittenRefFirst, parameter, f.Clones));
    }

    [Theory]
    [InlineData("a type parameter with no constraint", false)]
    [InlineData("an ordinary type that can change", true)]
    public void ACloneRefusalAdvisesDeclaringTheFieldOwnedOnlyWhereThatIsTheFix(string held, bool advised)
    {
        var box = Declared("Box<>", held == "an ordinary type that can change" ? default : new MemberModifiers { IsOwned = true });
        var item = DeclarationFragments.Parameter(box, box.Scope, "T");
        _ = Hold(box, "Value", held == "an ordinary type that can change" ? f.Counter : item);
        var clones = new CloneDerivation([box, f.Counter]);

        var refusal = clones.Judge(box).Refusal;

        Assert.NotNull(refusal);
        Assert.Equal(advised, CloneDerivation.Describe(box, refusal).Contains("declare the field's type owned", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("an owned binding", "a field", "'=:'")]
    [InlineData("an owned binding", "an optional field", "':=' or '=:'")]
    [InlineData("a borrowed binding", "a field", "'=:'")]
    [InlineData("a frozen binding", "a field", null)]
    [InlineData("an owned binding", "a readonly field", null)]
    [InlineData("an owned binding", "a property", null)]
    [InlineData("a field of this read through a readonly field", "a field", null)]
    public void AnOwnedMemberBoundByAPatternIsAdvisedOnlyTheExchangesItsSlotAllows(string scrutinee, string member, string? exchanges)
    {
        var holder = Declared("Holder", new MemberModifiers { IsOwned = true });
        var held = member == "an optional field" ? f.Model.Interner.GetOrCreateUnionType([f.Engine, f.Void]) : HandBuiltModel.Refined(f.Engine);
        var main = new Field("Main", held, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsReadonly = member == "a readonly field" }) { DeclaringType = holder };
        var inner = new Field("Inner", holder, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsReadonly = true }) { DeclaringType = holder };
        var local = new LocalVariable("h", holder)
        {
            Ownership = scrutinee switch { "a borrowed binding" => OwnershipKind.Borrowed, "a frozen binding" => OwnershipKind.Frozen, _ => OwnershipKind.Owned },
        };
        Expression tested = new LocalReferenceExpression(HandBuiltModel.Node(), local);
        if(scrutinee == "a field of this read through a readonly field")
        {
            tested = new MemberAccessExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), holder), inner.Name, holder, member: new FieldResult(inner, holder, []));
        }

        LookupResult bound = member == "a property"
            ? new PropertyResult(new Property("Main", f.Engine, DeclarationFragments.Public) { DeclaringType = holder }, holder, [])
            : new FieldResult(main, holder, []);

        var remedy = PatternOwnershipAnalyzer.MemberRemedy(tested, bound);
        Assert.Equal(exchanges is not null, remedy.Contains("out of its slot with " + exchanges, StringComparison.Ordinal));
        Assert.Equal(exchanges is not null && exchanges.Contains(":=", StringComparison.Ordinal), remedy.Contains("':='", StringComparison.Ordinal));
        Assert.StartsWith("Bind the whole value and reach the member through it", PatternOwnershipAnalyzer.MemberRemedy(tested, bound), StringComparison.Ordinal);
    }

    private static ClassType DotNet(string name)
    {
        return new ClassType(name, "System.Collections", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsClrProjected = true } };
    }

    private static ClassType Relevant(string name)
    {
        return Declared(name, new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant });
    }

    private static ClassType Derived(string name, MistType baseType)
    {
        var type = Declared(name, default);
        type.BaseType = baseType;
        return type;
    }

    private IMistType Task(IMistType produced)
    {
        var task = f.Model.Type("ValueTask<>");
        if(task.TypeParametersList.Count == 0)
        {
            _ = DeclarationFragments.Parameter(task, task.Scope, "T");
        }

        return f.Model.Interner.GetOrCreateConstructedType(task, [produced]);
    }
}