using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed class ListTransferFragments
{
    public ClassType Page { get; } = HandBuiltModel.Class("Page");
    public ClassType List { get; } = HandBuiltModel.Class("List<>");
    public ClassType Shelf { get; } = HandBuiltModel.Class("Shelf");
    public ConstructedType Pages { get; }
    public Constructor Constructor { get; }
    public Property Count { get; }
    public Method Take { get; }

    public ListTransferFragments(HandBuiltModel model)
    {
        Page.Modifiers = DeclarationFragments.Public with { Discipline = SubstructuralDiscipline.Linear };
        List.Modifiers = DeclarationFragments.Public with { Discipline = SubstructuralDiscipline.Affine };
        var slot = new TypeParameter("T", 0, List.Scope, List) { ProjectedOwnership = OwnershipKind.Owned };
        slot.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Affine));
        List.TypeParametersList.Add(slot);
        Pages = model.Interner.GetOrCreateConstructedType(List, [Page]);

        Constructor = new Constructor("List", List, [], DeclarationFragments.Public) { DeclaringType = List, Body = HandBuiltModel.Block() };
        List.ConstructorsList.Add(Constructor);
        Count = new Property("Count", model.Type("Int32"), DeclarationFragments.Public with { IsLocal = true, IsReadonly = true })
        {
            DeclaringType = List,
            Getter = FieldEffectFragments.Accessor(isAuto: true),
        };
        List.PropertiesList.Add(Count);

        var parameter = new Parameter("xs", Pages, new ParameterModifier(false, false, OwnershipKind.Owned));
        Take = new Method("Take", model.Type("Void"), [parameter], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = Shelf };
        Shelf.MethodsList.Add(Take);
    }
}