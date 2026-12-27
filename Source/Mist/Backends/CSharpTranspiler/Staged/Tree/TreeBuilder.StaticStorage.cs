using System.Collections.Immutable;
using Mist.Backends.Contracts;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Storage;
using Mist.ProgramModel.Model.Enums;

namespace Mist.Backends.CSharpTranspiler.Staged.Tree;

internal sealed partial class TreeBuilder
{
    private readonly List<CsFile> stores = [];

    private static CsNamed StoreType(CsNamed owner)
    {
        return new CsNamed(owner.Namespace, $"{owner.Name}__Storage");
    }

    private static CsMember Stored(CsNamed owner, string field, IEnumerable<CsExpression> keys)
    {
        var lookup = new CsMember(new CsTypeName(StoreType(owner)), "ForClosing");
        return new CsMember(new CsCall(lookup, [.. keys]), $"value_{field}");
    }

    private CsFile StoreFile(ClosedType type)
    {
        var name = StoreType((CsNamed)representation.Types[type.Type]);
        var domains = ValueClosings.Fields(type.Type).Select(field => representation.Types[field.Type]).ToImmutableArray();
        if(domains.Length > 7)
        {
            throw new UnsupportedConstructException("static storage with more than seven value arguments");
        }

        var key = new CsConstructed(new CsNamed("System", "ValueTuple"), domains);
        var lazy = new CsConstructed(new CsNamed("System", "Lazy"), [name]);
        var map = new CsConstructed(new CsNamed("System.Collections.Concurrent", "ConcurrentDictionary"), [key, lazy]);
        var cache = new CsField(Accessibility.Private, true, true, map, "closings", new CsNew(map, []));
        var fields = new List<CsField> { cache };
        var init = new CsSignature(name, name.Name, null, false, domains);
        var parameters = Parameters(init);
        var arguments = parameters.Select(local => (CsExpression)new CsVariable(local)).ToImmutableArray();
        var body = new List<CsStatement>();
        foreach(var field in type.Fields.Where(field => field.Declaration.Modifiers.IsStatic))
        {
            var member = field.Declaration;
            var storage = $"value_{member.Name}";
            fields.Add(new CsField(Accessibility.Internal, false, member.Modifiers.IsReadonly, representation.Types[field.Type],
                storage, EnumInitializer(field.Type)));
            if(field.Initializer is { } initializer)
            {
                var value = new CsCall(Target(initializer, null), arguments);
                body.Add(new CsAssign(new CsMember(new CsThis(), storage), value));
            }
        }

        var constructor = new CsMethod(Accessibility.Private, init, parameters, null, new CsBlock([.. body]));
        var lookup = new CsSignature(name, "ForClosing", name, true, domains);
        var create = new CsLambda([], new CsBlock([new CsReturn(new CsNew(name, arguments))]), false);
        var factory = new CsLambda([new CsLocal("key", key, false)], new CsBlock([new CsReturn(new CsNew(lazy, [create]))]), false);
        var dictionary = new CsMember(new CsTypeName(name), cache.Name);
        var entry = new CsCall(new CsMember(dictionary, "GetOrAdd"), [new CsNew(key, arguments), factory]);
        var method = new CsMethod(Accessibility.Internal, lookup, parameters, null, new CsBlock([new CsReturn(new CsMember(entry, "Value"))]));
        return new CsFile(DeclarationOrigin.SupportFile, new CsDeclaration(name, Accessibility.Internal, CsKind.Class, false, true,
            [], [.. fields], [constructor, method]));
    }
}