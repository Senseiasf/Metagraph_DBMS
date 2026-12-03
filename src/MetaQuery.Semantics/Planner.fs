namespace MetaQuery.Semantics

open MetaQuery.Core

[<RequireQualifiedAccess>]
module Planner =
    let plan (query: ValidatedQuery) : LogicalPlan =
        let variable, elementType =
            match query.Ast.Clauses with
            | [ ForClause(variable, RootElements(elementType, _), _) ] -> variable, elementType
            | _ -> invalidArg (nameof query) "Expected a validated query with a single elements source."

        let projection, _ = query.Ast.Return

        [
            PlanOperator.Source(variable, elementType)
            match query.Ast.Where with
            | Some predicate -> PlanOperator.Filter predicate
            | None -> ()
            PlanOperator.Project projection
        ]
