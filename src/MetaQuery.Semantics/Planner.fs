namespace MetaQuery.Semantics

open MetaQuery.Core

[<RequireQualifiedAccess>]
module Planner =
    let plan (query: ValidatedQuery) : LogicalPlan =
        let ast = query.Ast
        let projection, _ = ast.Return

        [
            for clause in ast.Clauses do
                match clause with
                | ForClause(variable, RootElements(elementType, _), _) ->
                    // Each independent source binds its elements to every incoming tuple.
                    PlanOperator.Source(variable, elementType)
                | ForClause(variable, Step(origin, axis, name, _), _) ->
                    PlanOperator.Expand(variable, origin, axis, name)
                | LetClause(variable, expression, _) -> PlanOperator.Compute(variable, expression)

            match ast.Where with
            | Some predicate -> PlanOperator.Filter predicate
            | None -> ()

            match ast.OrderBy with
            | [] -> ()
            | items -> PlanOperator.Sort items

            if query.IsAggregate then
                PlanOperator.Aggregate projection
            else
                PlanOperator.Project projection

            match ast.Offset with
            | Some(offset, _) -> PlanOperator.Offset offset
            | None -> ()

            match ast.Limit with
            | Some(limit, _) -> PlanOperator.Limit limit
            | None -> ()
        ]
