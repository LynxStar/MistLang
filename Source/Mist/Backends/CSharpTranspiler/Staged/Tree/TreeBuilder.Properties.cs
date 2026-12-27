using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Storage;
using Mist.ProgramModel.Model.Enums;

namespace Mist.Backends.CSharpTranspiler.Staged.Tree;

internal sealed partial class TreeBuilder
{
    private static CsExpression Initialize(CsExpression storage, bool readOnly)
    {
        if(!readOnly)
        {
            return storage;
        }

        // A checked transfer or constructor-only setter fills fresh storage outside the C# constructor.
        var runtime = new CsTypeName(new CsNamed("System.Runtime.CompilerServices", "Unsafe"));
        return new CsCall(new CsMember(runtime, "AsRef"), [new CsReference(storage, ArgumentPassing.ReadonlyReference)]);
    }

    private CsMethod TransferProperty(CsNamed owner, TypeLayout layout, ClosedField field)
    {
        var type = Representation.Stored(representation.Types[field.Type]);
        var storage = new CsMember(new CsThis(), field.Declaration.Name);
        var signature = new CsSignature(owner, representation.Transfers[field.Declaration], type, false, []);
        var value = new CsVariable(new CsLocal("value", type, false));
        return new CsMethod(Accessibility.Internal, signature, [], null, new CsBlock([new CsReturn(storage)]), Getter: true)
        {
            Setter = new CsBlock([new CsAssign(Initialize(storage, layout.Fields[field.Declaration].Readonly), value)]),
        };
    }

    private static CsMethod StoredProperty(CsNamed owner, CsField field, AccessorLayout property, string backing)
    {
        var signature = new CsSignature(owner, property.Name, field.Type, field.Static, [])
        {
            Attributes = property.Attributes,
            Readonly = property.ReadonlyGetter,
        };
        var storage = new CsMember(field.Static ? new CsTypeName(owner) : new CsThis(), backing);
        var value = new CsVariable(new CsLocal("value", field.Type, false));
        return new CsMethod(property.Access, signature, [], null, new CsBlock([new CsReturn(storage)]), Getter: true)
        {
            Accessors = property,
            Setter = property.HasSetter ? new CsBlock([new CsAssign(storage, value)]) : null,
        };
    }

    private static CsMethod PropertyMethod(CsMethod getter, AccessorLayout shape)
    {
        var signature = getter.Signature;
        if(shape.WriteOnly)
        {
            signature = signature with { Result = signature.Parameters[^1], Parameters = signature.Parameters.RemoveAt(signature.Parameters.Length - 1) };
            getter = getter with { Parameters = getter.Parameters.RemoveAt(getter.Parameters.Length - 1), Body = new CsBlock([]) };
        }

        CsExpression receiver = signature.Static ? new CsTypeName(signature.Owner) : new CsThis();
        ImmutableArray<CsExpression> arguments = [.. getter.Parameters.SelectMany(parameter => parameter.Expanded)
            .Select(parameter => Argument(new CsVariable(parameter), parameter.Passing))];
        var body = getter.Body;
        if(!getter.Bodyless && getter.Implements is null && !shape.WriteOnly && (shape.Indexed || signature.Name != shape.Name))
        {
            CsExpression read = new CsMember(receiver, signature.Name);
            if(shape.Indexed)
            {
                read = new CsCall(read, arguments);
            }

            if(signature.RefResult)
            {
                read = new CsReference(read, ArgumentPassing.Reference);
            }

            body = new CsBlock([new CsReturn(read)]);
        }

        CsBlock? setter = null;
        if(!getter.Bodyless && shape.Setter is { } target)
        {
            var value = new CsVariable(new CsLocal("value", signature.Result!, false));
            var call = new CsCall(new CsMember(receiver, target.Name), [.. arguments, value]);
            setter = new CsBlock([new CsEvaluate(call)]);
        }

        return getter with
        {
            Access = shape.Access,
            Signature = signature with { Name = shape.Name, Attributes = shape.Attributes },
            Getter = true,
            Body = body,
            Setter = setter,
            Accessors = shape,
        };
    }
}