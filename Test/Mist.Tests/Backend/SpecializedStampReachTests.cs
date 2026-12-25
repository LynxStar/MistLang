using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// <c>Bank</c> is emitted once per closing, so a copy's body cannot name the <c>Cell</c> nested in another copy.
/// </summary>
[Trait("Tier", "1")]
public sealed class SpecializedStampReachTests
{
    [Fact]
    public void ACopyHasOnlyTheClosingsItIsPlannedAndNestsWithIt()
    {
        var source = new DeclarationFragments();
        var built = source.Built;
        var integer = built.Type("Int32");
        var boolean = built.Type("Boolean");
        var bank = Declare(source, "Bank<>");
        Store(source, bank, "T");
        var cell = Declare(source, "Cell<>", bank);
        cell.TypeParametersList.Add(new TypeParameter("U", 0, cell.Scope, cell));
        var plain = Declare(source, "Plain<>");
        plain.TypeParametersList.Add(new TypeParameter("V", 0, plain.Scope, plain));
        var unit = new CompilationUnit { SourcePath = "bank.mist" };
        unit.Types.AddRange([bank, plain]);
        built.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        var ofInteger = built.Interner.GetOrCreateConstructedType(bank, [integer]);
        var ofBoolean = built.Interner.GetOrCreateConstructedType(bank, [boolean]);
        var joined = built.Interner.GetOrCreateConstructedType(cell, [boolean], ofInteger);
        _ = built.Interner.GetOrCreateConstructedType(cell, [integer], ofBoolean);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());
        var closings = new JointClosings(built.Model);

        Assert.True(closings.Has(ofInteger));
        Assert.False(closings.Has(new ConstructedType(bank, [built.Type("Double")])));
        Assert.True(closings.Has(joined));
        Assert.False(closings.Has(new ConstructedType(cell, [boolean], ofBoolean)));
        Assert.True(closings.Has(new ConstructedType(plain, [built.Type("Double")])));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARangeAndItsBaseCloseSeparateCopies(bool rangeFirst)
    {
        var source = new DeclarationFragments();
        var built = source.Built;
        IMistType integer = built.Type("Int32");
        IMistType level = HandBuiltModel.Refined(integer, "Level");
        var boolean = built.Type("Boolean");
        var bank = Declare(source, "Bank<>");
        Store(source, bank, "T");
        var cell = Declare(source, "Cell<>", bank);
        cell.TypeParametersList.Add(new TypeParameter("U", 0, cell.Scope, cell));
        var unit = new CompilationUnit { SourcePath = "bank.mist" };
        unit.Types.Add(bank);
        built.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        var cells = (rangeFirst ? new[] { level, integer } : [integer, level])
            .Select(argument => built.Interner.GetOrCreateConstructedType(cell, [boolean], built.Interner.GetOrCreateConstructedType(bank, [argument])))
            .ToList();

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());
        var closings = new JointClosings(built.Model);

        Assert.All(cells, closing => Assert.True(closings.Has(closing)));
    }

    [Theory]
    [InlineData(Accessibility.Private, false)]
    [InlineData(Accessibility.Protected, true)]
    public void ACopyRegistersOnlyTheNestedTypesItCanName(Accessibility access, bool derivedReaches)
    {
        var source = new DeclarationFragments();
        var built = source.Built;
        var integer = built.Type("Int32");
        var bank = Declare(source, "Bank<>");
        Store(source, bank, "T");
        var cell = Declare(source, "Cell<>", bank, access);
        Store(source, cell, "U");
        var kid = Declare(source, "Kid");
        var unit = new CompilationUnit { SourcePath = "bank.mist" };
        unit.Types.AddRange([bank, kid]);
        built.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        var ofInteger = built.Interner.GetOrCreateConstructedType(bank, [integer]);
        var ofBoolean = built.Interner.GetOrCreateConstructedType(bank, [built.Type("Boolean")]);
        var own = built.Interner.GetOrCreateConstructedType(cell, [integer], ofInteger);
        var other = built.Interner.GetOrCreateConstructedType(cell, [integer], ofBoolean);
        kid.BaseType = ofBoolean;

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.False(StampVisibility.Nameable(own));
        Assert.Equal((false, derivedReaches), (registers(kid, own), registers(kid, other)));
        using(UnionSpecialization.For(ofInteger))
        {
            Assert.Equal((true, false), (registers(bank, own), registers(bank, other)));
        }

        using(UnionSpecialization.For(ofBoolean))
        {
            Assert.Equal((false, true), (registers(bank, own), registers(bank, other)));
        }

        bool registers(ClassType owner, IMistType type)
        {
            return StampVisibility.Registers(HandBuiltModel.Block(), [cell], owner, type);
        }
    }

    private static ClassType Declare(DeclarationFragments source, string name, ClassType? declaring = null, Accessibility level = Accessibility.Public)
    {
        var type = source.Class(name, declaring, level);
        _ = source.Built.Model.RegisterType(type);
        return type;
    }

    private static void Store(DeclarationFragments source, ClassType owner, string name)
    {
        var parameter = new TypeParameter(name, 0, owner.Scope, owner);
        owner.TypeParametersList.Add(parameter);
        owner.FieldsList.Add(new Field(name, source.Built.Interner.GetOrCreateUnionType([parameter, source.Built.Type("String")]), OwnershipKind.Unrestricted, owner.Modifiers) { DeclaringType = owner });
    }
}