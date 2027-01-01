using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed class ListIndexFragments
{
    public ClassType List { get; }
    public ConstructedType Integers { get; }
    public RefinedType IndexType { get; }
    public Indexer Indexer { get; }
    public Constructor Constructor { get; }
    public Property Count { get; }
    public Method Add { get; }
    public Method Clear { get; }

    public ListIndexFragments(HandBuiltModel model)
    {
        List = model.Type("List<>");
        List.Modifiers = DeclarationFragments.Public with { Discipline = SubstructuralDiscipline.Affine };
        var slot = new TypeParameter("T", 0, List.Scope, List) { ProjectedOwnership = OwnershipKind.Owned };
        slot.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Affine));
        List.TypeParametersList.Add(slot);

        var integer = model.Type("Int32");
        Integers = model.Interner.GetOrCreateConstructedType(List, [integer]);
        Constructor = new Constructor("List", List, [], DeclarationFragments.Public) { DeclaringType = List, Body = HandBuiltModel.Block() };
        List.ConstructorsList.Add(Constructor);
        var countField = new Field("count", integer, default, new MemberModifiers()) { DeclaringType = List };
        List.FieldsList.Add(countField);
        var countRead = new FieldReferenceExpression(HandBuiltModel.Node(), countField);
        Count = new Property("Count", integer, DeclarationFragments.Public with { IsLocal = true, IsReadonly = true })
        {
            DeclaringType = List,
            Getter = FieldEffectFragments.Accessor(HandBuiltModel.Block(new ReturnStatement(countRead, integer))),
        };
        List.PropertiesList.Add(Count);

        var bounds = new ConjunctionPattern(HandBuiltModel.Node(), integer, [
            new ComparisonPattern(HandBuiltModel.Node(), integer, ComparisonKind.GreaterThanOrEqual, HandBuiltModel.Literal(integer, 0)),
            new ComparisonPattern(HandBuiltModel.Node(), integer, ComparisonKind.LessThan, new PropertyReferenceExpression(HandBuiltModel.Node(), Count)),
        ]);
        IndexType = HandBuiltRefinements.RefinePattern(integer, bounds, null);
        Indexer = new Indexer(slot, [new Parameter("index", IndexType)], DeclarationFragments.Public with { IsLocal = true })
        {
            DeclaringType = List,
            Getter = new PropertyAccessor
            {
                OwnModifiers = new MemberModifiers { IsLocal = true, IsReadonly = true },
                IsAuto = true,
            },
        };
        List.IndexersList.Add(Indexer);

        Add = countWriter("Add", [new Parameter("item", slot)], 1);
        Clear = countWriter("Clear", [], 0);

        Method countWriter(string name, List<Parameter> parameters, int value)
        {
            var change = HandBuiltRefinements.Assign(new FieldReferenceExpression(HandBuiltModel.Node(), countField), HandBuiltModel.Literal(integer, value));
            var method = new Method(name, model.Type("Void"), parameters, DeclarationFragments.Public with { IsLocal = true })
            {
                DeclaringType = List,
                Body = HandBuiltModel.Block(HandBuiltRefinements.Evaluate(change)),
            };
            List.MethodsList.Add(method);
            return method;
        }
    }
}