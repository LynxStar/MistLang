using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal static class PatternBindingTypes
{
    public static ConstructedType IntegerArray(BindingFragments fragments)
    {
        var array = fragments.Built.Type("Array<,>");
        var integer = fragments.Built.Type("Int32");
        fragments.Register(array);
        return fragments.Built.Interner.GetOrCreateConstructedType(array,
            [integer, fragments.Built.Interner.GetOrCreateUnknownValue(integer)]);
    }

    public static (ClassType Animal, ClassType Dog) AnimalAndDog(BindingFragments fragments)
    {
        var animal = HandBuiltModel.Class("Animal");
        var dog = HandBuiltModel.Class("Dog", animal);
        fragments.Register(animal);
        fragments.Register(dog);
        return (animal, dog);
    }

    public static ClassType Box(BindingFragments fragments)
    {
        var box = HandBuiltModel.Class("Box<>");
        var element = DeclarationFragments.Parameter(box, box.Scope, "T");
        box.FieldsList.Add(new Field("item", element, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = box });
        fragments.Register(box);
        return box;
    }

    public static Property Property(MemberType owner, string name, IMistType type)
    {
        var property = new Property(name, type, DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor(),
        };
        owner.PropertiesList.Add(property);
        return property;
    }

    public static void Alias(BindingFragments fragments, string name, string writtenType, IMistType target)
    {
        var syntax = ParsedSyntax.Parse($"type {name} = {writtenType};", MistParser.WithPositions.ParseTypeAliasDeclaration);
        fragments.Register(new TypeAlias(name, "Probe", fragments.Types, null, syntax)
        {
            AliasedType = target,
            Modifiers = DeclarationFragments.Public,
        });
    }
}