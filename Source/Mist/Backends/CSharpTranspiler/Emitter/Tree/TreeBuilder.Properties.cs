using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.ProgramModel.Model.Enums;

namespace Mist.Backends.CSharpTranspiler.Emitter.Tree;

internal sealed partial class TreeBuilder
{
    private CsMethod TransferProperty(CsNamed owner, ClosedField field)
    {
        var type = Representation.Stored(representation.Types[field.Type]);
        var storage = new CsMember(new CsThis(), field.Declaration.Name);
        var signature = new CsSignature(owner, representation.Transfers[field.Declaration], type, false, []);
        return new CsMethod(Accessibility.Internal, signature, [], null, new CsBlock([new CsReturn(storage)]), Getter: true);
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

    private static CsMethod PropertyMethod(CsMethod getter, AccessorLayout shape, CsMethod? implementation = null)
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
        CsBlock? setter = null;
        ImmutableArray<CsLocal> inputs = [];
        if(!getter.Bodyless && shape.Setter is { } target)
        {
            if(implementation is not null && !shape.SetterHelper)
            {
                setter = implementation.Body;
                inputs = implementation.Parameters;
            }
            else
            {
                var value = new CsVariable(new CsLocal("value", signature.Result!, false));
                CsStatement write = target.Accessor is { SetterHelper: false } property
                    ? new CsAssign(property.Indexed ? new CsElement(receiver, arguments[0]) : new CsMember(receiver, property.Name), value)
                    : new CsEvaluate(new CsCall(new CsMember(receiver, implementation?.Signature.Name ?? target.Name), [.. arguments, value]));
                setter = new CsBlock([write]);
            }
        }

        return getter with
        {
            Access = shape.Access,
            Signature = signature with { Name = shape.Name, Attributes = shape.Attributes },
            Getter = true,
            SetterParameters = inputs,
            Setter = setter,
            Accessors = shape,
        };
    }
}