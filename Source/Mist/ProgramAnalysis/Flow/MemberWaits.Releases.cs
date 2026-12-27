using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

internal sealed partial class MemberWaits
{
    private void End(Node node, IMistType type)
    {
        type = OwnedTypes.Unwrapped(type);
        if(EndedValues.Owes(flowGraphs, type))
        {
            node.Needs(Require(WaitMember.Release(type)));
        }
    }

    private void Release(WaitMember member, Node node)
    {
        var type = member.Receiver!;
        if(TaskResult.Of(type) is { } result)
        {
            seeds.Enqueue(node);
            End(node, result);
        }
        else if(UnionMembers.Of(type) is { } alternatives)
        {
            foreach(var alternative in alternatives)
            {
                End(node, alternative);
            }
        }
        else if(FlowContent.DropOf(type) is { } drop)
        {
            var target = new WaitMember(drop, type, member.Closing);
            node.Needs(Require(target));
            End(node, member.Closing.Apply(drop.ReturnType, null));
        }
        else if(OwnedTypes.DroppableArrayElement(type, flowGraphs.Clones) is { } element)
        {
            End(node, element);
        }
        else if(member.Declaration is ConcreteType owner)
        {
            foreach(var layer in InstanceStorage.Layout(owner))
            {
                var closing = Ancestry.SubstitutionTo(type, layer, null) ?? member.Closing;
                foreach(var slot in InstanceStorage.Of(layer))
                {
                    End(node, closing.Apply(slot.Type, null));
                }
            }
        }
    }

    private void Entry(Node node, WaitMember member, Method method, LifetimePlan plan)
    {
        if(OwnedReceivers.Of(flowGraphs, method) is { } self && plan.ReleaseOf(self.Owner) != LifetimeRelease.None)
        {
            End(node, member.Receiver ?? member.Closing.Apply(self.Type, null));
        }

        foreach(var parameter in method.ParametersList)
        {
            if(plan.ReleaseOf(parameter) != LifetimeRelease.None)
            {
                End(node, member.Closing.Apply(parameter.Type, null));
            }
        }

        if(method is { Modifiers.IsStatic: false, DeclaringType: ConcreteType owner }
            and (Constructor or { Name: "Drop", ParametersList.Count: 0 }))
        {
            foreach(var slot in InstanceStorage.Of(owner))
            {
                if(method is Constructor constructor
                    ? constructor.ChainKind == ConstructorChainKind.This || slot.Initializer is not null
                    : !plan.Covers(slot.Member) || plan.ReleaseOf(slot.Member) != LifetimeRelease.None)
                {
                    End(node, member.Closing.Apply(slot.Type, null));
                }
            }
        }
    }

    private void Exits(Node node, WaitMember member, FlowStep step, LifetimePlan plan)
    {
        void end(IMistType type)
        {
            End(node, member.Closing.Apply(type, null));
        }

        switch(step)
        {
            case { Kind: FlowStepKind.Run, Node: WithBlockStatement scope }:
                var installed = member.Closing.Apply(scope.KeyType, null);
                if(BodyLifetimes.Installation(flowGraphs, scope, installed, plan, flowGraphs.SynthesizesDrop).Release != LifetimeRelease.None)
                {
                    node.Needs(Require(WaitMember.Release(installed)));
                }

                break;
            case { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement local }:
                if(plan.ReleaseOf(local) != LifetimeRelease.None ||
                    (!local.Local.IsRef && TaskResult.IsTask(member.Closing.Apply(local.Local.Type, null))
                        && plan.TaskOf(local.Local) is not (HeldTask.Read or HeldTask.Watched or HeldTask.HandedOn)
                        && plan.Narrowed(local.Local, LifetimeRelease.AtExit) != LifetimeRelease.None))
                {
                    end(local.Local.Type);
                }

                foreach(var loan in LentValues.LoanedBy(flowGraphs, local, plan.Tiers))
                {
                    end(loan.Type);
                }

                break;
            case { Kind: FlowStepKind.Introduce or FlowStepKind.Bind, Variable: { } variable } when plan.ReleaseOf(variable) != LifetimeRelease.None:
                end(variable.Type);
                break;
            case { Kind: FlowStepKind.End, Node: ExpressionStatement statement }:
                foreach(var pending in EndedValues.AwaitedAtExit(flowGraphs, statement.Expression))
                {
                    end(pending.Type);
                }

                break;
            case { Kind: FlowStepKind.Evaluate, Node: Expression value }:
                if(plan.HoldsOperand(value) || plan.EndsAtStatement(value))
                {
                    end(value.Type);
                }

                if(value is AssignmentExpression assignment)
                {
                    var built = member.Declaration is Constructor && assignment.Target is
                        FieldReferenceExpression { Through: null, Field.Modifiers.IsStatic: false }
                        or PropertyReferenceExpression { Through: null, Property.Modifiers.IsStatic: false }
                        or MemberAccessExpression { Receiver: ThisExpression, Member: FieldResult or PropertyResult };
                    if(built || (plan.Replaces(assignment, out _) && plan.ConstructionBefore(assignment) != ConstructionFact.Empty))
                    {
                        end(assignment.Target.Type);
                    }
                }

                foreach(var fresh in FreshReceivers.At(flowGraphs, value))
                {
                    end(fresh.Type);
                }

                foreach(var (loan, _) in LentValues.Of(flowGraphs, value))
                {
                    end(loan.Type);
                }

                break;
        }
    }
}