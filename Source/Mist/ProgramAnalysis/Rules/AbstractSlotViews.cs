using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class AbstractSlotViews(AnalysisContext context)
{
    private readonly Lazy<AbstractArgumentValues> values = new(() => new AbstractArgumentValues(context.Nodes));
    private readonly HashSet<(SyntaxNode At, MistDiagnostic Descriptor, string Type)> reported = [];

    public void Check(Method slot, ConformanceAnswers.MethodAnswer answer, SyntaxNode at)
    {
        var member = answer.Member;
        var interner = context.Model.TypeInterner;
        foreach(var (declared, supplied) in slot.ParametersList.Zip(member.ParametersList))
        {
            _ = CheckSignature(declared.Type, supplied.Type, answer.Target, member.Name, at);
        }

        if(!CheckSignature(slot.ReturnType, member.ReturnType, answer.Target, member.Name, at)
            && !member.Modifiers.IsRef && IsDirectView(member.ReturnType)
            && NominalReturn(slot, answer, interner) is { } target)
        {
            CheckReturns(member, at, target);
        }
    }

    public bool CheckSignature(IMistType declared, IMistType supplied, TypeSubstitution target, string member, SyntaxNode at, bool includeDirectView = false)
    {
        if(SignatureMismatch(declared, supplied, target, context.Model.TypeInterner, includeDirectView) is not { } mismatch)
        {
            return false;
        }

        Report(ProgramAnalysisDiagnostics.AbstractSignatureViewMismatch, member, at, mismatch, []);
        return true;
    }

    internal static IMistType? SignatureMismatch(IMistType declared, IMistType supplied, TypeSubstitution target, TypeInterner? interner, bool includeDirectView = false)
    {
        var elements = Elements(supplied);
        var direct = includeDirectView && IsDirectView(supplied);
        if(elements.Count == 0 && !direct)
        {
            return null;
        }

        var closed = target.Apply(declared, interner);
        return (direct && AbstractCallTypes.RequiresNominalConstruction(declared, closed))
            || ElementsMismatch(declared, elements, Elements(closed)) ? closed : null;
    }

    internal static bool CompositeArgumentMismatch(IMistType declared, IMistType supplied, IMistType closed, bool requiresIdentity)
    {
        declared = Ancestry.Unwrap(declared);
        supplied = Ancestry.Unwrap(supplied);
        closed = Ancestry.Unwrap(closed);
        if(OptionalUnion.InnerType(closed) is { } inner)
        {
            return CompositeArgumentMismatch(OptionalUnion.InnerType(declared) ?? declared,
                OptionalUnion.InnerType(supplied) ?? supplied, inner, requiresIdentity);
        }

        if(supplied is not IFunctionType from || closed is not IFunctionType to)
        {
            return ElementsMismatch(declared, Elements(supplied), Elements(closed));
        }

        var open = declared as IFunctionType;
        if(NominalMismatch(open?.ReturnType ?? declared, from.ReturnType, to.ReturnType))
        {
            return true;
        }

        for(var i = 0; i < from.ParameterTypes.Count && i < to.ParameterTypes.Count; i++)
        {
            var input = from.ParameterTypes[i];
            var target = to.ParameterTypes[i];
            if(NominalMismatch(open?.ParameterTypes.ElementAtOrDefault(i) ?? declared, input, target)
                && (requiresIdentity || !AcceptsNominalReference(input, target)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool AcceptsNominalReference(IMistType supplied, IMistType closed)
    {
        supplied = Ancestry.Unwrap(supplied);
        closed = Ancestry.Unwrap(closed);
        supplied = OptionalUnion.InnerType(supplied) ?? supplied;
        closed = OptionalUnion.InnerType(closed) ?? closed;
        return IsDirectView(supplied) && IsDirectView(closed)
            && Ancestry.Unwrap(closed) is ConstructedType { Definition: ClassType };
    }

    internal static bool NominalMismatch(IMistType declared, IMistType supplied, IMistType closed)
    {
        return (IsDirectView(supplied) && IsDirectView(closed)
                && AbstractCallTypes.RequiresNominalConstruction(Ancestry.Unwrap(declared), closed))
            || ElementsMismatch(declared, Elements(supplied), Elements(closed));
    }

    private static bool ElementsMismatch(IMistType declared, IReadOnlyList<IMistType> supplied, IReadOnlyList<IMistType> closed)
    {
        var open = Elements(declared);
        for(var i = 0; i < supplied.Count && i < closed.Count; i++)
        {
            var origin = i < open.Count ? open[i] : declared;
            if(NominalMismatch(origin, supplied[i], closed[i]))
            {
                return true;
            }
        }

        return false;
    }

    private static IReadOnlyList<IMistType> Elements(IMistType type)
    {
        return Ancestry.Unwrap(type) switch
        {
            UnionType optional when OptionalUnion.InnerType(optional) is { } inner => [inner],
            ITupleType tuple => tuple.ElementTypes,
            IFunctionType function => [.. function.ParameterTypes, function.ReturnType],
            ConstructedType { TypeArguments: [var element, _] } array when IsArray(array) => [element],
            ConstructedType task when TaskResult.Of(task) is { } result => [result],
            _ => [],
        };
    }

    private static bool IsDirectView(IMistType type)
    {
        return Ancestry.Unwrap(type) is ConstructedType construction && !IsArray(construction) && !TaskResult.IsTask(construction)
            && AbstractCallTypes.IsConstructedView(construction);
    }

    private static bool IsArray(ConstructedType type)
    {
        return type.Definition.FullyQualifiedName == WellKnownTypes.Array.FullyQualifiedName;
    }

    private static IMistType? NominalReturn(Method slot, ConformanceAnswers.MethodAnswer answer, TypeInterner interner)
    {
        var declared = slot.ReturnType;
        var closed = answer.Target.Apply(declared, interner);
        return AbstractCallTypes.RequiresNominalConstruction(declared, closed)
            && IsDirectView(answer.Source.Apply(answer.Member.ReturnType, interner)) ? closed : null;
    }

    private void CheckReturns(Method member, SyntaxNode at, IMistType target)
    {
        if((member.SourceDeclaration ?? member).Body is not { } body)
        {
            Report(ProgramAnalysisDiagnostics.AbstractReturnNeedsExactType, member.Name, at, target, []);
            return;
        }

        foreach(var returned in BodyWalker.Returns(body))
        {
            if(returned.Value is { } value && !values.Value.ProvesExact(value, target))
            {
                Report(ProgramAnalysisDiagnostics.AbstractReturnNeedsExactType, member.Name, value.Node, target, [value]);
            }
        }
    }

    private void Report(MistDiagnostic descriptor, string member, SyntaxNode at, IMistType target, IReadOnlyList<Expression> about)
    {
        if(reported.Add((at, descriptor, target.FullyQualifiedName)))
        {
            context.Report(descriptor, at, about, new NameValue(member), DiagnosticSnapshot.Type(target));
        }
    }
}