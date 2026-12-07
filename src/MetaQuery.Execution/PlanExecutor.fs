namespace MetaQuery.Execution

open System
open System.Collections.Generic
open System.Threading
open System.Threading.Tasks
open MetaQuery.Core

[<RequireQualifiedAccess>]
type ExecutionError =
    | Diagnostic of Diagnostic
    | Storage of StorageError

exception private ExecutionFailure of ExecutionError

[<RequireQualifiedAccess>]
module PlanExecutor =
    let private fail code span message =
        raise (ExecutionFailure(ExecutionError.Diagnostic(ExpressionEvaluator.diagnostic code span message)))

    let private unwrap =
        function
        | Ok value -> value
        | Error diagnostic -> raise (ExecutionFailure(ExecutionError.Diagnostic diagnostic))

    let private read (ct: CancellationToken) (request: StorageResult<'T>) =
        task {
            let! result = request.WaitAsync(ct)
            ct.ThrowIfCancellationRequested()

            match result with
            | Ok rows -> return rows
            | Error(LimitExceeded("MaxDescendantDepth", _)) ->
                return fail DiagnosticCodes.MQ404 None "MaxDescendantDepth exceeded."
            | Error error -> return raise (ExecutionFailure(ExecutionError.Storage error))
        }

    let private filter check predicate rows =
        List.filter
            (fun env ->
                check ()

                match ExpressionEvaluator.evaluate env predicate |> unwrap with
                | Binding.Scalar(BooleanValue value) -> value
                | _ -> fail DiagnosticCodes.MQ400 (Some(Expression.span predicate)) "Filter requires a boolean.")
            rows

    let private sort check (criteria: OrderItem list) rows =
        let criteria = List.toArray criteria
        let samples = Array.create criteria.Length NullValue

        let keyed =
            rows
            |> List.mapi (fun index env ->
                check ()

                let keys =
                    criteria
                    |> Array.mapi (fun i item ->
                        let value =
                            match ExpressionEvaluator.evaluate env item.Expression |> unwrap with
                            | Binding.Scalar value -> value
                            | _ -> fail DiagnosticCodes.MQ400 (Some item.Span) "Expected a scalar sort key."

                        match ValueOps.tryCompare samples[i] value with
                        | Error _ -> fail DiagnosticCodes.MQ400 (Some item.Span) "Incompatible sort keys."
                        | Ok _ when samples[i] = NullValue -> samples[i] <- value
                        | Ok _ -> ()

                        value)

                index, env, keys)
            |> List.toArray

        let rec order i (a: PropertyValue array) (b: PropertyValue array) =
            if i = criteria.Length then
                0
            else
                let left, right = if criteria[i].Descending then b[i], a[i] else a[i], b[i]

                match ValueOps.tryCompare left right with
                | Ok 0 -> order (i + 1) a b
                | Ok comparison -> comparison
                | Error _ -> invalidOp "Sort keys were checked before comparison."

        // The input index breaks ties even when the underlying sort is unstable.
        Array.sortInPlaceWith
            (fun (first, _, a) (second, _, b) ->
                match order 0 a b with
                | 0 -> compare first second
                | comparison -> comparison)
            keyed

        check ()
        keyed |> Array.map (fun (_, env, _) -> env) |> Array.toList

    let private aggregate check rows name argument span =
        let invalid () =
            fail DiagnosticCodes.MQ402 (Some span) $"Invalid argument to {name}."

        let initial =
            if name = "count" || name = "sum" then
                IntegerValue 0L
            else
                NullValue

        (initial, rows)
        ||> List.fold (fun state env ->
            check ()

            let operand =
                match argument with
                | Variable(variable, _) ->
                    match Environment.tryFind variable env with
                    | Some(Binding.Element _) when name = "count" -> BooleanValue true
                    | Some(Binding.Element _) -> invalid ()
                    | _ ->
                        match ExpressionEvaluator.evaluateValue env argument |> unwrap with
                        | Scalar value -> value
                        | Object _ -> invalid ()
                | _ ->
                    match ExpressionEvaluator.evaluateValue env argument |> unwrap with
                    | Scalar value -> value
                    | Object _ when name = "count" -> BooleanValue true
                    | Object _ -> invalid ()

            match name, state, operand with
            | "count", _, NullValue -> state
            | "count", IntegerValue count, _ -> IntegerValue(count + 1L)
            | "sum", _, value ->
                match ValueOps.tryArithmetic ArithmeticOperation.Add state value with
                | Ok total -> total
                | Error _ -> invalid ()
            | ("min" | "max"), _, (IntegerValue _ | DecimalValue _ | StringValue _ | DateTimeValue _) ->
                if state = NullValue then
                    operand
                else
                    match ValueOps.tryCompare operand state with
                    | Ok comparison when (name = "min" && comparison < 0) || (name = "max" && comparison > 0) ->
                        operand
                    | Ok _ -> state
                    | Error _ -> invalid ()
            | _ -> invalid ())

    let private aggregateExpression check rows =
        // The scalar evaluator also handles expressions that consume aggregate results.
        let rec resolve expression =
            check ()

            match expression with
            | FunctionCall(FunctionName("count" | "sum" | "min" | "max" as name), [ argument ], span) ->
                Literal(aggregate check rows name argument span, span)
            | FunctionCall(name, args, span) -> FunctionCall(name, List.map resolve args, span)
            | Binary(op, left, right, span) -> Binary(op, resolve left, resolve right, span)
            | Unary(op, operand, span) -> Unary(op, resolve operand, span)
            | Property(target, name, span) -> Property(resolve target, name, span)
            | ObjectLiteral(fields, span) ->
                ObjectLiteral(List.map (fun (name, expr) -> name, resolve expr) fields, span)
            | Literal _
            | Variable _ -> expression

        resolve

    let private projectionFields =
        function
        | ValueProjection expression -> [ ColumnName "value", expression ]
        | ObjectProjection fields -> fields |> List.map (fun (PropertyName name, expr) -> ColumnName name, expr)

    let private project check expressions env =
        expressions
        |> List.map (fun expr ->
            check ()
            ExpressionEvaluator.evaluateValue env expr |> unwrap)

    let execute
        (repository: IGraphRepository)
        (limits: Limits)
        (parameters: Map<VariableName, PropertyValue>)
        (plan: LogicalPlan)
        (ct: CancellationToken)
        : Task<Result<QueryResult, ExecutionError>> =
        task {
            let check () = ct.ThrowIfCancellationRequested()
            let page = PageLimit limits.MaxSourceRows

            let checkSource count =
                if count > limits.MaxSourceRows then
                    fail DiagnosticCodes.MQ403 None "MaxSourceRows exceeded."

            let bindElement (output: ResizeArray<_>) variable env (element: Element) =
                check ()
                checkSource (output.Count + 1)
                output.Add(Environment.bind variable (Binding.Element element) env)

            let initial =
                parameters
                |> Map.fold (fun env name value -> Environment.bind name (Binding.Scalar value) env) Environment.empty

            let expand rows variable origin axis name =
                task {
                    let output = ResizeArray<_>()

                    for batch in List.chunkBySize limits.NavigationBatchSize rows do
                        check ()

                        let inputs =
                            batch
                            |> List.map (fun env ->
                                match Environment.tryFind origin env with
                                | Some(Binding.Element element) -> env, element.Id
                                | _ -> fail DiagnosticCodes.MQ400 None "Navigation requires an element variable.")

                        let ids = inputs |> List.map snd |> List.distinct |> List.toArray

                        match axis with
                        | Axis.Children ->
                            let! children =
                                read ct (repository.GetChildren(ids, Option.map ElementType name, page, ct))

                            checkSource children.Count

                            let byParent = children |> Seq.groupBy _.ParentId |> Map.ofSeq

                            for env, id in inputs do
                                match Map.tryFind (Some id) byParent with
                                | Some elements ->
                                    for element in elements do
                                        bindElement output variable env element
                                | None -> ()
                        | Axis.Descendants ->
                            let byRoot = Dictionary<ElementId, IReadOnlyList<Element>>()

                            for env, id in inputs do
                                if not (byRoot.ContainsKey id) then
                                    let! descendants =
                                        read
                                            ct
                                            (repository.GetDescendants(
                                                id,
                                                Option.map ElementType name,
                                                limits.MaxDescendantDepth,
                                                page,
                                                ct
                                            ))

                                    checkSource descendants.Count
                                    byRoot.Add(id, descendants)

                                for element in byRoot[id] do
                                    bindElement output variable env element
                        | Axis.Outgoing
                        | Axis.Incoming
                        | Axis.AnyDirection ->
                            let direction =
                                match axis with
                                | Axis.Outgoing -> Outgoing
                                | Axis.Incoming -> Incoming
                                | _ -> AnyDirection

                            let! relations =
                                read
                                    ct
                                    (repository.GetRelations(ids, Option.map RelationType name, direction, page, ct))

                            checkSource relations.Count
                            let origins = Set.ofArray ids

                            let byOrigin =
                                relations
                                |> Seq.collect (fun relation ->
                                    check ()

                                    seq {
                                        if direction <> Incoming && Set.contains relation.From origins then
                                            yield relation.From, relation.To

                                        if
                                            direction <> Outgoing
                                            && Set.contains relation.To origins
                                            && (relation.From <> relation.To || direction = Incoming)
                                        then
                                            yield relation.To, relation.From
                                    })
                                |> Seq.groupBy fst
                                |> Seq.map (fun (id, links) -> id, Seq.map snd links)
                                |> Map.ofSeq

                            let targets = byOrigin |> Map.values |> Seq.concat |> Seq.distinct |> Seq.toArray

                            if targets.Length > 0 then
                                let! elements = read ct (repository.GetElementsByIds(targets, ct))
                                let byId = elements |> Seq.map (fun element -> element.Id, element) |> Map.ofSeq

                                for env, id in inputs do
                                    for target in Map.tryFind id byOrigin |> Option.defaultValue Seq.empty do
                                        check ()

                                        match Map.tryFind target byId with
                                        | Some element -> bindElement output variable env element
                                        | None -> ()

                    return List.ofSeq output
                }

            try
                check ()
                let mutable tuples = [ initial ]
                let mutable result = None

                for operator in plan do
                    check ()

                    match operator with
                    | PlanOperator.Source(variable, kind) ->
                        if not (List.isEmpty tuples) then
                            let! elements = read ct (repository.GetElementsByType(kind, page, ct))
                            checkSource elements.Count
                            let output = ResizeArray<_>()

                            for env in tuples do
                                for element in elements do
                                    bindElement output variable env element

                            tuples <- List.ofSeq output
                    | PlanOperator.Expand(variable, origin, axis, name) ->
                        let! expanded = expand tuples variable origin axis name
                        tuples <- expanded
                    | PlanOperator.Compute(variable, expression) ->
                        tuples <-
                            tuples
                            |> List.map (fun env ->
                                check ()
                                Environment.bind variable (ExpressionEvaluator.evaluate env expression |> unwrap) env)
                    | PlanOperator.Filter predicate -> tuples <- filter check predicate tuples
                    | PlanOperator.Sort criteria -> tuples <- sort check criteria tuples
                    | PlanOperator.Project projection ->
                        let columns, expressions = projectionFields projection |> List.unzip

                        result <-
                            Some
                                {
                                    Columns = columns
                                    Rows = List.map (project check expressions) tuples
                                }
                    | PlanOperator.Aggregate projection ->
                        let columns, expressions = projectionFields projection |> List.unzip
                        let resolved = List.map (aggregateExpression check tuples) expressions

                        result <-
                            Some
                                {
                                    Columns = columns
                                    Rows = [ project check resolved initial ]
                                }
                    | PlanOperator.Offset count ->
                        result <-
                            result
                            |> Option.map (fun table ->
                                { table with
                                    Rows = List.skip (min count table.Rows.Length) table.Rows
                                })
                    | PlanOperator.Limit count ->
                        result <-
                            result
                            |> Option.map (fun table ->
                                { table with
                                    Rows = List.truncate count table.Rows
                                })

                check ()

                match result with
                | Some table when table.Rows.Length > limits.MaxRows ->
                    return fail DiagnosticCodes.MQ403 None "MaxRows exceeded."
                | Some table -> return Ok table
                | None -> return fail DiagnosticCodes.MQ400 None "Plan has no projection."
            with
            | ExecutionFailure error -> return Error error
            | :? OperationCanceledException when ct.IsCancellationRequested ->
                return
                    Error(
                        ExecutionError.Diagnostic(
                            ExpressionEvaluator.diagnostic DiagnosticCodes.MQ406 None "Execution cancelled."
                        )
                    )
        }
