namespace MetaQuery.Semantics

open MetaQuery.Core

[<RequireQualifiedAccess>]
module SemanticValidator =
    let private error code message span =
        {
            Code = code
            Severity = DiagnosticSeverity.Error
            Message = message
            Span = Some span
        }

    let private checkFirstSource (query: QueryAst) =
        let invalidSpan =
            match query.Clauses with
            | ForClause(_, RootElements _, _) :: _ -> None
            | ForClause(_, Step(_, _, _, span), _) :: _
            | LetClause(_, _, span) :: _ -> Some span
            | [] -> Some query.Span

        invalidSpan
        |> Option.map (error DiagnosticCodes.MQ200 "The query must start with a for clause over elements(...).")

    let private checkReference symbols diagnostics (VariableName name as variable) span =
        if Symbols.contains variable symbols then
            diagnostics
        else
            error DiagnosticCodes.MQ300 $"Unknown variable '${name}'." span :: diagnostics

    let private declare kind (symbols, diagnostics) (VariableName name as variable, span) =
        match Symbols.tryDeclare variable kind symbols with
        | Some updated -> updated, diagnostics
        | None ->
            let diagnostic =
                error DiagnosticCodes.MQ301 $"Variable '${name}' is already declared." span

            symbols, diagnostic :: diagnostics

    let rec private checkExpression symbols diagnostics expression =
        match expression with
        | Literal _ -> diagnostics
        | Variable(name, span) -> checkReference symbols diagnostics name span
        | Property(receiver, _, _)
        | Unary(_, receiver, _) -> checkExpression symbols diagnostics receiver
        | FunctionCall(_, arguments, _) -> List.fold (checkExpression symbols) diagnostics arguments
        | Binary(_, left, right, _) ->
            let afterLeft = checkExpression symbols diagnostics left
            checkExpression symbols afterLeft right
        | ObjectLiteral(fields, _) -> checkFields symbols diagnostics fields

    and private checkFields symbols diagnostics fields =
        List.fold (fun errors (_, expression) -> checkExpression symbols errors expression) diagnostics fields

    let private checkClause (symbols, diagnostics) clause =
        match clause with
        | ForClause(name, source, span) ->
            let diagnostics =
                match source with
                | RootElements _ -> diagnostics
                | Step(origin, _, _, sourceSpan) -> checkReference symbols diagnostics origin sourceSpan

            declare VariableKind.ElementVar (symbols, diagnostics) (name, span)
        | LetClause(name, expression, span) ->
            let diagnostics = checkExpression symbols diagnostics expression
            declare VariableKind.ScalarVar (symbols, diagnostics) (name, span)

    let private checkBindings (query: QueryAst) =
        let initial =
            List.fold (declare VariableKind.ScalarVar) (Symbols.empty, []) query.Prolog

        let symbols, diagnostics = List.fold checkClause initial query.Clauses
        let diagnostics = Option.fold (checkExpression symbols) diagnostics query.Where

        let diagnostics =
            List.fold (fun errors item -> checkExpression symbols errors item.Expression) diagnostics query.OrderBy

        let diagnostics =
            match fst query.Return with
            | ObjectProjection fields -> checkFields symbols diagnostics fields
            | ValueProjection expression -> checkExpression symbols diagnostics expression

        symbols, List.rev diagnostics

    let rec private unsupportedExpressionSpan expression =
        match expression with
        | Literal _
        | Variable _ -> None
        | Property(receiver, _, _) -> unsupportedExpressionSpan receiver
        | Binary((BinaryOperator.Equal | BinaryOperator.NotEqual), left, right, _) ->
            unsupportedExpressionSpan left
            |> Option.orElseWith (fun () -> unsupportedExpressionSpan right)
        | FunctionCall(_, _, span)
        | Binary(_, _, _, span)
        | Unary(_, _, span)
        | ObjectLiteral(_, span) -> Some span

    let private checkSupportedFeatures (query: QueryAst) =
        let additionalClauseSpan =
            query.Clauses
            |> List.tryItem 1
            |> Option.map (function
                | ForClause(_, _, span)
                | LetClause(_, _, span) -> span)

        let unsupportedProjectionSpan =
            match query.Return with
            | ValueProjection _, span -> Some span
            | ObjectProjection fields, _ -> List.tryPick (snd >> unsupportedExpressionSpan) fields

        [
            query.Prolog |> List.tryHead |> Option.map snd
            additionalClauseSpan
            query.Where |> Option.bind unsupportedExpressionSpan
            query.OrderBy |> List.tryHead |> Option.map (fun item -> item.Span)
            unsupportedProjectionSpan
            query.Limit |> Option.map snd
            query.Offset |> Option.map snd
        ]
        |> List.tryPick id
        |> Option.map (error DiagnosticCodes.MQ202 "This construct is not supported in Phase 1.")

    let validate (query: QueryAst) : Result<ValidatedQuery, Diagnostic list> =
        match checkFirstSource query with
        | Some diagnostic -> Error [ diagnostic ]
        | None ->
            match checkBindings query with
            | _, (_ :: _ as diagnostics) -> Error diagnostics
            | symbols, [] ->
                match checkSupportedFeatures query with
                | Some diagnostic -> Error [ diagnostic ]
                | None ->
                    Ok
                        {
                            Ast = query
                            VariableKinds = symbols
                            IsAggregate = false
                        }
