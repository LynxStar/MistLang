using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Ownership;

internal static partial class UsesTable
{
    private static Row[] Calls()
    {
        return
        [
            Row.Unwritten<LocalReferenceExpression>(),
            Row.Unwritten<ThisExpression>(),
            Row.Unwritten<FieldReferenceExpression>(),
            Row.Unwritten<BackingFieldReferenceExpression>(),
            Row.Unwritten<MemberAccessExpression>(),
            Row.Unwritten<PropertyReferenceExpression>(),
            Row.Unwritten<ExtensionPropertyAccessExpression>(),
            Row.Unwritten<IndexExpression>(),
            Row.Unwritten<ElementReadExpression>(),
            Row.Unwritten<InvocationExpression>(),
            Row.Unwritten<NewExpression>(),
            Row.Unwritten<ObjectInitializerAssignment>(),
            Row.Unwritten<CloneExpression>(),
            Row.Unwritten<ImplicitConversionExpression>(),
            Row.Unwritten<CastExpression>(),
            Row.Unwritten<AsExpression>(),
            Row.Unwritten<BinaryExpression>(),
            Row.Unwritten<UnaryExpression>(),
        ];
    }
}