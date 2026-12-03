namespace MetaQuery.Execution

open System
open System.Threading
open System.Threading.Tasks
open MetaQuery.Core

[<RequireQualifiedAccess>]
type ExecutionError =
    | Diagnostic of Diagnostic
    | Storage of StorageError

[<RequireQualifiedAccess>]
module PlanExecutor =
    let private diagnostic code message =
        ExecutionError.Diagnostic(ExpressionEvaluator.diagnostic code None message)

    let private project ct env expressions =
        let rec collect values =
            function
            | [] -> Ok(List.rev values)
            | expression :: rest ->
                match ExpressionEvaluator.evaluateValue env expression with
                | Ok value -> collect (value :: values) rest
                | Error error -> Error(ExecutionError.Diagnostic error)

        (ct: CancellationToken).ThrowIfCancellationRequested()
        collect [] expressions

    let private filter env =
        function
        | None -> Ok true
        | Some predicate ->
            match ExpressionEvaluator.evaluate env predicate with
            | Ok(Binding.Scalar(BooleanValue includeRow)) -> Ok includeRow
            | Ok _ ->
                Error(
                    ExecutionError.Diagnostic(
                        ExpressionEvaluator.diagnostic
                            DiagnosticCodes.MQ400
                            (Some(Expression.span predicate))
                            "Filter requires a boolean."
                    )
                )
            | Error error -> Error(ExecutionError.Diagnostic error)

    let execute
        (repository: IGraphRepository)
        (limits: Limits)
        (parameters: Map<VariableName, PropertyValue>)
        (plan: LogicalPlan)
        (cancellationToken: CancellationToken)
        : Task<Result<QueryResult, ExecutionError>> =
        task {
            let ct = cancellationToken

            let run variable elementType predicate projection =
                task {
                    let columns, expressions =
                        match projection with
                        | ValueProjection expression -> [ ColumnName "value" ], [ expression ]
                        | ObjectProjection fields ->
                            fields
                            |> List.map (fun (PropertyName name, expression) -> ColumnName name, expression)
                            |> List.unzip

                    let initial =
                        parameters
                        |> Map.fold
                            (fun env name value -> Environment.bind name (Binding.Scalar value) env)
                            Environment.empty

                    let! source =
                        repository.GetElementsByType(elementType, PageLimit limits.MaxSourceRows, ct).WaitAsync(ct)

                    match source with
                    | Error error -> return Error(ExecutionError.Storage error)
                    | Ok elements ->
                        use input = elements.GetEnumerator()
                        let rows = ResizeArray<Row>()
                        let mutable failure = None

                        while Option.isNone failure && input.MoveNext() do
                            ct.ThrowIfCancellationRequested()
                            let env = Environment.bind variable (Binding.Element input.Current) initial

                            match filter env predicate with
                            | Error error -> failure <- Some error
                            | Ok false -> ()
                            | Ok true when rows.Count >= limits.MaxRows ->
                                failure <- Some(diagnostic DiagnosticCodes.MQ403 "MaxRows exceeded.")
                            | Ok true ->
                                match project ct env expressions with
                                | Ok row -> rows.Add row
                                | Error error -> failure <- Some error

                        ct.ThrowIfCancellationRequested()

                        match failure with
                        | Some error -> return Error error
                        | None ->
                            return
                                Ok
                                    {
                                        Columns = columns
                                        Rows = List.ofSeq rows
                                    }
                }

            try
                ct.ThrowIfCancellationRequested()

                match plan with
                | [ PlanOperator.Source(variable, elementType); PlanOperator.Project projection ] ->
                    return! run variable elementType None projection
                | [ PlanOperator.Source(variable, elementType)
                    PlanOperator.Filter predicate
                    PlanOperator.Project projection ] -> return! run variable elementType (Some predicate) projection
                | _ -> return Error(diagnostic DiagnosticCodes.MQ400 "Unsupported plan in the basic executor.")
            with :? OperationCanceledException when ct.IsCancellationRequested ->
                return Error(diagnostic DiagnosticCodes.MQ406 "Execution cancelled.")
        }
