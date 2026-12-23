using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The extension methods a use hands an absent value at a value type or a union. Such a method stays one C# generic whose
/// <c>T?</c> parameter is spelled <c>T</c>, which holds no absence at an <c>int</c>, so it needs a copy per closing. A use
/// that hands it a value, or closes it at a reference, does not ask for one.
/// </summary>
internal sealed class AbsentArguments
{
    private readonly ILookup<Method, IReadOnlyList<IMistType>> uses;
    private readonly IReadOnlyCollection<ConstructedType> constructions;
    private readonly List<(Method Method, IMistType Closing, bool IsVoid)> handed = [];

    public AbsentArguments(ProgramModelClass model, ILookup<Method, IReadOnlyList<IMistType>> uses, Func<UnionType, bool> isErased)
    {
        this.uses = uses;
        constructions = [.. model.TypeInterner.ConstructedTypes];
        var optional = SourceTypes.ExtensionsOf(model).SelectMany(block => block.MethodsList)
            .Select(method => (Method: method, Slots: method.ParametersList.ConvertAll(parameter =>
                parameter.Type is UnionType union && isErased(union) && OptionalUnion.InnerType(union) is TypeParameter inner
                    ? method.TypeParametersList.FindIndex(own => ReferenceEquals(own, inner)) : -1)))
            .Where(entry => uses[entry.Method].Any(closing => entry.Slots.Exists(slot => slot >= 0 && !TypeNameEmitter.IsReferenceKind(closing[slot]))))
            .ToDictionary<(Method Method, List<int> Slots), Method, List<int>>(entry => entry.Method, entry => entry.Slots, ReferenceEqualityComparer.Instance);
        if(optional.Count == 0)
        {
            return;
        }

        foreach(var node in SourceBodies.Of(model).SelectMany(root => BodyWalker.DescendantsAndSelf(root.Root)))
        {
            switch(node)
            {
                case InvocationExpression { Method: { } called } call when Slots(called) is var (method, slots):
                    var closing = call.Receiver switch
                    {
                        MemberAccessExpression access => access.TypeArguments,
                        MethodReferenceExpression reference => reference.TypeArguments,
                        _ => null,
                    };
                    for(var i = 0; closing is not null && i < call.Arguments.Count; i++)
                    {
                        var argument = call.Arguments[i];
                        var isVoid = argument is VoidLiteralExpression;
                        if(slots[ValuePack.SlotOf(method.ParametersList, call.Arguments.Count, i)] is var slot and >= 0 && (isVoid || OptionalUnion.ContainsVoid(argument.Type)))
                        {
                            handed.Add((method, closing[slot], isVoid));
                        }
                    }

                    break;

                case FunctionReferenceExpression group when Slots(group.Method) is var (method, slots):
                    handed.AddRange(slots.Where(slot => slot >= 0).Select(slot => (method, group.TypeArguments[slot], false)));
                    break;
            }
        }

        (Method Method, List<int> Slots)? Slots(Method method)
        {
            var declared = method.SourceDeclaration ?? method;
            return optional.TryGetValue(declared, out var slots) ? (declared, slots) : null;
        }
    }

    public bool Require(HashSet<Method> methods, HashSet<MemberType> types)
    {
        var before = methods.Count;
        methods.UnionWith(handed.Where(use => !methods.Contains(use.Method) && LosesAbsence(use.Closing, use.IsVoid, methods, types)).Select(use => use.Method).ToList());
        return methods.Count != before;
    }

    private bool LosesAbsence(IMistType closing, bool isVoid, HashSet<Method> methods, HashSet<MemberType> types)
    {
        if(closing is not TypeParameter open || TypeNameEmitter.IsValueKind(open))
        {
            return HoldsNoAbsence(closing);
        }

        var isCopied = open.DeclaringMethod is { } method ? methods.Contains(method) : open.DeclaringType is MemberType type && types.Contains(type);
        return isCopied ? ClosesAtValue(open, []) : isVoid && !TypeNameEmitter.IsReferenceKind(open);
    }

    private bool ClosesAtValue(IMistType closing, HashSet<TypeParameter> seen)
    {
        if(closing is not TypeParameter open)
        {
            return HoldsNoAbsence(closing);
        }

        var closings = open.DeclaringMethod is { } method ? uses[method]
            : constructions.Where(construction => ReferenceEquals(construction.Definition, open.DeclaringType)).Select(construction => construction.TypeArguments);
        return seen.Add(open) && closings.Any(arguments => ClosesAtValue(arguments[open.Ordinal], seen));
    }

    private static bool HoldsNoAbsence(IMistType closing)
    {
        return TypeNameEmitter.IsValueKind(closing) || (BodyEmitter.Unaliased(closing) is UnionType union && !OptionalUnion.ContainsVoid(union));
    }
}