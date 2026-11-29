using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationTierFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// The declaration an ownership refusal advises is one the compiler then accepts: the discipline its hierarchy needs, the
/// constraint its closing needs, the reason that holds for the field, and the remedy that exists for the callee or type.
/// </summary>
[Trait("Tier", "1")]
public sealed class OwnedDeclarationAdviceTests
{
    private readonly DeclarationTierFragments f = new();

    private readonly ClassType pass = Declared("Pass", new MemberModifiers { Discipline = SubstructuralDiscipline.Affine });

    [Theory]
    [InlineData("an owned field", "declare 'Hold' 'owned'")]
    [InlineData("a linear field", "declare 'Hold' 'linear'")]
    [InlineData("an affine field", "declare 'Hold' 'affine'")]
    [InlineData("a linear and an affine field", "declare 'Hold' 'linear'")]
    [InlineData("an optional linear field", "declare 'Hold' 'linear'")]
    [InlineData("a union with a linear member", "declare 'Hold' 'linear'")]
    [InlineData("a field of a type parameter constrained linear", "declare 'Hold' 'linear'")]
    [InlineData("a readonly linear field", "declare 'Hold' 'linear'")]
    [InlineData("a linear field of a base", "declare 'Hold' and its base classes 'linear'")]
    [InlineData("an affine field of a base", "declare 'Hold' 'owned' and 'Base' 'affine'")]
    [InlineData("a linear field of a subclass", "declare 'Hold' and 'Sub' 'linear'")]
    [InlineData("a linear field of a base with a subclass", "declare 'Hold', its base classes and 'Sub' 'linear'")]
    [InlineData("a linear subclass", "declare 'Hold' 'linear'")]
    [InlineData("an affine field of a subclass", "declare 'Hold' 'owned' and 'Sub' 'affine'")]
    [InlineData("an affine subclass with an affine field", "declare 'Hold' 'owned'")]
    public void DeclaringAClassOwnedIsAdvisedWithTheDisciplineItsHierarchyHolds(string held, string advice)
    {
        var hold = Declared("Hold", default);
        var baseClass = Declared("Base", default);
        var sub = Declared("Sub", held switch
        {
            "a linear subclass" => new MemberModifiers { Discipline = SubstructuralDiscipline.Linear },
            "an affine subclass with an affine field" => new MemberModifiers { Discipline = SubstructuralDiscipline.Affine },
            _ => default,
        });
        sub.BaseType = held.Contains("subclass", StringComparison.Ordinal) ? hold : null;
        _ = Hold(hold, "Main", f.Engine);
        switch(held)
        {
            case "a linear field":
                _ = Hold(hold, "T", f.Token);
                break;
            case "an affine field":
                _ = Hold(hold, "P", pass);
                break;
            case "a linear and an affine field":
                _ = Hold(hold, "P", pass);
                _ = Hold(hold, "T", f.Token);
                break;
            case "an optional linear field":
                _ = Hold(hold, "T", f.Model.Interner.GetOrCreateUnionType([f.Token, f.Void]));
                break;
            case "a union with a linear member":
                _ = Hold(hold, "T", f.Model.Interner.GetOrCreateUnionType([f.Engine, f.Token]));
                break;
            case "a field of a type parameter constrained linear":
                _ = Hold(hold, "T", f.LinearConstrained);
                break;
            case "a readonly linear field":
                hold.FieldsList.Add(new Field("T", f.Token, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsReadonly = true }) { DeclaringType = hold });
                break;
            case "a linear field of a base" or "a linear field of a base with a subclass":
                hold.BaseType = baseClass;
                _ = Hold(baseClass, "T", f.Token);
                break;
            case "an affine field of a base":
                hold.BaseType = baseClass;
                _ = Hold(baseClass, "P", pass);
                break;
            case "a linear field of a subclass":
                _ = Hold(sub, "T", f.Token);
                break;
            case "an affine field of a subclass" or "an affine subclass with an affine field":
                _ = Hold(sub, "P", pass);
                break;
        }

        Assert.Equal(advice, DeclarationTiers.Declaration(hold, new CloneDerivation([hold, baseClass, sub, f.Engine, f.Token, pass])));
    }

    [Theory]
    [InlineData("a linear argument", "declare 'Hold' 'linear' and constrain 'T' 'linear'")]
    [InlineData("an affine argument", "declare 'Hold' 'affine' and constrain 'T' 'affine'")]
    [InlineData("an owned argument", "declare 'Hold' 'owned' and constrain 'T' 'owned'")]
    [InlineData("an unchangeable argument", "declare 'Hold' 'owned' and constrain 'T' 'owned'")]
    [InlineData("no argument", "declare 'Hold' 'owned' and constrain 'T' 'owned'")]
    public void AGenericTypeIsAdvisedTheDisciplineAndConstraintItsArgumentNeeds(string closing, string advice)
    {
        var hold = Declared("Hold<>", default);
        var item = DeclarationFragments.Parameter(hold, hold.Scope, "T");
        _ = Hold(hold, "Item", item);
        IMistType named = closing switch
        {
            "a linear argument" => f.Model.Interner.GetOrCreateConstructedType(hold, [f.Token]),
            "an affine argument" => f.Model.Interner.GetOrCreateConstructedType(hold, [pass]),
            "an owned argument" => f.Model.Interner.GetOrCreateConstructedType(hold, [f.Engine]),
            "an unchangeable argument" => f.Model.Interner.GetOrCreateConstructedType(hold, [f.Int32]),
            _ => hold,
        };

        Assert.Equal(advice, DeclarationTiers.Declaration(named, new CloneDerivation([hold, f.Engine, f.Token, pass])));
    }

    [Theory]
    [InlineData("a class")]
    [InlineData("a struct")]
    public void AnOrdinaryHolderOfALinearFieldIsAdvisedLinear(string kind)
    {
        ConcreteType hold = kind == "a struct"
            ? new StructType("Hold", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()) { Modifiers = DeclarationFragments.Public }
            : Declared("Hold", default);
        _ = Hold(hold, "T", f.Token);

        Assert.Equal("Declare 'Hold' 'linear', or change the field's type.", OwnedFieldTypeAnalyzer.Remedy(hold, new CloneDerivation([hold, f.Token])));
    }

    [Theory]
    [InlineData("a class with no base", "Remove 'borrowed', or declare 'Counter' 'owned'.")]
    [InlineData("a class with a Mist base", "Remove 'borrowed', or declare 'Counter' and its base classes 'owned'.")]
    [InlineData("a class holding a linear field", "Remove 'borrowed', or declare 'Counter' 'linear'.")]
    public void ATierOnAnOrdinaryClassAdvisesTheDeclarationItsHierarchyNeeds(string kind, string remedy)
    {
        var counter = Declared("Counter", default);
        _ = Hold(counter, "N", f.Int32);
        if(kind == "a class with a Mist base")
        {
            counter.BaseType = Declared("Base", default);
        }
        else if(kind == "a class holding a linear field")
        {
            _ = Hold(counter, "T", f.Token);
        }

        Assert.Equal(remedy, DeclarationTierAnalyzer.OrdinaryRemedy(Site(SiteKind.Parameter, counter, Tier.Borrowed), new CloneDerivation([counter, f.Token])));
    }

    [Theory]
    [InlineData("owned", "Declare 'Base' 'owned', or do not derive from it.")]
    [InlineData("affine", "Declare 'Base' 'owned', or do not derive from it.")]
    [InlineData("linear", "Declare 'Base' 'linear', or do not derive from it.")]
    public void AnOrdinaryBaseIsAdvisedTheDisciplineOfTheClassThatDerivesFromIt(string derived, string remedy)
    {
        var baseClass = Declared("Base", default);
        var d = Declared("D", derived switch
        {
            "linear" => new MemberModifiers { Discipline = SubstructuralDiscipline.Linear },
            "affine" => new MemberModifiers { Discipline = SubstructuralDiscipline.Affine },
            _ => new MemberModifiers { IsOwned = true },
        });
        d.BaseType = baseClass;

        Assert.Equal(remedy, DeclarationTiers.OrdinaryBaseRemedy(baseClass, new CloneDerivation([baseClass, d])));
    }

    [Theory]
    [InlineData("engine", "an owned class", "a field of an owned type is owned")]
    [InlineData("int", "an owned class", "a field of an owned type is owned")]
    [InlineData("int", "an ordinary class", "'Counter' is an ordinary type, so its fields take no tier")]
    [InlineData("int", "an ordinary struct", "'Bx' is an ordinary type, so its fields take no tier")]
    [InlineData("int", "a static field of an owned class", "a static field is never owned, and takes no tier")]
    [InlineData("class", "an owned class", "'Counter' is an ordinary type, which takes no tier")]
    [InlineData("interface", "an ordinary class", "'IReader' is an ordinary type, which takes no tier")]
    public void ALeaseTierOnAFieldGivesTheReasonItsHolderAndTypeHold(string shape, string holder, string reason)
    {
        IMistType held = holder switch
        {
            "an ordinary class" => f.Counter,
            "an ordinary struct" => new StructType("Bx", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()) { Modifiers = DeclarationFragments.Public },
            _ => f.Engine,
        };
        var kind = holder.StartsWith("a static", StringComparison.Ordinal) ? SiteKind.StaticField : SiteKind.Field;

        Assert.Equal(reason, DeclarationTierAnalyzer.LeaseFieldReason(Site(kind, f.Of(shape), Tier.Frozen), held, f.Clones));
    }

    [Theory]
    [InlineData(true, "owned binding", false, null, "A .NET member's 'ref' parameter cannot take an owned value, so write a Mist member that does the same through a 'borrowed ref' parameter, and call it instead.")]
    [InlineData(true, "owned field", false, null, "A .NET member's 'ref' parameter cannot take an owned value, so write a Mist member that does the same through a 'borrowed ref' parameter, and call it instead.")]
    [InlineData(true, "lease", false, null, "A .NET member's 'ref' parameter cannot take an owned value, and a lease has no location to lend, so write a Mist member that takes the value at the lease's own tier, and call it instead.")]
    [InlineData(true, "lease", true, null, "A .NET member's 'ref' parameter cannot take an owned value, and a lease has no location to lend, so write a Mist member that takes the value at the lease's own tier, and call it instead.")]
    [InlineData(false, "owned binding", false, null, "Lend it as 'borrowed' to change it in place or as 'borrowed ref' to let the callee replace it, or pass it to an 'owned' parameter and take the replacement from an 'owned' return.")]
    [InlineData(false, "owned binding", false, "'T' 'owned'", "Constrain 'T' 'owned' and lend it as 'borrowed' to change it in place or as 'borrowed ref' to let the callee replace it, or pass it to an 'owned' parameter and take the replacement from an 'owned' return.")]
    [InlineData(false, "owned value", false, "'T' 'linear'", "Constrain 'T' 'linear' and lend it as 'borrowed' to change it in place or as 'borrowed ref' to let the callee replace it, or pass it to an 'owned' parameter and take the replacement from an 'owned' return.")]
    [InlineData(false, "owned field", false, "'T' 'owned'", "Constrain 'T' 'owned' and lend it as 'borrowed' to change it in place or as 'borrowed ref' to let the callee replace it.")]
    [InlineData(false, "slot borrow", false, "'T' 'affine'", "Constrain 'T' 'affine' and lend it as 'borrowed' to change it in place or as 'borrowed ref' to let the callee replace it.")]
    [InlineData(false, "lease", false, "'T' 'owned'", "A lease has no location to lend, so constrain 'T' 'owned' and lend it as 'borrowed' to change it in place or as 'frozen' to read it.")]
    [InlineData(false, "lease", true, "'T' 'owned'", "A frozen lease has no location to lend, so constrain 'T' 'owned' and lend it as 'frozen'.")]
    [InlineData(false, "lease", false, null, "A lease has no location to lend, so lend it as 'borrowed' to change it in place or as 'frozen' to read it.")]
    public void AnOwnedValuePassedByBareRefIsAdvisedWhatItsCalleeCanTake(bool foreign, string kind, bool frozen, string? constraint, string remedy)
    {
        Assert.Equal(remedy, TierAnalyzer.BareRefRemedy(foreign, kind, frozen, constraint));
    }

    [Theory]
    [InlineData("a type parameter", "Borrowed", "Remove 'borrowed', or constrain 'T' 'owned', 'affine' or 'linear'.")]
    [InlineData("a type parameter", "SlotBorrow", "Write a bare 'ref' instead of 'borrowed ref', or constrain 'T' 'owned', 'affine' or 'linear'.")]
    [InlineData("an optional type parameter", "Frozen", "Remove 'frozen', or constrain 'T' 'owned', 'affine' or 'linear'.")]
    public void ATierOnAnUnconstrainedTypeParameterAdvisesTheConstraintsThatMakeItOwned(string shape, string tier, string remedy)
    {
        var type = shape == "a type parameter" ? f.Unconstrained : f.Model.Interner.GetOrCreateUnionType([f.Unconstrained, f.Void]);

        Assert.Equal(remedy, DeclarationTierAnalyzer.OrdinaryRemedy(Site(SiteKind.Parameter, type, Enum.Parse<Tier>(tier)), f.Clones));
    }

    [Theory]
    [InlineData("an affine and a linear closing", "Remove 'borrowed', or declare 'Hold' 'affine' and constrain 'T' 'affine'.")]
    [InlineData("two linear closings", "Remove 'borrowed', or declare 'Hold' 'linear' and constrain 'T' 'linear'.")]
    [InlineData("an owned and an unchangeable closing", "Remove 'borrowed', or declare 'Hold' 'owned' and constrain 'T' 'owned'.")]
    [InlineData("an owned and a linear closing", "Remove 'borrowed'.")]
    public void AGenericTypeClosedMoreThanOnceIsAdvisedOneDeclarationThatAdmitsEveryClosing(string closings, string remedy)
    {
        var hold = Declared("Hold<>", default);
        _ = Hold(hold, "Item", DeclarationFragments.Parameter(hold, hold.Scope, "T"));
        var other = Declared("Other", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
        IMistType[] arguments = closings switch
        {
            "an affine and a linear closing" => [pass, f.Token],
            "two linear closings" => [f.Token, other],
            "an owned and an unchangeable closing" => [f.Engine, f.Int32],
            _ => [f.Engine, f.Token],
        };
        var closed = arguments.Select(argument => (IMistType)f.Model.Interner.GetOrCreateConstructedType(hold, [argument])).ToList();
        var clones = new CloneDerivation([hold, f.Engine, f.Token, pass, other]);

        Assert.All(closed, site => Assert.Equal(remedy, DeclarationTierAnalyzer.OrdinaryRemedy(Site(SiteKind.Parameter, site, Tier.Borrowed), clones, closed)));
    }

    [Theory]
    [InlineData("its own Mist ToString", true, "Call its Mist 'ToString()' in the hole instead, or have 'System.IFormattable' implemented on 'Eng' by a Mist 'ToString(string format, System.IFormatProvider provider)' that reads 'this'.")]
    [InlineData("its own Mist ToString", false, "Concatenate what its Mist 'ToString()' returns instead, or interpolate the value with 'System.IFormattable' implemented on 'Eng' by a Mist 'ToString(string format, System.IFormatProvider provider)' that reads 'this'.")]
    [InlineData("a base's Mist ToString", true, "Call its Mist 'ToString()' in the hole instead, or have 'System.IFormattable' implemented on 'Eng' by a Mist 'ToString(string format, System.IFormatProvider provider)' that reads 'this'.")]
    [InlineData("a .NET ToString", true, "Format the fields you need, or have 'System.IFormattable' implemented on 'Eng' by a Mist 'ToString(string format, System.IFormatProvider provider)' that reads 'this'.")]
    [InlineData("a ToString with a parameter", true, "Format the fields you need, or have 'System.IFormattable' implemented on 'Eng' by a Mist 'ToString(string format, System.IFormatProvider provider)' that reads 'this'.")]
    [InlineData("an optional of its own Mist ToString", true, "Narrow it with 'is Eng x' and call the Mist 'ToString()' of x in the hole instead, or have 'System.IFormattable' implemented on 'Eng' by a Mist 'ToString(string format, System.IFormatProvider provider)' that reads 'this'.")]
    [InlineData("an optional of its own Mist ToString", false, "Narrow it with 'is Eng x' and concatenate what the Mist 'ToString()' of x returns instead, or interpolate the value with 'System.IFormattable' implemented on 'Eng' by a Mist 'ToString(string format, System.IFormatProvider provider)' that reads 'this'.")]
    [InlineData("an optional of a .NET ToString", true, "Narrow it with 'is Eng x' and format the fields of x you need, or have 'System.IFormattable' implemented on 'Eng' by a Mist 'ToString(string format, System.IFormatProvider provider)' that reads 'this'.")]
    public void FormattingAnOwnedValueAdvisesItsMistToStringWhereItHasOne(string declared, bool interpolated, string remedy)
    {
        var eng = Declared("Eng", new MemberModifiers { IsOwned = true });
        var host = eng;
        if(declared == "a base's Mist ToString")
        {
            host = Declared("Base", new MemberModifiers { IsOwned = true });
            eng.BaseType = host;
        }

        List<Parameter> parameters = declared == "a ToString with a parameter" ? [new Parameter("format", f.Model.Type("String"))] : [];
        host.MethodsList.Add(new Method("ToString", f.Model.Type("String"), parameters, new MemberModifiers { IsClrProjected = declared is "a .NET ToString" or "an optional of a .NET ToString" }) { DeclaringType = host });
        var type = declared.StartsWith("an optional", StringComparison.Ordinal) ? f.Model.Interner.GetOrCreateUnionType([eng, f.Void]) : eng;

        Assert.Equal(remedy, ClrBoundaryAnalyzer.Remedy(type, formatting: true, interpolated));
    }

    [Theory]
    [InlineData("an optional of a type with its own Mist member", "Narrow it with 'is Eng x' and call the Mist 'Describe' on x instead.")]
    [InlineData("an optional of a type with a Mist property", "Narrow it with 'is Eng x' and call the Mist 'Describe' on x instead.")]
    [InlineData("an optional of a type without one", "Declare a Mist 'Describe' on 'Eng', then narrow it with 'is Eng x' and call the Mist 'Describe' on x instead.")]
    [InlineData("a union where one member has it", "Declare a Mist 'Describe' on 'Pump', then narrow it with 'is Eng x' or 'is Pump x' and call the Mist 'Describe' on x instead.")]
    [InlineData("an optional type parameter", "Constrain 'U' to an abstract type that declares a Mist 'Describe', then narrow it with 'is U x' and call the Mist 'Describe' on x instead.")]
    [InlineData("an optional reached through an indexer", "Declare a Mist member on 'Eng', then narrow it with 'is Eng x' and call the Mist member on x instead.")]
    public void ADotNetMemberOnAnOptionalOrUnionIsAdvisedToNarrowFirst(string receiver, string remedy)
    {
        var eng = Declared("Eng", new MemberModifiers { IsOwned = true });
        var pump = Declared("Pump", new MemberModifiers { IsOwned = true });
        if(receiver == "an optional of a type with a Mist property")
        {
            eng.PropertiesList.Add(new Property("Describe", f.Model.Type("String"), default) { DeclaringType = eng });
        }
        else if(receiver is "an optional of a type with its own Mist member" or "a union where one member has it")
        {
            eng.MethodsList.Add(new Method("Describe", f.Model.Type("String"), [], default) { DeclaringType = eng });
        }

        var type = receiver switch
        {
            "a union where one member has it" => f.Model.Interner.GetOrCreateUnionType([eng, pump]),
            "an optional type parameter" => f.Model.Interner.GetOrCreateUnionType([f.Constrained, f.Void]),
            _ => f.Model.Interner.GetOrCreateUnionType([eng, f.Void]),
        };

        Assert.Equal(remedy, ClrBoundaryAnalyzer.Remedy(type, formatting: false, member: receiver == "an optional reached through an indexer" ? "this[]" : "Describe"));
    }
}