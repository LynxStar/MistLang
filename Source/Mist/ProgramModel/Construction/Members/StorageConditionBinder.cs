using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Members;

internal static class StorageConditionBinder
{
    public static void Bind(Method method, DiagnosticBag diagnostics)
    {
        if(method.DeclarationNode is not MethodDeclarationNode { Constraints.IsDefaultOrEmpty: false } declaration)
        {
            return;
        }

        foreach(var clause in declaration.Constraints.OfType<EmptyStorageClauseWhereClauseNode>())
        {
            var field = (method.DeclaringType as ConcreteType)?.FieldsList.Find(field => field.Name == clause.Field.Lexeme);
            var index = method.ParametersList.FindIndex(parameter => parameter.Name == clause.Index.Lexeme);
            if(!method.Modifiers.IsStatic && field is { Modifiers.IsStatic: false } && Indexability.ArrayElement(field.Type) is { } element
                && OptionalUnion.InnerType(element) is not null && index >= 0
                && method.ParametersList[index] is { Modifier.IsRef: false } parameter
                && (parameter.Type is RefinedType refined ? refined.BaseType : parameter.Type).FullyQualifiedName == WellKnownTypes.Int32.FullyQualifiedName)
            {
                method.EmptyStorageConditions.Add(new EmptyStorageCondition(field, index));
            }
            else
            {
                diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.InvalidStorageCondition, clause, null);
            }
        }
    }
}