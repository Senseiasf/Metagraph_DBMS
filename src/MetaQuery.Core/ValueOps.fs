namespace MetaQuery.Core

open System

[<RequireQualifiedAccess>]
type OrderComparison =
    | Less
    | LessOrEqual
    | Greater
    | GreaterOrEqual

[<RequireQualifiedAccess>]
type ArithmeticOperation =
    | Add
    | Subtract
    | Multiply
    | Divide
    | Modulo

[<RequireQualifiedAccess>]
type ValueOperationError =
    | IncompatibleTypes
    | DivisionByZero
    | Overflow

[<RequireQualifiedAccess>]
module ValueOps =
    /// Compares scalar values for equality and sorting. Null sorts after all other values.
    let tryCompare left right =
        match left, right with
        | NullValue, NullValue -> Ok 0
        | NullValue, _ -> Ok 1
        | _, NullValue -> Ok -1
        | StringValue left, StringValue right -> Ok(String.CompareOrdinal(left, right))
        | IntegerValue left, IntegerValue right -> Ok(compare left right)
        | DecimalValue left, DecimalValue right -> Ok(compare left right)
        | IntegerValue left, DecimalValue right -> Ok(compare (decimal left) right)
        | DecimalValue left, IntegerValue right -> Ok(compare left (decimal right))
        | BooleanValue left, BooleanValue right -> Ok(compare left right)
        | DateTimeValue left, DateTimeValue right -> Ok(compare left right)
        | _ -> Error ValueOperationError.IncompatibleTypes

    /// Evaluates a relational predicate. A null operand makes the predicate false.
    let tryCompareOrder operation left right =
        match left, right with
        | NullValue, _
        | _, NullValue -> Ok false
        | _ ->
            tryCompare left right
            |> Result.map (fun comparison ->
                match operation with
                | OrderComparison.Less -> comparison < 0
                | OrderComparison.LessOrEqual -> comparison <= 0
                | OrderComparison.Greater -> comparison > 0
                | OrderComparison.GreaterOrEqual -> comparison >= 0)

    let private integerArithmetic operation (left: int64) (right: int64) =
        match operation with
        | ArithmeticOperation.Add -> IntegerValue(Checked.(+) left right)
        | ArithmeticOperation.Subtract -> IntegerValue(Checked.(-) left right)
        | ArithmeticOperation.Multiply -> IntegerValue(Checked.(*) left right)
        | ArithmeticOperation.Divide -> DecimalValue(decimal left / decimal right)
        | ArithmeticOperation.Modulo ->
            // The CLR's remainder instruction can overflow for Int64.MinValue % -1.
            if right = -1L then
                IntegerValue 0L
            else
                IntegerValue(left % right)

    let private decimalArithmetic operation (left: decimal) (right: decimal) =
        match operation with
        | ArithmeticOperation.Add -> DecimalValue(left + right)
        | ArithmeticOperation.Subtract -> DecimalValue(left - right)
        | ArithmeticOperation.Multiply -> DecimalValue(left * right)
        | ArithmeticOperation.Divide -> DecimalValue(left / right)
        | ArithmeticOperation.Modulo -> DecimalValue(left % right)

    /// Evaluates numeric operands using decimal for division and mixed numeric types.
    let tryArithmetic operation left right =
        try
            match left, right with
            | IntegerValue left, IntegerValue right -> Ok(integerArithmetic operation left right)
            | DecimalValue left, DecimalValue right -> Ok(decimalArithmetic operation left right)
            | IntegerValue left, DecimalValue right -> Ok(decimalArithmetic operation (decimal left) right)
            | DecimalValue left, IntegerValue right -> Ok(decimalArithmetic operation left (decimal right))
            | _ -> Error ValueOperationError.IncompatibleTypes
        with
        | :? DivideByZeroException -> Error ValueOperationError.DivisionByZero
        | :? OverflowException -> Error ValueOperationError.Overflow
