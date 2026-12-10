namespace MetaQuery.Semantics

open System.Collections.Generic
open MetaQuery.Core

[<RequireQualifiedAccess>]
module SemanticValidator =
    let private diagnostic code message span =
        {
            Code = code
            Severity = DiagnosticSeverity.Error
            Message = message
            Span = span
        }

    let private error code message span = diagnostic code message (Some span)

    let private checkFirstSource (query: QueryAst) =
        let invalidSpan =
            match query.Clauses with
            | ForClause(_, RootElements _, _) :: _ -> None
            | ForClause(_, Step(_, _, _, span), _) :: _
            | LetClause(_, _, span) :: _ -> Some span
            | [] -> Some query.Span

        invalidSpan
        |> Option.map (error DiagnosticCodes.MQ200 "The query must start with a for clause over elements(...).")

    let private functionSignature =
        function
        | FunctionName("count" | "sum" | "min" | "max") -> Some(1, true)
        | FunctionName "contains" -> Some(2, false)
        | FunctionName "dateTime" -> Some(1, false)
        | _ -> None

    let private isAggregateCall =
        function
        | FunctionCall(name, _, _) -> functionSignature name |> Option.exists snd
        | _ -> false

    let private expressionChildren =
        function
        | Literal _
        | Variable _ -> []
        | Property(target, _, _)
        | Unary(_, target, _) -> [ target ]
        | Binary(_, left, right, _) -> [ left; right ]
        | FunctionCall(_, arguments, _) -> arguments
        | ObjectLiteral(fields, _) -> List.map snd fields

    // Keep the walk safe even for an AST deeper than the configured maximum.
    let private walkExpressions depth roots =
        seq {
            let pending = Stack<Expression * int * bool>()

            let push nodes depth underAggregate =
                for node in List.rev nodes do
                    pending.Push(node, depth, underAggregate)

            push roots depth false

            while pending.Count > 0 do
                let expression, depth, underAggregate = pending.Pop()
                yield expression, depth, underAggregate
                push (expressionChildren expression) (depth + 1) (underAggregate || isAggregateCall expression)
        }

    let private projectionRoots =
        function
        | ObjectProjection fields -> walkExpressions 2 (List.map snd fields)
        | ValueProjection expression -> walkExpressions 1 [ expression ]

    let private checkDepth maxDepth (query: QueryAst) =
        let roots =
            [
                for clause in query.Clauses do
                    match clause with
                    | LetClause(_, expression, _) -> yield expression
                    | ForClause _ -> ()

                yield! Option.toList query.Where

                for item in query.OrderBy do
                    yield item.Expression
            ]

        let exceedsDepth (expression, depth, _) =
            if depth > maxDepth then
                Some(Expression.span expression)
            else
                None

        let projection, projectionSpan = query.Return

        Seq.tryPick exceedsDepth (walkExpressions 1 roots)
        |> Option.orElseWith (fun () ->
            match projection with
            | ObjectProjection _ when maxDepth < 1 -> Some projectionSpan
            | _ -> Seq.tryPick exceedsDepth (projectionRoots projection))
        |> Option.map (error DiagnosticCodes.MQ203 $"The AST exceeds MaxAstDepth ({maxDepth}).")

    let private checkReference symbols (VariableName name as variable) span =
        match Symbols.tryFind variable symbols with
        | Some _ -> None
        | None -> Some(error DiagnosticCodes.MQ300 $"Unknown variable '${name}'." span)

    let private declare kind (symbols, diagnostics) (VariableName name as variable, span) =
        match Symbols.tryDeclare variable kind symbols with
        | Some updated -> updated, diagnostics
        | None ->
            let duplicate =
                error DiagnosticCodes.MQ301 $"Variable '${name}' is already declared." span

            symbols, duplicate :: diagnostics

    let private checkFunction (FunctionName name as functionName) arguments span =
        match functionSignature functionName with
        | None -> Some(error DiagnosticCodes.MQ302 $"Unknown function '{name}'." span)
        | Some(expected, _) when List.length arguments <> expected ->
            Some(error DiagnosticCodes.MQ303 $"Function '{name}' expects {expected} argument(s)." span)
        | Some _ -> None

    let private checkNavigation symbols (VariableName name as origin) span =
        match Symbols.tryFind origin symbols with
        | Some VariableKind.ElementVar -> None
        | Some VariableKind.ScalarVar ->
            Some(error DiagnosticCodes.MQ304 $"Navigation requires an element variable, but '${name}' is scalar." span)
        | None -> checkReference symbols origin span

    let private checkLiteralBinary operation left right span =
        let isNumericOrNull =
            function
            | IntegerValue _
            | DecimalValue _
            | NullValue -> true
            | _ -> false

        let incompatible =
            match operation with
            | BinaryOperator.Add
            | BinaryOperator.Subtract
            | BinaryOperator.Multiply
            | BinaryOperator.Divide
            | BinaryOperator.Modulo -> not (isNumericOrNull left && isNumericOrNull right)
            | BinaryOperator.Equal
            | BinaryOperator.NotEqual
            | BinaryOperator.Less
            | BinaryOperator.LessOrEqual
            | BinaryOperator.Greater
            | BinaryOperator.GreaterOrEqual -> ValueOps.tryCompare left right |> Result.isError
            | BinaryOperator.And
            | BinaryOperator.Or -> false

        if incompatible then
            Some(error DiagnosticCodes.MQ305 "The operator has incompatible literal operands." span)
        else
            None

    let private checkDuplicateKeys span diagnostics fields =
        let collect (seen, diagnostics) (PropertyName name as key, _) =
            if Set.contains key seen then
                seen,
                error DiagnosticCodes.MQ309 $"Duplicate object key '{name}'." span
                :: diagnostics
            else
                Set.add key seen, diagnostics

        List.fold collect (Set.empty, diagnostics) fields |> snd

    let private addDiagnostic diagnostics =
        function
        | Some failure -> failure :: diagnostics
        | None -> diagnostics

    let private checkExpressionNodes symbols diagnostics nodes =
        let collect diagnostics (expression, _, _) =
            match expression with
            | Variable(name, span) -> addDiagnostic diagnostics (checkReference symbols name span)
            | FunctionCall(name, arguments, span) -> addDiagnostic diagnostics (checkFunction name arguments span)
            | Binary(operation, Literal(left, _), Literal(right, _), span) ->
                addDiagnostic diagnostics (checkLiteralBinary operation left right span)
            | ObjectLiteral(fields, span) -> checkDuplicateKeys span diagnostics fields
            | _ -> diagnostics

        Seq.fold collect diagnostics nodes

    let private checkClause (symbols, diagnostics) clause =
        match clause with
        | ForClause(name, source, span) ->
            let diagnostics =
                match source with
                | RootElements _ -> diagnostics
                | Step(origin, _, _, sourceSpan) ->
                    addDiagnostic diagnostics (checkNavigation symbols origin sourceSpan)

            declare VariableKind.ElementVar (symbols, diagnostics) (name, span)
        | LetClause(name, expression, span) ->
            let diagnostics =
                checkExpressionNodes symbols diagnostics (walkExpressions 1 [ expression ])

            let kind =
                match expression with
                | Variable(source, _) -> Symbols.tryFind source symbols |> Option.defaultValue VariableKind.ScalarVar
                | _ -> VariableKind.ScalarVar

            declare kind (symbols, diagnostics) (name, span)

    let private checkAggregateUsage symbols externalNames projectionNodes diagnostics =
        let collect (isAggregate, tupleReference) (expression, _, underAggregate) =
            let tupleReference =
                match expression, tupleReference with
                | Variable(name, span), None when
                    not underAggregate
                    && not (Set.contains name externalNames)
                    && (Symbols.tryFind name symbols).IsSome
                    ->
                    Some span
                | _ -> tupleReference

            isAggregate || isAggregateCall expression, tupleReference

        let isAggregate, tupleReference = Seq.fold collect (false, None) projectionNodes

        let diagnostics =
            match isAggregate, tupleReference with
            | true, Some span ->
                error
                    DiagnosticCodes.MQ306
                    "An aggregate projection also references an unaggregated tuple variable."
                    span
                :: diagnostics
            | _ -> diagnostics

        isAggregate, diagnostics

    let private checkProjection symbols (projection, span) diagnostics =
        match projection with
        | ObjectProjection fields -> checkDuplicateKeys span diagnostics fields
        | ValueProjection(Variable(name, variableSpan)) when Symbols.tryFind name symbols = Some VariableKind.ElementVar ->
            error DiagnosticCodes.MQ309 "Return must project a scalar or an object." variableSpan
            :: diagnostics
        | ValueProjection _ -> diagnostics

    let private checkParameters declarations externalNames parameterNames diagnostics =
        let missing =
            declarations
            |> List.distinctBy fst
            |> List.filter (fun (name, _) -> not (Set.contains name parameterNames))

        let diagnostics =
            List.fold
                (fun diagnostics (VariableName name, span) ->
                    error DiagnosticCodes.MQ307 $"Missing external parameter '{name}'." span
                    :: diagnostics)
                diagnostics
                missing

        Set.difference parameterNames externalNames
        |> Set.fold
            (fun diagnostics (VariableName name) ->
                diagnostic DiagnosticCodes.MQ307 $"Parameter '{name}' has no external declaration." None
                :: diagnostics)
            diagnostics

    let private checkRowBound clause bound diagnostics =
        match bound with
        | Some(value, span) when value < 0 ->
            error DiagnosticCodes.MQ308 $"The {clause} clause requires a nonnegative integer." span
            :: diagnostics
        | _ -> diagnostics

    let private checkQuery parameterNames (query: QueryAst) =
        let externalNames = query.Prolog |> List.map fst |> Set.ofList

        let initial =
            List.fold (declare VariableKind.ScalarVar) (Symbols.empty, []) query.Prolog

        let symbols, diagnostics = List.fold checkClause initial query.Clauses

        let diagnostics =
            checkExpressionNodes symbols diagnostics (walkExpressions 1 (Option.toList query.Where))

        let diagnostics =
            List.fold
                (fun diagnostics item ->
                    checkExpressionNodes symbols diagnostics (walkExpressions 1 [ item.Expression ]))
                diagnostics
                query.OrderBy

        let returnNodes = projectionRoots (fst query.Return)
        let diagnostics = checkProjection symbols query.Return diagnostics
        let diagnostics = checkExpressionNodes symbols diagnostics returnNodes

        let isAggregate, diagnostics =
            checkAggregateUsage symbols externalNames returnNodes diagnostics

        let diagnostics =
            match isAggregate, query.OrderBy with
            | true, item :: _ ->
                error DiagnosticCodes.MQ309 "Order by is unavailable for aggregate queries." item.Span
                :: diagnostics
            | _ -> diagnostics

        let diagnostics =
            checkParameters query.Prolog externalNames parameterNames diagnostics
            |> checkRowBound "limit" query.Limit
            |> checkRowBound "offset" query.Offset
            |> List.rev

        match diagnostics with
        | [] ->
            Ok
                {
                    Ast = query
                    VariableKinds = symbols
                    IsAggregate = isAggregate
                }
        | _ -> Error diagnostics

    let validateWithContext (query: QueryAst) (parameterNames: Set<VariableName>) (limits: Limits) =
        match
            checkFirstSource query
            |> Option.orElseWith (fun () -> checkDepth limits.MaxAstDepth query)
        with
        | Some failure -> Error [ failure ]
        | None -> checkQuery parameterNames query

    let validate query =
        validateWithContext query Set.empty Limits.defaults
