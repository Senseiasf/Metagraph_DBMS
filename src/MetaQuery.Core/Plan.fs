namespace MetaQuery.Core

[<RequireQualifiedAccess>]
type VariableKind =
    | ElementVar
    | ScalarVar

type ValidatedQuery =
    {
        Ast: QueryAst
        VariableKinds: Map<VariableName, VariableKind>
        IsAggregate: bool
    }

[<RequireQualifiedAccess>]
type PlanOperator =
    | Source of variable: VariableName * elementType: ElementType
    | Expand of variable: VariableName * origin: VariableName * axis: Axis * name: string option
    | Compute of variable: VariableName * expression: Expression
    | Filter of predicate: Expression
    | Sort of OrderItem list
    | Aggregate of Projection
    | Project of Projection
    | Offset of int
    | Limit of int

type LogicalPlan = PlanOperator list
