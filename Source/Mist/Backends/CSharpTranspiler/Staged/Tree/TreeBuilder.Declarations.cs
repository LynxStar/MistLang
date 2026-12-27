using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.Backends.CSharpTranspiler.Staged.Storage;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Tree;

internal sealed partial class TreeBuilder
{
    private IEnumerable<CsMethod> ViewFields(ClosedType view, CsNamed? implementation)
    {
        var contract = (CsNamed)representation.Types[view.Type];
        foreach(var field in view.Fields.Where(field => !field.Declaration.Modifiers.IsStatic
            && field.Declaration.Modifiers.Accessibility == Accessibility.Public))
        {
            var name = field.Declaration.Name;
            var signature = new CsSignature(contract, name, Representation.Stored(representation.Types[field.Type]), false, []);
            var body = new CsBlock([new CsReturn(new CsMember(new CsThis(), name))]);
            yield return new CsMethod(Accessibility.Public, signature, [], null, body, Getter: true,
                Bodyless: implementation is null, Implements: implementation is null ? null : contract);
        }
    }

    private CsMethod SignatureOf(SignatureOnly member)
    {
        var key = member.Signature.Key;
        var signature = representation.Signatures[key];
        if(key.Declaration is MemberBody { Automatic: true } body)
        {
            var property = (Property)(body.SetterFor ?? body.Origin);
            CsExpression receiver = signature.Static ? new CsTypeName(signature.Owner) : new CsThis();
            var parameters = Parameters(signature);
            var keys = parameters.Skip(body.SetterFor is null ? 0 : 1);
            var storage = signature.Static && keys.Any()
                ? Stored((CsNamed)signature.Owner, property.Name, keys.Select(key => new CsVariable(key)))
                : new CsMember(receiver, AccessorLayout.BackingName(property, key.Owner));
            CsStatement action = body.SetterFor is null ? new CsReturn(storage)
                : new CsAssign(Initialize(storage, !signature.Static && representation.Layouts[key.Owner].Readonly), new CsVariable(parameters[0]));
            var access = representation.Layouts[key.Owner].Accessors.ContainsKey(property) ? Accessibility.Internal : signature.Access;
            return new CsMethod(access, signature, parameters, null, new CsBlock([action]), Getter: body.SetterFor is null && parameters.IsEmpty);
        }

        var initial = member.Initializer is { } initializer ? new CsCall(Target(initializer, null), []) : null;
        return new CsMethod(signature.Access, signature, Parameters(signature), null, new CsBlock([]),
            Getter: key.Declaration is MemberBody { Origin: Property }, Bodyless: true, Initial: initial)
        {
            ParameterAttributes = ParameterAttributes(key.Declaration, source => representation.Types[source], false),
        };
    }

    private static ImmutableArray<CsLocal> Parameters(CsSignature signature)
    {
        return [.. signature.Parameters.Select((type, index) => ParameterLocal($"arg{index}", type,
            index < signature.Passing.Length ? signature.Passing[index] : ArgumentPassing.Value,
            index < signature.LentParts.Length ? signature.LentParts[index] : []))];
    }

    internal static CsMethod Forward(Forwarder forward)
    {
        var parameters = Parameters(forward.Slot);
        var target = new CsMember(new CsThis(), forward.Target.Name);
        var arguments = parameters.SelectMany(parameter => parameter.Expanded).Select(parameter => Argument(new CsVariable(parameter), parameter.Passing)).ToList();
        if(forward.Input != forward.Output)
        {
            if(parameters.Any(parameter => !parameter.Loans.IsEmpty))
            {
                throw new UnsupportedConstructException("pack adaptation with composite loans");
            }

            if(forward.Input is { } input)
            {
                var tuple = arguments[input.Position];
                arguments.RemoveAt(input.Position);
                arguments.InsertRange(input.Position, Enumerable.Range(1, input.Width).Select(i => new CsMember(tuple, $"Item{i}")));
            }

            if(forward.Output is { } output)
            {
                var tuple = TupleStorage.Construct(forward.Target.Parameters[output.Position], [.. arguments.GetRange(output.Position, output.Width)]);
                arguments.RemoveRange(output.Position, output.Width);
                arguments.Insert(output.Position, tuple);
            }
        }

        CsExpression value = forward.Getter ? target : new CsCall(target, [.. arguments]);
        if(forward.Target.Async && !forward.Slot.Async)
        {
            value = TaskStorage.Complete(value);
        }

        if(forward.Slot.RefResult)
        {
            value = new CsReference(value, ArgumentPassing.Reference);
        }

        CsStatement step = forward.Slot.Result is CsVoid ? new CsEvaluate(value) : new CsReturn(value);
        return new CsMethod(Accessibility.Public, forward.Slot, parameters, null, new CsBlock([step]),
            Getter: forward.Getter, Implements: forward.Slot.Owner);
    }

    private CsExpression Retype(Operand function, IMistType target)
    {
        if(representation.Function(function.Type) is not { } source
            || representation.Function(target) is not { } destination || source.Waits == destination.Waits)
        {
            return Value(function);
        }

        return new CsNew(destination.Type, [Callback(function, destination.Waits)]);
    }

    private CsExpression Callback(Operand function, bool waits = false)
    {
        if(TypeClasses.Unaliased(function.Type) is not FunctionType type)
        {
            throw new UnsupportedConstructException("supplied callback without a function type");
        }

        var parameters = type.ParameterTypes.Select((parameter, index) =>
            new CsLocal($"arg{index}", Representation.Stored(representation.Types[parameter]), false)).ToImmutableArray();
        var call = FunctionStorage.Call(Value(function), [.. parameters.Select(parameter => new CsVariable(parameter))]);
        var value = waits ? call : TaskStorage.Complete(call);
        CsStatement step = representation.Types[type.ReturnType] is CsVoid ? new CsEvaluate(value) : new CsReturn(value);
        return new CsLambda(parameters, new CsBlock([step]), waits);
    }

    private static CsMethod WrapperConstructor(CsNamed owner, string field, CsType type)
    {
        var signature = new CsSignature(owner, owner.Name, null, false, [type]);
        var value = new CsLocal("value", type, false);
        var body = new CsBlock([new CsAssign(new CsMember(new CsThis(), field), new CsVariable(value))]);
        return new CsMethod(Accessibility.Internal, signature, [value], null, body);
    }

    internal static ImmutableArray<ImmutableArray<CsAttribute>> ParameterAttributes(Method method, Func<IMistType, CsType> represent, bool companion)
    {
        if(!method.ParametersList.Exists(parameter => parameter.DeclaredAttributesList.Count != 0))
        {
            return [];
        }

        var attributes = method.ParametersList.Select(parameter => CsAttribute.Project(parameter.DeclaredAttributesList, represent));
        return companion || ProgramFacts.ExtensionReceiver(method) is not null ? [[], .. attributes] : [.. attributes];
    }

    internal static IEnumerable<CsMethod> Surface(TypeLayout layout, MethodKey key, CsMethod method)
    {
        if(layout.Operators.TryGetValue(key, out var op))
        {
            var signature = method.Signature;
            var receiver = new CsTypeName(signature.Owner);
            var call = new CsCall(new CsMember(receiver, signature.Name), [.. method.Parameters.Select(local => new CsVariable(local))]);
            CsExpression result = call;
            var surface = signature;
            if(op.NullableCopy is { } copy)
            {
                var input = method.Parameters.Single();
                result = new CsConditional(new CsNotNull(new CsVariable(input)), call, new CsDefault(signature.Result!));
                var attribute = new CsAttribute(new CsNamed("System.Diagnostics.CodeAnalysis", "NotNullIfNotNull"),
                    [(null, new CsParameterName(input))])
                { Return = true };
                surface = copy with { Attributes = copy.Attributes.Add(attribute) };
            }

            yield return method with { Operator = op, Signature = surface, Body = new CsBlock([new CsReturn(result)]) };
            yield return method with { Access = Accessibility.Internal, Signature = signature with { Attributes = [] }, ParameterAttributes = [] };
            yield break;
        }

        if(key.Declaration is MemberBody body && layout.Accessors.TryGetValue(body.SetterFor ?? body.Origin, out var shape))
        {
            if((body.SetterFor is not null) == shape.WriteOnly && !shape.Automatic && key.Retained.IsEmpty && !key.Qualified)
            {
                yield return PropertyMethod(method, shape);
                if(!shape.WriteOnly && !shape.Indexed && method.Signature.Name == shape.Name)
                {
                    yield break;
                }
            }

            if(!method.Bodyless)
            {
                yield return method with { Access = Accessibility.Internal, Override = false, Sealed = false, ParameterAttributes = [] };
            }

            yield break;
        }

        yield return method;
    }

    private static CsMethod CopyMethod(CsSignature signature)
    {
        var copy = new CsCall(new CsMember(new CsThis(), "MemberwiseClone"), []);
        var body = new CsBlock([new CsReturn(new CsCast(signature.Owner, copy))]);
        return new CsMethod(Accessibility.Internal, signature, [], null, body);
    }

    private static CsMethod ConvertToBase(CsNamed owner, BaseConversion conversion)
    {
        var signature = new CsSignature(owner, "op_Implicit", conversion.Destination, true, [owner]);
        var source = new CsLocal("value", owner, false);
        var result = new CsLocal("result", conversion.Destination, false);
        var copies = conversion.Fields.Select(name =>
            new CsAssign(new CsMember(new CsVariable(result), name), new CsMember(new CsVariable(source), name)));
        var body = new CsBlock([new CsDeclarationStatement(result, new CsDefault(conversion.Destination)), .. copies, new CsReturn(new CsVariable(result))]);
        return new CsMethod(Accessibility.Public, signature, [source], null, body, Conversion: true);
    }
}