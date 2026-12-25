using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed record ReadonlyConstruction(Field Field, Expression Value)
{
    public static ReadonlyConstruction? For(Constructor constructor, ConcreteType owner)
    {
        if(owner.BaseType is not null || owner.FieldsList is not [{ Initializer: null, Modifiers.IsStatic: false } field]
            || !(owner.IsReadonly || field.Modifiers.IsReadonly) || owner.PropertiesList.Count != 0
            || constructor.Body?.Statements is not [ExpressionStatement { Expression: AssignmentExpression { IsCoalescing: false } assignment }]
            || constructor.ParametersList.Any(parameter => parameter.Modifier.IsRef || parameter.Modifier.Ownership != default
                || OwnedTypes.IsOwnedValue(parameter.Type, FlowGraphs.Shared.Clones))
            || BodyEmitter.EmitTypeDefault(field.Type) is null)
        {
            return null;
        }

        var target = assignment.Target switch
        {
            FieldReferenceExpression reference => reference.Field,
            MemberAccessExpression { Receiver: ThisExpression, Member: FieldResult result } => result.Field,
            _ => null,
        };

        // Moving evaluation ahead of allocation is sound only when no initializer has effects and the receiver cannot escape or be observed.
        return ReferenceEquals(target, field) && !BodyWalker.DescendantsAndSelf(assignment.Value).Any(node => node is ThisExpression
            or FieldReferenceExpression { Field.Modifiers.IsStatic: false } or PropertyReferenceExpression { Property.Modifiers.IsStatic: false }
            or MethodReferenceExpression { Method.Modifiers.IsStatic: false } or FunctionReferenceExpression { Method.Modifiers.IsStatic: false })
            ? new ReadonlyConstruction(field, assignment.Value) : null;
    }

    public void Emit(Constructor constructor, ConcreteType owner, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var routed = SlotRoutes.Carried(owner);
        var marker = $"__Allocation_{AsyncConstruction.Suffix(constructor)}";
        var type = TypeEmitter.EmitTypeName(owner);
        var fieldType = TypeNameEmitter.Emit(Field.Type);
        var runtime = ConstructionLowering.TracksInstance(Field, TypeNameEmitter.Closed(Field.Type)) ? ConstructionLowering.Runtime() : null;
        var parameterType = runtime is null ? fieldType : $"({fieldType} Value, {runtime}.State Constructed)";
        writer.WriteLine($"private readonly struct {marker} {{ }}");
        writer.WriteLine($"private {TypeEmitter.CleanName(owner)}({string.Join(", ", SlotRoutes.HiddenParameters(routed).Prepend($"{marker} _"))}, {parameterType} value)");
        using(writer.Block())
        {
            if(routed.Count > 0)
            {
                ValueRouteEmitter.EmitAssignments(owner, writer);
            }

            var stored = runtime is null ? "value" : $"{runtime}.Store(value, out this.{ConstructionLowering.FieldName(Field)})";
            writer.WriteLine($"this.{IdentifierSpelling.Of(Field.Name)} = {stored};");
        }

        var parameters = ParameterEmitter.Emit(constructor.ParametersList, diagnostics, method: constructor);
        var accessibility = MemberAccessibility.Spell(MemberAccessibility.Of(constructor.Modifiers.Accessibility, owner, constructor), owner, constructor);
        writer.WriteLine($"{accessibility}static async {TypeNames.Of("System.Threading.Tasks.Task")}<{type}> {AsyncConstruction.Factory(constructor)}({string.Join(", ", SlotRoutes.HiddenParameters(routed).Append(parameters))})");
        using(writer.Block())
        {
            using var names = LocalNames.Enter(constructor.Body!, constructor.ParametersList.Select(parameter => parameter.Name), constructor);
            using var lifetimes = LifetimeLowering.Enter(constructor.Body!, constructor, owner);
            var value = BodyEmitter.TemporaryName();
            var valueType = runtime is null ? fieldType : "var";
            BodyEmitter.EmitSequenced(Value, $"{valueType} {value} = ", writer, diagnostics, slot: Field.Type, constructionValue: runtime is not null);
            writer.WriteLine($"return new {type}({string.Join(", ", SlotRoutes.HiddenNames(routed).Prepend($"default({marker})"))}, {value});");
        }
    }
}