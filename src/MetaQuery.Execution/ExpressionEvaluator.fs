namespace MetaQuery.Execution

open System
open System.Globalization
open MetaQuery.Core

[<RequireQualifiedAccess>]
module ExpressionEvaluator =
    [<RequireQualifiedAccess>]
    type private Evaluated =
        | Element of Element
        | Value of QueryValue

    let internal diagnostic code span message =
        {
            Code = code
            Severity = DiagnosticSeverity.Error
            Message = message
            Span = span
        }

    let private error code span message =
        Error(diagnostic code (Some span) message)

    let private typeError span message =
        error DiagnosticCodes.MQ400 span message

    let private scalar value = Evaluated.Value(Scalar value)

    let private arithmetic span operation left right =
        ValueOps.tryArithmetic operation left right
        |> Result.mapError (fun failure ->
            let message =
                match failure with
                | ValueOperationError.IncompatibleTypes -> "Arithmetic requires numeric operands."
                | ValueOperationError.DivisionByZero -> "Division by zero."
                | ValueOperationError.Overflow -> "Arithmetic result is out of range."

            diagnostic DiagnosticCodes.MQ401 (Some span) message)

    let private compare span result =
        result
        |> Result.map BooleanValue
        |> Result.mapError (fun _ -> diagnostic DiagnosticCodes.MQ400 (Some span) "Incompatible types in comparison.")

    let private tryDateTime (text: string) =
        let fraction = text.IndexOf('.')

        // The .NET format treats the fractional separator as optional.
        let incompleteFraction =
            fraction >= 0
            && (fraction + 1 = text.Length || not (Char.IsAsciiDigit text[fraction + 1]))

        // The K format also accepts a one-digit offset hour, which ISO 8601 disallows.
        let shortOffset =
            let timestampLength = 19 // yyyy-MM-ddTHH:mm:ss

            if text.Length <= timestampLength then
                false
            else
                let suffix = text.AsSpan(timestampLength)
                let sign = suffix.IndexOfAny('+', '-')

                sign >= 0
                && (sign + 2 >= suffix.Length
                    || not (Char.IsAsciiDigit suffix[sign + 1] && Char.IsAsciiDigit suffix[sign + 2]))

        if incompleteFraction || shortOffset then
            None
        else
            match
                DateTimeOffset.TryParseExact(
                    text,
                    "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal
                )
            with
            | true, value -> Some value
            | false, _ -> None

    let rec private evaluateExpression env expression =
        match expression with
        | Literal(value, _) -> Ok(scalar value)
        | Variable(name, span) ->
            match Environment.tryFind name env with
            | Some(Binding.Element element) -> Ok(Evaluated.Element element)
            | Some(Binding.Scalar value) -> Ok(scalar value)
            | None -> typeError span "Unbound variable."
        | Property(target, name, span) ->
            evaluateExpression env target
            |> Result.bind (function
                | Evaluated.Element element ->
                    let value =
                        match name with
                        | PropertyName "Id" ->
                            let (ElementId id) = element.Id
                            StringValue id
                        | PropertyName "Type" ->
                            let (ElementType kind) = element.Type
                            StringValue kind
                        | _ -> Map.tryFind name element.Properties |> Option.defaultValue NullValue

                    Ok(scalar value)
                | Evaluated.Value _ -> typeError span "Property access requires an element.")
        | Binary(operation, left, right, span) -> evaluateBinary env operation left right span |> Result.map scalar
        | Unary(UnaryOperator.Negate, operand, span) ->
            evaluateScalar env DiagnosticCodes.MQ401 span operand
            |> Result.bind (arithmetic span ArithmeticOperation.Subtract (IntegerValue 0L))
            |> Result.map scalar
        | Unary(UnaryOperator.Not, operand, span) ->
            evaluateScalar env DiagnosticCodes.MQ400 span operand
            |> Result.bind (function
                | BooleanValue value -> Ok(scalar (BooleanValue(not value)))
                | _ -> typeError span "Logical operators require boolean operands.")
        | FunctionCall(name, arguments, span) -> evaluateFunction env name arguments span |> Result.map scalar
        | ObjectLiteral(fields, _) ->
            let rec collect values =
                function
                | [] -> Ok(Evaluated.Value(QueryValue.Object(List.rev values)))
                | (name, field) :: rest ->
                    match evaluateQueryValue env field with
                    | Ok value -> collect ((name, value) :: values) rest
                    | Error diagnostic -> Error diagnostic

            collect [] fields

    and private evaluateScalar env code span expression =
        evaluateExpression env expression
        |> Result.bind (function
            | Evaluated.Value(Scalar value) -> Ok value
            | _ -> error code span "Expected a scalar value.")

    and private evaluateBinary env operation left right span =
        let apply code evaluateOperation =
            evaluateScalar env code span left
            |> Result.bind (fun first -> evaluateScalar env code span right |> Result.bind (evaluateOperation first))

        let calculate operation =
            apply DiagnosticCodes.MQ401 (arithmetic span operation)

        let equality test =
            apply DiagnosticCodes.MQ400 (fun first second ->
                ValueOps.tryCompare first second |> Result.map test |> compare span)

        let ordering operation =
            apply DiagnosticCodes.MQ400 (fun first second ->
                ValueOps.tryCompareOrder operation first second |> compare span)

        let logic operation =
            apply DiagnosticCodes.MQ400 (fun first second ->
                match first, second with
                | BooleanValue first, BooleanValue second -> Ok(BooleanValue(operation first second))
                | _ -> typeError span "Logical operators require boolean operands.")

        match operation with
        | BinaryOperator.Equal -> equality ((=) 0)
        | BinaryOperator.NotEqual -> equality ((<>) 0)
        | BinaryOperator.Less -> ordering OrderComparison.Less
        | BinaryOperator.LessOrEqual -> ordering OrderComparison.LessOrEqual
        | BinaryOperator.Greater -> ordering OrderComparison.Greater
        | BinaryOperator.GreaterOrEqual -> ordering OrderComparison.GreaterOrEqual
        | BinaryOperator.Add -> calculate ArithmeticOperation.Add
        | BinaryOperator.Subtract -> calculate ArithmeticOperation.Subtract
        | BinaryOperator.Multiply -> calculate ArithmeticOperation.Multiply
        | BinaryOperator.Divide -> calculate ArithmeticOperation.Divide
        | BinaryOperator.Modulo -> calculate ArithmeticOperation.Modulo
        | BinaryOperator.And -> logic (&&)
        | BinaryOperator.Or -> logic (||)

    and private evaluateFunction env (FunctionName name) arguments span =
        let argument = evaluateScalar env DiagnosticCodes.MQ400 span

        match name, arguments with
        | "contains", [ source; substring ] ->
            argument source
            |> Result.bind (fun source ->
                argument substring
                |> Result.bind (fun substring ->
                    match source, substring with
                    | StringValue source, StringValue substring ->
                        Ok(BooleanValue(source.Contains(substring, StringComparison.Ordinal)))
                    | NullValue, StringValue _ -> Ok(BooleanValue false)
                    | _ -> typeError span "contains requires two strings or null as the first argument."))
        | "dateTime", [ value ] ->
            argument value
            |> Result.bind (function
                | StringValue text ->
                    match tryDateTime text with
                    | Some value -> Ok(DateTimeValue value)
                    | None -> typeError span "dateTime requires an ISO 8601 timestamp."
                | _ -> typeError span "dateTime requires a string.")
        | _ -> typeError span "Unsupported function or argument count."

    and private evaluateQueryValue env expression =
        evaluateExpression env expression
        |> Result.bind (function
            | Evaluated.Value value -> Ok value
            | Evaluated.Element _ -> typeError (Expression.span expression) "Projection requires a scalar or object.")

    let evaluate env expression =
        evaluateExpression env expression
        |> Result.bind (function
            | Evaluated.Element element -> Ok(Binding.Element element)
            | Evaluated.Value(Scalar value) -> Ok(Binding.Scalar value)
            | Evaluated.Value(QueryValue.Object _) ->
                typeError (Expression.span expression) "Expected a scalar or an element.")

    let internal evaluateValue env expression = evaluateQueryValue env expression
