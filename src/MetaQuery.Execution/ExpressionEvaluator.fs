namespace MetaQuery.Execution

open MetaQuery.Core

[<RequireQualifiedAccess>]
module ExpressionEvaluator =
    let internal diagnostic code span message =
        {
            Code = code
            Severity = DiagnosticSeverity.Error
            Message = message
            Span = span
        }

    let rec private evaluateBinding env expression =
        let typeError span message =
            Error(diagnostic DiagnosticCodes.MQ400 (Some span) message)

        match expression with
        | Literal(value, _) -> Ok(Binding.Scalar value)
        | Variable(name, span) ->
            match Environment.tryFind name env with
            | Some binding -> Ok binding
            | None -> typeError span "Unbound variable."
        | Property(target, name, span) ->
            evaluateBinding env target
            |> Result.bind (function
                | Binding.Element element ->
                    let value =
                        match name with
                        | PropertyName "Id" ->
                            let (ElementId id) = element.Id
                            StringValue id
                        | PropertyName "Type" ->
                            let (ElementType kind) = element.Type
                            StringValue kind
                        | _ -> Map.tryFind name element.Properties |> Option.defaultValue NullValue

                    Ok(Binding.Scalar value)
                | _ -> typeError span "Property access requires an element.")
        | Binary((BinaryOperator.Equal | BinaryOperator.NotEqual) as op, left, right, span) ->
            evaluateScalar env span left
            |> Result.bind (fun a ->
                evaluateScalar env span right
                |> Result.bind (fun b ->
                    match ValueOps.tryCompare a b with
                    | Ok order -> Ok(Binding.Scalar(BooleanValue((order = 0) = (op = BinaryOperator.Equal))))
                    | Error _ -> typeError span "Incompatible types in comparison."))
        | Binary(_, _, _, span)
        | Unary(_, _, span)
        | FunctionCall(_, _, span)
        | ObjectLiteral(_, span) -> typeError span "Unsupported expression in the basic executor."

    and private evaluateScalar env span expression =
        evaluateBinding env expression
        |> Result.bind (function
            | Binding.Scalar value -> Ok value
            | Binding.Element _ -> Error(diagnostic DiagnosticCodes.MQ400 (Some span) "Expected a scalar value."))

    let evaluate env expression = evaluateBinding env expression

    let internal evaluateValue env expression =
        evaluateBinding env expression
        |> Result.bind (function
            | Binding.Scalar value -> Ok(Scalar value)
            | Binding.Element _ ->
                let span =
                    match expression with
                    | Variable(_, span) -> Some span
                    | _ -> None

                Error(diagnostic DiagnosticCodes.MQ400 span "Projection requires a scalar."))
