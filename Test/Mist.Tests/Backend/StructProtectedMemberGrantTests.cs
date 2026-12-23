using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// <c>Bank.Account</c> is a struct whose members name <c>Bank</c>'s restricted <c>Note</c>, which derives from
/// <c>Root</c> (full-accessibility-model Requirement 15.4).
/// </summary>
public sealed class StructProtectedMemberGrantTests
{
    private readonly HandBuiltModel built = new();
    private readonly MistAssembly self;
    private readonly ClassType bank;
    private readonly ClassType root;
    private readonly ClassType note;
    private readonly ClassType other;

    public StructProtectedMemberGrantTests()
    {
        self = built.Model.AddSelfAssembly("probe");
        bank = Register(new ClassType("Bank", "Probe", new Scope(null), null, null), Accessibility.Public);
        var unit = new CompilationUnit { SourcePath = "bank.mist" };
        unit.Types.Add(bank);
        self.CompilationUnits.Add(unit);
        root = Nested("Root", Accessibility.Protected);
        note = Nested("Note", Accessibility.Protected);
        note.BaseType = root;
        other = Nested("Other", Accessibility.Protected);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("field")]
    [InlineData("method")]
    [InlineData("parameter")]
    [InlineData("constructor")]
    [InlineData("property")]
    [InlineData("indexer")]
    [InlineData("nested base")]
    public void ATypeAProtectedMemberNamesIsGranted_AndWhatThatTypeExposes(string member)
    {
        Declare(Account(Accessibility.Public), member, Accessibility.Protected);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.True(UnionSpecialization.GrantsAssemblyAccess(note));
        Assert.True(UnionSpecialization.GrantsAssemblyAccess(root));
        Assert.False(UnionSpecialization.GrantsAssemblyAccess(other));
        Assert.False(UnionSpecialization.GrantsAssemblyAccess(bank));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(Accessibility.Public, Accessibility.Private)]
    [InlineData(Accessibility.Protected, Accessibility.Protected)]
    [InlineData(Accessibility.Private, Accessibility.Protected)]
    public void ATypeThatAlreadyReachesAsFarAsTheMemberIsNotGranted(Accessibility account, Accessibility member)
    {
        Declare(Account(account), "method", member);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.False(UnionSpecialization.GrantsAssemblyAccess(note));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(Accessibility.Public, false, true)]
    [InlineData(Accessibility.Protected, false, false)]
    [InlineData(Accessibility.Private, false, false)]
    [InlineData(Accessibility.Public, true, false)]
    public void ATypeHeldInPrivateStateIsGrantedWhereTheAncestorFactoryReachesFurther(Accessibility account, bool isStatic, bool granted)
    {
        var holder = Account(account);
        holder.FieldsList.Add(new Field("held", note, OwnershipKind.Unrestricted, Modifiers(Accessibility.Private) with { IsStatic = isStatic })
        {
            DeclaringType = holder,
        });

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Equal(granted, UnionSpecialization.GrantsAssemblyAccess(note));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AClassesProtectedMemberGrantsNothing()
    {
        var account = Nested("Account", Accessibility.Public);
        Declare(account, "field", Accessibility.Protected);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.False(UnionSpecialization.GrantsAssemblyAccess(note));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(Accessibility.Private, true)]
    [InlineData(Accessibility.Protected, false)]
    public void ATypeOfAnOuterStructIsGrantedWhereNothingElseWidensIt(Accessibility access, bool granted)
    {
        var outer = Account(Accessibility.Public);
        var named = Register(new ClassType("Named", "Probe", new Scope(outer.Scope), outer, null), access);
        var inner = Register(new StructType("Inner", "Probe", new Scope(outer.Scope), outer, null), Accessibility.Internal);
        outer.NestedTypes.Add(named);
        outer.NestedTypes.Add(inner);
        _ = Hold(inner, named);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Equal(granted, UnionSpecialization.GrantsAssemblyAccess(named));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false)]
    [InlineData(true)]
    public void AMemberIsPrivateWhereTheTypeItNamesCannotBeWidened(bool throughNote)
    {
        var converter = new ClassType("Converter", "Clr", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        var descriptor = new ClassType("Descriptor", "Clr", new Scope(converter.Scope), converter, null)
        {
            Assembly = MistAssembly.Ambient,
            Modifiers = Modifiers(Accessibility.Protected),
        };
        converter.NestedTypes.Add(descriptor);
        bank.BaseType = converter;
        note.FieldsList.Add(new Field("source", descriptor, OwnershipKind.Unrestricted, Modifiers(Accessibility.Public)) { DeclaringType = note });
        var account = Account(Accessibility.Public);
        var confined = Hold(account, throughNote ? note : descriptor);
        var reachable = Hold(account, other);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Equal(Accessibility.Private, StructAccessibility.Of(Accessibility.Protected, account, confined));
        Assert.False(UnionSpecialization.GrantsAssemblyAccess(note));
        Assert.Equal(Accessibility.Internal, StructAccessibility.Of(Accessibility.Protected, account, reachable));
        Assert.True(UnionSpecialization.GrantsAssemblyAccess(other));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void TheAncestorFactoryTakesStateOfATypeThatCannotBeWidenedAsAnObject()
    {
        var converter = new ClassType("Converter", "Clr", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        var descriptor = new ClassType("Descriptor", "Clr", new Scope(converter.Scope), converter, null)
        {
            Assembly = MistAssembly.Ambient,
            Modifiers = Modifiers(Accessibility.Protected),
        };
        converter.NestedTypes.Add(descriptor);
        bank.BaseType = converter;
        var account = Account(Accessibility.Public);
        foreach(var held in new[] { descriptor, note })
        {
            account.FieldsList.Add(new Field($"held{held.Name}", held, OwnershipKind.Unrestricted, Modifiers(Accessibility.Private)) { DeclaringType = account });
        }

        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        var anyEmitted = false;

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        TypeEmitter.Emit(bank, ConstraintClosureMap.Build(built.Model, diagnostics), built.Model.VariadicUses, writer, diagnostics, ref anyEmitted);

        var code = writer.ToString();
        Assert.Contains("internal static Account __FromParts(object? p0, Probe.Bank.Note p1, ", code, StringComparison.Ordinal);
        Assert.Contains("private Account(Clr.Converter.Descriptor p0, Probe.Bank.Note p1, ", code, StringComparison.Ordinal);
        Assert.Contains("return new Account((Clr.Converter.Descriptor)p0!, p1, ", code, StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("descriptor", false, "Descriptor")]
    [InlineData("exposing", false, "Note")]
    [InlineData("holding", false, null)]
    [InlineData("other", false, null)]
    [InlineData("descriptor", true, null)]
    public void AStructIsRefusedWhereItsBaseHoldsATypeItCannotBeGiven(string held, bool isWithinBank, string? refused)
    {
        var converter = new ClassType("Converter", "Clr", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        var descriptor = new ClassType("Descriptor", "Clr", new Scope(converter.Scope), converter, null)
        {
            Assembly = MistAssembly.Ambient,
            Modifiers = Modifiers(Accessibility.Protected),
        };
        converter.NestedTypes.Add(descriptor);
        bank.BaseType = converter;
        note.FieldsList.Add(new Field("source", descriptor, OwnershipKind.Unrestricted, Modifiers(held == "holding" ? Accessibility.Private : Accessibility.Public)) { DeclaringType = note });
        var account = Account(Accessibility.Public);
        account.FieldsList.Add(new Field("held", held switch { "descriptor" => descriptor, "other" => other, _ => note }, OwnershipKind.Unrestricted, Modifiers(Accessibility.Private))
        {
            DeclaringType = account,
        });
        var enclosing = isWithinBank ? bank : null;
        var savings = Register(new StructType("Savings", "Probe", new Scope(enclosing?.Scope), enclosing, BindingFragments.At<BodyTypeTypeDeclarationNode>(17)) { BaseType = account }, Accessibility.Public);
        if(isWithinBank)
        {
            bank.NestedTypes.Add(savings);
        }
        else
        {
            self.CompilationUnits[0].Types.Add(savings);
        }

        var diagnostics = new DiagnosticBag();

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        if(refused is null)
        {
            Assert.Empty(diagnostics.ToImmutableArray());
            return;
        }

        var refusal = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal("MIST0721", refusal.Number.Value);
        Assert.Equal(17, Assert.IsType<SourceRange>(refusal.Location).Offset);
        Assert.Equal(["Savings", "Account", refused], refusal.Arguments.Select(argument => Assert.IsType<TypeValue>(argument).Spelling));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void TheTypeIsEmittedAsFarAsTheMemberThatNamesIt()
    {
        var account = Account(Accessibility.Public);
        Declare(account, "field", Accessibility.Protected);
        var pair = new TupleNewtype("Pair", "Probe", new Scope(bank.Scope), bank)
        {
            Shape = new TupleType([built.Type("Int32"), built.Type("Int32")]),
        };
        bank.NestedTypes.Add(Register(pair, Accessibility.Protected));
        account.FieldsList.Add(new Field("both", pair, OwnershipKind.Unrestricted, Modifiers(Accessibility.Protected)) { DeclaringType = account });
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        var anyEmitted = false;

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        TypeEmitter.Emit(bank, ConstraintClosureMap.Build(built.Model, diagnostics), built.Model.VariadicUses, writer, diagnostics, ref anyEmitted);

        var code = writer.ToString();
        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("protected internal class Note", code, StringComparison.Ordinal);
        Assert.Contains("protected internal class Root", code, StringComparison.Ordinal);
        Assert.Contains("protected internal struct Pair", code, StringComparison.Ordinal);
        Assert.Contains("protected class Other", code, StringComparison.Ordinal);
        Assert.Contains("internal Probe.Bank.Note held", code, StringComparison.Ordinal);
    }

    private static Field Hold(StructType holder, ClassType type)
    {
        var field = new Field($"held{holder.FieldsList.Count}", type, OwnershipKind.Unrestricted, Modifiers(Accessibility.Protected)) { DeclaringType = holder };
        holder.FieldsList.Add(field);
        return field;
    }

    private void Declare(ConcreteType account, string member, Accessibility access)
    {
        var integer = built.Type("Int32");
        var modifiers = Modifiers(access);
        switch(member)
        {
            case "field":
                account.FieldsList.Add(new Field("held", note, OwnershipKind.Unrestricted, modifiers) { DeclaringType = account });
                break;

            case "method":
                account.MethodsList.Add(new Method("Make", note, [], modifiers) { DeclaringType = account });
                break;

            case "parameter":
                account.MethodsList.Add(new Method("Take", integer, [new Parameter("note", note)], modifiers) { DeclaringType = account });
                break;

            case "constructor":
                account.ConstructorsList.Add(new Constructor("Account", account, [new Parameter("note", note)], modifiers) { DeclaringType = account });
                break;

            case "property":
                account.PropertiesList.Add(new Property("Held", note, modifiers) { DeclaringType = account });
                break;

            case "indexer":
                account.IndexersList.Add(new Indexer(integer, [new Parameter("note", note)], modifiers) { DeclaringType = account });
                break;

            default:
                var inner = Register(new ClassType("Inner", "Probe", new Scope(account.Scope), account, null) { BaseType = note }, access);
                account.NestedTypes.Add(inner);
                break;
        }
    }

    private StructType Account(Accessibility access)
    {
        var account = Register(new StructType("Account", "Probe", new Scope(bank.Scope), bank, null), access);
        bank.NestedTypes.Add(account);
        return account;
    }

    private ClassType Nested(string name, Accessibility access)
    {
        var type = Register(new ClassType(name, "Probe", new Scope(bank.Scope), bank, null), access);
        bank.NestedTypes.Add(type);
        return type;
    }

    private T Register<T>(T type, Accessibility access) where T : MemberType
    {
        type.Assembly = self;
        type.Modifiers = Modifiers(access);
        _ = built.Model.RegisterType(type);
        return type;
    }

    private static MemberModifiers Modifiers(Accessibility access)
    {
        return new MemberModifiers { Accessibility = access };
    }
}