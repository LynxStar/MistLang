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
    [Theory]
    [InlineData(Accessibility.Private, false)]
    [InlineData(Accessibility.Protected, true)]
    public void ACopyRegistersOnlyTheNestedTypesItCanName(Accessibility access, bool derivedReaches)
    {
        var source = new DeclarationFragments();
        var built = source.Built;
        var integer = built.Type("Int32");
        var text = built.Type("String");
        var bank = Declare("Bank<>");
        Store(bank, "T");
        var cell = Declare("Cell<>", bank, access);
        Store(cell, "U");
        var kid = Declare("Kid");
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
        Assert.Equal((false, derivedReaches), (Registers(kid, own), Registers(kid, other)));
        using(UnionSpecialization.For(ofInteger))
        {
            Assert.Equal((true, false), (Registers(bank, own), Registers(bank, other)));
        }

        using(UnionSpecialization.For(ofBoolean))
        {
            Assert.Equal((false, true), (Registers(bank, own), Registers(bank, other)));
        }

        bool Registers(ClassType owner, IMistType type)
        {
            return StampVisibility.Registers(HandBuiltModel.Block(), [cell], owner, type);
        }

        ClassType Declare(string name, ClassType? declaring = null, Accessibility level = Accessibility.Public)
        {
            var type = source.Class(name, declaring, level);
            _ = built.Model.RegisterType(type);
            return type;
        }

        void Store(ClassType owner, string name)
        {
            var parameter = new TypeParameter(name, 0, owner.Scope, owner);
            owner.TypeParametersList.Add(parameter);
            owner.FieldsList.Add(new Field(name, built.Interner.GetOrCreateUnionType([parameter, text]), OwnershipKind.Unrestricted, owner.Modifiers) { DeclaringType = owner });
        }
    }
}